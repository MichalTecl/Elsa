namespace Elsa.Apps.ProductionService.Models.BulkProduction
{
    public class BulkProductionDiscardOptions
    {
        /// <summary>
        /// Lze nabidnout odepsani zbytku zdrojove sarze do odpadu (existuje typ udalosti a uzivatel ma pravo)
        /// </summary>
        public bool IsAvailable { get; set; }

        public bool RequiresNote { get; set; }

        public int MinNoteLength { get; set; }
    }
}
