using System.Collections.Generic;
using Elsa.Apps.ProductionService.Models;
using Elsa.Core.Entities.Commerce.Inventory.Batches;

namespace Elsa.Apps.ProductionService.Service
{
    public interface IProductionService
    {
        void ValidateRequest(ProductionRequest request);
        void ProcessRequest(ProductionRequest request);

        /// <summary>
        /// Zpracuje vsechny pozadavky postupne v jedne transakci - pokud selze kterykoliv z nich, nevyrobi se nic.
        /// Vraci vytvorene sarze ve stejnem poradi jako pozadavky.
        /// </summary>
        IList<IMaterialBatch> ProcessRequests(IList<ProductionRequest> requests);
    }
}
