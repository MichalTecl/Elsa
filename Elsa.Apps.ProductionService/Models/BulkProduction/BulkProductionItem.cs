namespace Elsa.Apps.ProductionService.Models.BulkProduction
{
    public class BulkProductionItem
    {
        public int RecipeId { get; set; }

        public int SourceMaterialId { get; set; }

        public string BatchNumber { get; set; }

        public decimal Amount { get; set; }
    }
}
