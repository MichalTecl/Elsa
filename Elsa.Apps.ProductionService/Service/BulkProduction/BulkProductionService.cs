using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.ProductionService.Models;
using Elsa.Apps.ProductionService.Models.BulkProduction;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.Model;
using Elsa.Commerce.Core.Production.Recipes;
using Elsa.Commerce.Core.StockEvents;
using Elsa.Commerce.Core.Units;
using Elsa.Commerce.Core.Warehouse;
using Elsa.Common;
using Elsa.Core.Entities.Commerce.Inventory.Batches;
using Elsa.Common.Interfaces;
using Elsa.Common.Utils;
using RobOrm.Core;

namespace Elsa.Apps.ProductionService.Service.BulkProduction
{
    public class BulkProductionService : IBulkProductionService
    {
        private const decimal AMOUNT_TOLERANCE = 0.0001m;
        private const int AMOUNT_DECIMALS = 4;
        private const string DISCARD_EVENT_TYPE_NAME = "Odpad";
        private const int MIN_NOTE_LENGTH = 5;

        private readonly IDatabase _database;
        private readonly ISession _session;
        private readonly IRecipeRepository _recipeRepository;
        private readonly IProductionService _productionService;
        private readonly IStockEventRepository _stockEventRepository;
        private readonly IMaterialBatchFacade _batchFacade;
        private readonly IUnitRepository _unitRepository;
        private readonly AmountProcessor _amountProcessor;
        private readonly IMaterialBatchRepository _batchRepository;

        public BulkProductionService(IDatabase database, ISession session, IRecipeRepository recipeRepository, IProductionService productionService,
            IStockEventRepository stockEventRepository, IMaterialBatchFacade batchFacade, IUnitRepository unitRepository, AmountProcessor amountProcessor,
            IMaterialBatchRepository batchRepository)
        {
            _database = database;
            _session = session;
            _recipeRepository = recipeRepository;
            _productionService = productionService;
            _stockEventRepository = stockEventRepository;
            _batchFacade = batchFacade;
            _unitRepository = unitRepository;
            _amountProcessor = amountProcessor;
            _batchRepository = batchRepository;
        }

        public BulkProductionDiscardOptions GetDiscardOptions()
        {
            var eventType = FindDiscardEventType();

            return new BulkProductionDiscardOptions
            {
                IsAvailable = eventType != null,
                RequiresNote = eventType?.RequiresNote ?? false,
                MinNoteLength = MIN_NOTE_LENGTH
            };
        }

        public IList<string> GetRecipeNames()
        {
            var visibleRecipes = GetVisibleRecipeIds();

            return _database.Sql().Call("GetBulkProductionRecipes")
                .WithParam("@projectId", _session.Project.Id)
                .AutoMap<BulkProductionRecipe>()
                .Where(r => visibleRecipes.Contains(r.RecipeId))
                .Where(r => !string.IsNullOrWhiteSpace(r.RecipeName))
                .Select(r => r.RecipeName.Trim())
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public IList<BulkProductionCandidate> GetCandidates(string recipeName)
        {
            if (string.IsNullOrWhiteSpace(recipeName))
            {
                throw new InvalidOperationException("Není vybrána receptura");
            }

            var visibleRecipes = GetVisibleRecipeIds();

            var candidates = _database.Sql().Call("GetBulkProductionCandidates")
                .WithParam("@projectId", _session.Project.Id)
                .WithParam("@recipeName", recipeName.Trim())
                .AutoMap<BulkProductionCandidate>()
                .Where(c => visibleRecipes.Contains(c.RecipeId))
                .ToList();

            foreach (var candidate in candidates)
            {
                // Vychozi (maximalni) mnozstvi zaokrouhlujeme dolu, aby nikdy neprekrocilo dostupne mnozstvi zdroje
                candidate.ProducibleAmount = candidate.IntegerOnly
                    ? Math.Floor(candidate.ProducibleAmount)
                    : TruncateAmount(candidate.ProducibleAmount);
            }

            return candidates.Where(c => c.ProducibleAmount > 0m).ToList();
        }

        public void Produce(BulkProductionRequest request)
        {
            request.Ensure("Request object required");

            if (request.Items == null || request.Items.Count == 0)
            {
                throw new InvalidOperationException("Není vybrána žádná položka k výrobě");
            }

            var candidates = GetCandidates(request.RecipeName);

            var selected = new List<Tuple<BulkProductionItem, BulkProductionCandidate>>(request.Items.Count);
            var usedKeys = new HashSet<string>();

            foreach (var item in request.Items)
            {
                var candidate = candidates.FirstOrDefault(c =>
                    c.RecipeId == item.RecipeId &&
                    c.SourceMaterialId == item.SourceMaterialId &&
                    string.Equals(c.BatchNumber, item.BatchNumber, StringComparison.Ordinal));

                if (candidate == null)
                {
                    throw new InvalidOperationException($"Šarže {item.BatchNumber} již není dostupná pro hromadnou výrobu. Načtěte prosím seznam znovu.");
                }

                if (!usedKeys.Add(candidate.Key))
                {
                    throw new InvalidOperationException($"Šarže {item.BatchNumber} ({candidate.TargetMaterialName}) je v požadavku vícekrát");
                }

                if (item.Amount <= 0m)
                {
                    throw new InvalidOperationException($"Množství pro šarži {item.BatchNumber} ({candidate.TargetMaterialName}) musí být větší než nula");
                }

                if (candidate.IntegerOnly && item.Amount != Math.Floor(item.Amount))
                {
                    throw new InvalidOperationException($"Množství pro šarži {item.BatchNumber} ({candidate.TargetMaterialName}) musí být celé číslo");
                }

                if (item.Amount > candidate.ProducibleAmount + AMOUNT_TOLERANCE)
                {
                    throw new InvalidOperationException($"Množství pro šarži {item.BatchNumber} ({candidate.TargetMaterialName}) překračuje dostupné maximum {StringUtil.FormatDecimal(candidate.ProducibleAmount)} {candidate.UnitSymbol}");
                }

                if (item.Amount >= candidate.ProducibleAmount - AMOUNT_TOLERANCE)
                {
                    // vyrabi se vse dostupne, se zbytkem neni co resit
                    item.DiscardRemainder = false;
                    item.RemainderConfirmed = false;
                }
                else if (item.DiscardRemainder)
                {
                    item.RemainderConfirmed = false;

                    if (string.IsNullOrWhiteSpace(item.DiscardNote) || item.DiscardNote.Trim().Length < MIN_NOTE_LENGTH)
                    {
                        throw new InvalidOperationException($"Pro odpis zbytku šarže {item.BatchNumber} ({candidate.TargetMaterialName}) je třeba zadat důvod o délce alespoň {MIN_NOTE_LENGTH} znaků");
                    }
                }
                else if (!item.RemainderConfirmed)
                {
                    throw new InvalidOperationException($"U šarže {item.BatchNumber} ({candidate.TargetMaterialName}) se vyrábí méně, než je dostupné, a není potvrzeno, co se zbytkem");
                }

                selected.Add(new Tuple<BulkProductionItem, BulkProductionCandidate>(item, candidate));
            }

            var units = selected.Select(s => s.Item2.UnitSymbol).Distinct(StringComparer.InvariantCultureIgnoreCase).ToList();
            if (units.Count != 1)
            {
                throw new InvalidOperationException($"Hromadnou výrobu nelze spustit, protože vybrané položky nemají stejnou jednotku ({string.Join(", ", units)})");
            }

            var ordered = selected
                .OrderBy(s => s.Item2.TargetMaterialName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Item2.BatchNumber, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            var productionRequests = ordered
                .Select(s => new ProductionRequest
                {
                    RecipeId = s.Item2.RecipeId,
                    MaterialName = s.Item2.TargetMaterialName,
                    ProducingBatchNumber = s.Item2.BatchNumber,
                    ProducingAmount = s.Item1.Amount,
                    ProducingUnitSymbol = s.Item2.UnitSymbol
                })
                .ToList();

            IStockEventType discardEventType = null;
            if (ordered.Any(s => s.Item1.DiscardRemainder))
            {
                discardEventType = FindDiscardEventType()
                    .Ensure($"Typ odpisu \"{DISCARD_EVENT_TYPE_NAME}\" není nastaven, zbytek šarže nelze odepsat");
            }

            var recipeName = request.RecipeName.Trim();

            try
            {
                using (var tx = _database.OpenTransaction())
                {
                    // 1. odpisy zbytku zdrojovych sarzi
                    var discardedAmounts = new Dictionary<int, Amount>();
                    for (var i = 0; i < ordered.Count; i++)
                    {
                        if (ordered[i].Item1.DiscardRemainder)
                        {
                            discardedAmounts[i] = DiscardRemainder(discardEventType, ordered[i].Item1, ordered[i].Item2);
                        }
                    }

                    // 2. vyroba
                    var createdBatches = _productionService.ProcessRequests(productionRequests);

                    // 3. zaznam do systemoveho logu sarzi
                    var eventDt = DateTime.Now;
                    for (var i = 0; i < ordered.Count; i++)
                    {
                        Amount discarded;
                        discardedAmounts.TryGetValue(i, out discarded);

                        WriteSysLogs(recipeName, ordered[i].Item1, ordered[i].Item2, createdBatches[i], discarded, eventDt);
                    }

                    tx.Commit();
                }
            }
            catch
            {
                foreach (var materialId in ordered.Where(o => o.Item1.DiscardRemainder).Select(o => o.Item2.SourceMaterialId).Distinct())
                {
                    _batchFacade.ReleaseMaterialBatchesCache(materialId);
                }

                throw;
            }
        }

        private void WriteSysLogs(string recipeName, BulkProductionItem item, BulkProductionCandidate candidate, IMaterialBatch createdBatch,
            Amount discarded, DateTime eventDt)
        {
            var unit = candidate.UnitSymbol;
            var produced = $"{StringUtil.FormatDecimal(item.Amount)} {unit}";
            var available = $"{StringUtil.FormatDecimal(candidate.ProducibleAmount)} {unit}";
            var remainder = $"{StringUtil.FormatDecimal(candidate.ProducibleAmount - item.Amount)} {unit}";
            var prefix = $"Hromadná výroba (receptura \"{recipeName}\")";

            string remainderInfo;
            if (item.DiscardRemainder)
            {
                remainderInfo = discarded != null
                    ? $"Dostupné bylo {available}, zbytek vstupní šarže ({discarded}) byl odepsán do odpadu. Důvod: {item.DiscardNote.Trim()}"
                    : $"Dostupné bylo {available}, byl zvolen odpis zbytku do odpadu, ale ve vstupní šarži už nic nezbylo. Důvod: {item.DiscardNote.Trim()}";
            }
            else if (item.RemainderConfirmed)
            {
                remainderInfo = $"Dostupné bylo {available}, obsluha potvrdila, že zbytek {remainder} zůstane nezpracován.";
            }
            else
            {
                remainderInfo = "Zpracováno celé dostupné množství vstupní šarže.";
            }

            // vyrobena sarze
            WriteSysLog(createdBatch.Id, eventDt,
                $"{prefix}: vyrobeno {produced} ze vstupní šarže {candidate.BatchNumber} ({candidate.SourceMaterialName}). {remainderInfo}");

            if (!item.DiscardRemainder && !item.RemainderConfirmed)
            {
                return;
            }

            // vstupni sarze - aby slo dohledat, co se stalo se zbytkem
            var sourceText = item.DiscardRemainder
                ? $"{prefix}: použito {produced} na výrobu šarže {candidate.BatchNumber} produktu {candidate.TargetMaterialName}. {remainderInfo}"
                : $"{prefix}: použito {produced} na výrobu šarže {candidate.BatchNumber} produktu {candidate.TargetMaterialName}. Obsluha potvrdila, že zbytek {remainder} zůstane nezpracován.";

            foreach (var sourceBatch in _batchRepository.GetBatches(new BatchKey(candidate.SourceMaterialId, candidate.BatchNumber)))
            {
                WriteSysLog(sourceBatch.Id, eventDt, sourceText);
            }
        }

        private void WriteSysLog(int batchId, DateTime eventDt, string text)
        {
            var log = _database.New<IMaterialBatchSysLog>();
            log.BatchId = batchId;
            log.EventDt = eventDt;
            log.AuthorId = _session.User.Id;
            log.Text = text;

            _database.Save(log);
        }

        // vraci odepsane mnozstvi (null, pokud nebylo co odepsat)
        private Amount DiscardRemainder(IStockEventType eventType, BulkProductionItem item, BulkProductionCandidate candidate)
        {
            var recipe = _recipeRepository.GetRecipe(candidate.RecipeId).Ensure();
            var sourceComponent = recipe.Components.Single(c => c.IsTransformationInput);

            // mnozstvi zdrojove sarze, ktere vyroba spotrebuje (pomer podle receptury)
            var consumed = new Amount(
                sourceComponent.Amount * item.Amount / recipe.RecipeProducedAmount,
                _unitRepository.GetUnit(sourceComponent.UnitId));

            var available = _batchFacade.GetAvailableAmount(new BatchKey(candidate.SourceMaterialId, candidate.BatchNumber));
            var remainder = _amountProcessor.Subtract(available, consumed);

            if (!remainder.IsPositive)
            {
                return null;
            }

            try
            {
                _stockEventRepository.SaveEvent(eventType.Id, candidate.SourceMaterialId, candidate.BatchNumber,
                    remainder.Value, item.DiscardNote.Trim(), remainder.Unit.Symbol);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Odpis zbytku šarže {candidate.BatchNumber} ({candidate.SourceMaterialName}) selhal: {ex.Message} Celá hromadná výroba byla zrušena.", ex);
            }

            return remainder;
        }

        private IStockEventType FindDiscardEventType()
        {
            return _stockEventRepository.GetAllEventTypes()
                .FirstOrDefault(t => t.IsSubtracting && string.Equals(t.Name?.Trim(), DISCARD_EVENT_TYPE_NAME, StringComparison.InvariantCultureIgnoreCase));
        }

        private HashSet<int> GetVisibleRecipeIds()
        {
            // GetRecipes uz respektuje VisibleForUserRole a pravo ViewAllReceptures
            return new HashSet<int>(_recipeRepository.GetRecipes().Where(r => r.IsActive).Select(r => r.RecipeId));
        }

        private static decimal TruncateAmount(decimal amount)
        {
            var factor = (decimal)Math.Pow(10, AMOUNT_DECIMALS);
            return Math.Truncate(amount * factor) / factor;
        }
    }
}
