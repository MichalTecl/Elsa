using System.Collections.Generic;

namespace Elsa.Apps.ProductionService.Models.BulkProduction
{
    public class BulkProductionRequest
    {
        public string RecipeName { get; set; }

        /// <summary>
        /// Celkove mnozstvi, ktere uzivatel kontrolne zadal v potvrzovacim dialogu
        /// </summary>
        public decimal? ExpectedTotalAmount { get; set; }

        public List<BulkProductionItem> Items { get; set; } = new List<BulkProductionItem>();
    }
}
