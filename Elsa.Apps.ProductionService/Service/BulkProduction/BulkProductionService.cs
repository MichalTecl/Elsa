using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.ProductionService.Models;
using Elsa.Apps.ProductionService.Models.BulkProduction;
using Elsa.Commerce.Core.Production.Recipes;
using Elsa.Common.Interfaces;
using Elsa.Common.Utils;
using RobOrm.Core;

namespace Elsa.Apps.ProductionService.Service.BulkProduction
{
    public class BulkProductionService : IBulkProductionService
    {
        private const decimal AMOUNT_TOLERANCE = 0.0001m;
        private const int AMOUNT_DECIMALS = 4;

        private readonly IDatabase _database;
        private readonly ISession _session;
        private readonly IRecipeRepository _recipeRepository;
        private readonly IProductionService _productionService;

        public BulkProductionService(IDatabase database, ISession session, IRecipeRepository recipeRepository, IProductionService productionService)
        {
            _database = database;
            _session = session;
            _recipeRepository = recipeRepository;
            _productionService = productionService;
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

                selected.Add(new Tuple<BulkProductionItem, BulkProductionCandidate>(item, candidate));
            }

            var units = selected.Select(s => s.Item2.UnitSymbol).Distinct(StringComparer.InvariantCultureIgnoreCase).ToList();
            if (units.Count != 1)
            {
                throw new InvalidOperationException($"Hromadnou výrobu nelze spustit, protože vybrané položky nemají stejnou jednotku ({string.Join(", ", units)})");
            }

            var total = selected.Sum(s => s.Item1.Amount);
            if (request.ExpectedTotalAmount == null || Math.Abs(total - request.ExpectedTotalAmount.Value) > AMOUNT_TOLERANCE)
            {
                throw new InvalidOperationException("Zadané celkové množství nesouhlasí se součtem vybraných položek. Výroba nebyla spuštěna.");
            }

            var productionRequests = selected
                .OrderBy(s => s.Item2.TargetMaterialName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Item2.BatchNumber, StringComparer.CurrentCultureIgnoreCase)
                .Select(s => new ProductionRequest
                {
                    RecipeId = s.Item2.RecipeId,
                    MaterialName = s.Item2.TargetMaterialName,
                    ProducingBatchNumber = s.Item2.BatchNumber,
                    ProducingAmount = s.Item1.Amount,
                    ProducingUnitSymbol = s.Item2.UnitSymbol
                })
                .ToList();

            _productionService.ProcessRequests(productionRequests);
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
