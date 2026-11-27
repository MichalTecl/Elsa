using System.Collections.Generic;
using Elsa.Apps.ProductionService.Models;

namespace Elsa.Apps.ProductionService.Service
{
    public interface IProductionService
    {
        void ValidateRequest(ProductionRequest request);
        void ProcessRequest(ProductionRequest request);

        /// <summary>
        /// Zpracuje vsechny pozadavky postupne v jedne transakci - pokud selze kterykoliv z nich, nevyrobi se nic.
        /// </summary>
        void ProcessRequests(IList<ProductionRequest> requests);
    }
}
