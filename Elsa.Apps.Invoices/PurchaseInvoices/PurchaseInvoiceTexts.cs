using Elsa.Apps.Invoices.Entities;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    public static class PurchaseInvoiceTexts
    {
        public static string RowLabel(IPurchaseInvoiceRow row)
        {
            var identifier = InvoiceValueParser.NormalizeText(row.SupplierMaterialIdentifier);

            return identifier == null
                ? $"Položka {row.SortOrder + 1}"
                : $"Položka {row.SortOrder + 1} \"{identifier}\"";
        }
    }
}
