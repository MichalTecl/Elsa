using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.ProductionService.Models;
using Elsa.Apps.ProductionService.Service.Process;
using Elsa.Apps.ProductionService.Service.Process.Steps;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.Model;
using Elsa.Commerce.Core.Production.Recipes;
using Elsa.Commerce.Core.Warehouse;
using Elsa.Common;
using Elsa.Common.Interfaces;
using Elsa.Common.Utils;
using Elsa.Core.Entities.Commerce.Inventory.Batches;
using Robowire;
using RobOrm.Core;

namespace Elsa.Apps.ProductionService.Service
{
    public class ProductionService : IProductionService
    {
        private static readonly Type[] s_steps = new[]
        {
            typeof(CheckSourceSegmentEditability),
            typeof(ApplySourceSegmentId),
            typeof(LoadRecipe),
            typeof(SanitizeReceivedRequest),
            typeof(ApplyResultingMaterial),            
            typeof(ValidateAmountAndPrice),
            typeof(CheckUniqueBatchNumber),
            typeof(SetComponents),
            typeof(AddBatchChangeWarning)
        };

        private static readonly object s_lock = new object();

        private readonly IServiceLocator _serviceLocator;
        private readonly ISession _session;
        private readonly IDatabase _database;
        private readonly Lazy<IMaterialBatchRepository> _batchRepository;
        private readonly IUnitRepository _unitRepository;
        private readonly IRecipeRepository _recipeRepository;
        private readonly Lazy<IMaterialBatchFacade> _batchFacade;

        public ProductionService(IServiceLocator serviceLocator, ISession session, IDatabase database, Lazy<IMaterialBatchRepository> batchRepository, IUnitRepository unitRepository,
            IRecipeRepository recipeRepository, Lazy<IMaterialBatchFacade> batchFacade)
        {
            _serviceLocator = serviceLocator;
            _session = session;
            _database = database;
            _batchRepository = batchRepository;
            _unitRepository = unitRepository;
            _recipeRepository = recipeRepository;
            _batchFacade = batchFacade;
        }


        public void ValidateRequest(ProductionRequest request)
        {
            //TODO i wouldn't even try to process multiple allocations in parallel, but should be optimized to lock by user (project?)
            lock (s_lock)
            {
                using (var tx = _database.OpenTransaction())
                {
                    Validate(request);

                    tx.Commit();
                }
            }
        }

        private ProductionRequestContext Validate(ProductionRequest request)
        {
            var context = new ProductionRequestContext(_session, request);

            foreach (var step in GetSteps())
            {
                step.Process(context);
            }

            request.IsFirstRound = false;
            request.IsValid = request.IsValid && request.Components.All(c => c.IsValid);

            return context;
        }

        public void ProcessRequest(ProductionRequest request)
        {
            lock (s_lock)
            {
                using (var tx = _database.OpenTransaction())
                {
                    Process(request);

                    tx.Commit();
                }
            }
        }

        public IList<IMaterialBatch> ProcessRequests(IList<ProductionRequest> requests)
        {
            var createdBatches = new List<IMaterialBatch>();

            if (requests == null || requests.Count == 0)
            {
                return createdBatches;
            }

            lock (s_lock)
            {
                var touchedMaterials = new HashSet<int>();

                try
                {
                    using (var tx = _database.OpenTransaction())
                    {
                        foreach (var request in requests)
                        {
                            CollectRecipeMaterials(request.RecipeId, touchedMaterials);

                            try
                            {
                                createdBatches.Add(Process(request));
                            }
                            catch (Exception ex)
                            {
                                throw new InvalidOperationException(
                                    $"Výroba šarže {request.ProducingBatchNumber} ({request.MaterialName}) selhala: {ex.Message} Celá hromadná výroba byla zrušena.", ex);
                            }
                        }

                        tx.Commit();
                    }
                }
                catch
                {
                    // Behem transakce se do cache mohly dostat stavy sarzi, ktere byly rollbackem zahozeny
                    foreach (var materialId in touchedMaterials)
                    {
                        _batchFacade.Value.ReleaseMaterialBatchesCache(materialId);
                    }

                    throw;
                }
            }

            return createdBatches;
        }

        private void CollectRecipeMaterials(int recipeId, HashSet<int> target)
        {
            var recipe = _recipeRepository.GetRecipe(recipeId);
            if (recipe == null)
            {
                return;
            }

            target.Add(recipe.ProducedMaterialId);

            foreach (var component in recipe.Components)
            {
                target.Add(component.MaterialId);
            }
        }

        private IMaterialBatch Process(ProductionRequest request)
        {
            var context = Validate(request);

            if (!request.IsValid)
            {
                throw new InvalidOperationException(request.Messages.FirstOrDefault()?.Text ??
                                                    request.Components.SelectMany(c => c.Messages)
                                                        .FirstOrDefault()?.Text ??
                                                    "chyba :(");
            }

            var components = new List<Tuple<BatchKey, Amount>>();

            foreach (var component in request.Components)
            {
                foreach (var aloc in component.Resolutions.Where(r => r.Amount > 0m))
                {
                    components.Add(new Tuple<BatchKey, Amount>(new BatchKey(component.MaterialId, aloc.BatchNumber), new Amount(aloc.Amount, _unitRepository.GetUnitBySymbol(aloc.UnitSymbol).Ensure())));
                }
            }

            return _batchRepository.Value.CreateBatchWithComponents(request.RecipeId, context.RequestedAmount,
                request.ProducingBatchNumber.Trim(), request.ProducingPrice ?? 0, components, request.SourceSegmentId);
        }

        private IEnumerable<IProductionRequestProcessingStep> GetSteps()
        {
            foreach (var stepType in s_steps)
            {
                yield return (IProductionRequestProcessingStep)_serviceLocator.InstantiateNow(stepType);
            }
        }
    }
}
