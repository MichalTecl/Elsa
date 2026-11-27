using System;

namespace Elsa.Apps.ProductionService.Models.BulkProduction
{
    public class BulkProductionCandidate
    {
        public int RecipeId { get; set; }

        public string RequiredUserRole { get; set; }

        public int SourceMaterialId { get; set; }

        public string SourceMaterialName { get; set; }

        public int TargetMaterialId { get; set; }

        public string TargetMaterialName { get; set; }

        public string BatchNumber { get; set; }

        public string UnitSymbol { get; set; }

        public bool IntegerOnly { get; set; }

        public decimal ProducibleAmount { get; set; }

        public DateTime LastCreated { get; set; }

        public string Key => $"{RecipeId}_{SourceMaterialId}_{BatchNumber}";
    }
}
