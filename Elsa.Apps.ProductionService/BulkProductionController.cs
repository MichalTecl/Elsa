using System.Collections.Generic;
using System.Linq;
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

        public BulkProductionDiscardOptions GetDiscardOptions()
        {
            EnsureUserRight(InventoryUserRights.BulkProduction);

            var options = _bulkProductionService.GetDiscardOptions();
            options.IsAvailable = options.IsAvailable && HasUserRight(InventoryUserRights.StockEventsCreation);

            return options;
        }

        public void Produce(BulkProductionRequest request)
        {
            EnsureUserRight(InventoryUserRights.BulkProduction);

            request.Ensure("Request object required");

            if (request.Items != null && request.Items.Any(i => i.DiscardRemainder))
            {
                EnsureUserRight(InventoryUserRights.StockEventsCreation);
            }

            _bulkProductionService.Produce(request);
        }
    }
}
