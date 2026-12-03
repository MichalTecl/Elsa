using System.Collections.Generic;

namespace Elsa.Apps.ProductionService.Models.BulkProduction
{
    public class BulkProductionRequest
    {
        public string RecipeName { get; set; }

        public List<BulkProductionItem> Items { get; set; } = new List<BulkProductionItem>();
    }
}
