using System.Collections.Generic;
using Elsa.Apps.Invoices.Entities;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    public interface IPurchaseInvoiceRepository
    {
        IPurchaseInvoice GetInvoice(int invoiceId);

        List<IPurchaseInvoiceRow> GetRows(int invoiceId);

        List<IPurchaseInvoiceValidation> GetValidations(int invoiceId);

        /// <summary>
        /// Rozpracovane faktury = zadny radek jeste nebyl potvrzen (ConfirmDt == null u vsech radku)
        /// </summary>
        List<IPurchaseInvoice> GetUnprocessedInvoices();

        bool IsProcessed(int invoiceId);

        IPurchaseInvoice FindUnprocessedInvoice(string invoiceNumber, int? supplierId, string supplierName);

        /// <summary>
        /// Dodavatel, ktery byl pro stejny nazev dodavatele z dokumentu vybran v nektere drivejsi fakture
        /// </summary>
        int? FindSupplierIdUsedForName(string supplierName, int exceptInvoiceId);

        /// <summary>
        /// Material, ktery byl pro stejne oznaceni polozky od dodavatele prirazen v nektere drivejsi fakture (prednostne od stejneho dodavatele)
        /// </summary>
        int? FindMaterialIdUsedForIdentifier(string supplierMaterialIdentifier, int? supplierId, int exceptInvoiceId);

        /// <summary>
        /// Radky jinych faktur stejneho dodavatele se stejnym oznacenim polozky, ktere maji prirazeny material
        /// </summary>
        List<IPurchaseInvoiceRow> GetMappedRowsOfSupplier(int supplierId, string supplierMaterialIdentifier, int exceptInvoiceId);

        /// <summary>
        /// Zpracovane faktury dodavatele (od nejnovejsi)
        /// </summary>
        List<IPurchaseInvoice> GetProcessedInvoicesOfSupplier(int supplierId, int exceptInvoiceId);

        void DeleteInvoice(int invoiceId);
    }
}
