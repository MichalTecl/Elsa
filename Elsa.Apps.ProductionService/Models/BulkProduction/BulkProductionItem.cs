namespace Elsa.Apps.ProductionService.Models.BulkProduction
{
    public class BulkProductionItem
    {
        public int RecipeId { get; set; }

        public int SourceMaterialId { get; set; }

        public string BatchNumber { get; set; }

        public decimal Amount { get; set; }

        /// <summary>
        /// Obsluha potvrdila, ze zbytek zdrojove sarze zustane nezpracovany
        /// </summary>
        public bool RemainderConfirmed { get; set; }

        /// <summary>
        /// Zbytek zdrojove sarze, ktery se nezpracuje, se pred vyrobou odepise do odpadu
        /// </summary>
        public bool DiscardRemainder { get; set; }

        public string DiscardNote { get; set; }
    }
}
