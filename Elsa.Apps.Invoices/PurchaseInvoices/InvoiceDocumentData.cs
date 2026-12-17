using System;
using System.Collections.Generic;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    /// <summary>
    /// Data vytazena ze vstupniho dokumentu faktury - nezavisle na formatu (zatim XLS sablona, v budoucnu treba PDF)
    /// </summary>
    public class InvoiceDocumentData
    {
        public string InvoiceNumber { get; set; }

        public string VarSymbol { get; set; }

        public DateTime? IssueDt { get; set; }

        public string SupplierName { get; set; }

        public string CurrencySymbol { get; set; }

        public decimal? ShippingCost { get; set; }

        public decimal? TotalPrice { get; set; }

        public List<InvoiceDocumentItem> Items { get; set; } = new List<InvoiceDocumentItem>();
    }

    public class InvoiceDocumentItem
    {
        public string BatchIdentifier { get; set; }

        public string MaterialIdentifier { get; set; }

        public decimal? Amount { get; set; }

        public string UnitSymbol { get; set; }

        public decimal? UntaxedPrice { get; set; }
    }
}
