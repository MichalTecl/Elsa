using Elsa.Apps.Invoices.Model;

namespace Elsa.Apps.Invoices
{
    public interface IInvoiceFileProcessor
    {
        /// <summary>
        /// Zalozi / aktualizuje dodavatelskou fakturu z nahraneho souboru
        /// </summary>
        InvoiceUploadResult ProcessFile(InvoiceModel model, string fileName, byte[] fileContent, bool allowUpdateOfUnprocessed);
    }
}
