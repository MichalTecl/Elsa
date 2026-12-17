using Elsa.Common.Configuration;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Reading
{
    [ConfigClass]
    public class PurchaseInvoiceAiConfig
    {
        /// <summary>
        /// OpenAI model pro cteni faktur (musi umet PDF a obrazky)
        /// </summary>
        [ConfigEntry("PurchaseInvoices.AiModel", "\"gpt-4o\"", ConfigEntryScope.Project, ConfigEntryScope.Global)]
        public string AiModel { get; set; }
    }
}
