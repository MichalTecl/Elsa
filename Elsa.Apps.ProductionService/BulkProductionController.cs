using System.Collections.Generic;
using Elsa.Apps.Inventory;
using Elsa.Apps.ProductionService.Models.BulkProduction;
using Elsa.Apps.ProductionService.Service.BulkProduction;
using Elsa.Common;
using Elsa.Common.Interfaces;
using Elsa.Common.Logging;
using Elsa.Common.Utils;
using Robowire.RoboApi;

namespace Elsa.Apps.ProductionService
{
    [Controller("BulkProduction")]
    public class BulkProductionController : ElsaControllerBase
    {
        private readonly IBulkProductionService _bulkProductionService;

        public BulkProductionController(IWebSession webSession, ILog log, IBulkProductionService bulkProductionService) : base(webSession, log)
        {
            _bulkProductionService = bulkProductionService;
        }

        public IEnumerable<string> GetRecipeNames()
        {
            EnsureUserRight(InventoryUserRights.BulkProduction);

            return _bulkProductionService.GetRecipeNames();
        }

        public IEnumerable<BulkProductionCandidate> GetCandidates(string recipeName)
        {
            EnsureUserRight(InventoryUserRights.BulkProduction);

            return _bulkProductionService.GetCandidates(recipeName);
        }

        public void Produce(BulkProductionRequest request)
        {
            EnsureUserRight(InventoryUserRights.BulkProduction);

            _bulkProductionService.Produce(request.Ensure("Request object required"));
        }
    }
}
