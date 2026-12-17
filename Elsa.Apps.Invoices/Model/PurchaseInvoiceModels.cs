using System.Collections.Generic;

namespace Elsa.Apps.Invoices.Model
{
    public class InvoiceUploadResult
    {
        public int? InvoiceId { get; set; }

        /// <summary>
        /// Soubor by aktualizoval existujici rozpracovanou fakturu - je potreba potvrzeni uzivatele a opakovany upload s allowUpdate=true
        /// </summary>
        public bool RequiresUpdateConfirmation { get; set; }

        public string ConfirmationMessage { get; set; }
    }

    public class PurchaseInvoiceListItemModel
    {
        public int Id { get; set; }

        public string LastChangeDt { get; set; }

        public string LastChangeUser { get; set; }

        public string Supplier { get; set; }

        public string InvoiceNumber { get; set; }

        public bool HasErrors { get; set; }

        public bool HasWarnings { get; set; }
    }

    public class PurchaseInvoiceDetailModel
    {
        public int Id { get; set; }

        public string InvoiceNumber { get; set; }

        public string VarSymbol { get; set; }

        /// <summary>
        /// yyyy-MM-dd pro input type=date
        /// </summary>
        public string IssueDt { get; set; }

        public string Supplier { get; set; }

        public string SupplierFromDocument { get; set; }

        public string CurrencySymbol { get; set; }

        public string ShippingCostText { get; set; }

        public string TotalPriceText { get; set; }

        public string Note { get; set; }

        public string CreatedInfo { get; set; }

        public string ChangedInfo { get; set; }

        public string PrimaryCurrencySymbol { get; set; }

        public bool IsProcessed { get; set; }

        public bool HasErrors { get; set; }

        public bool HasWarnings { get; set; }

        public bool CanConfirm { get; set; }

        public List<PurchaseInvoiceRowModel> Rows { get; set; } = new List<PurchaseInvoiceRowModel>();

        public List<PurchaseInvoiceIssueModel> Issues { get; set; } = new List<PurchaseInvoiceIssueModel>();
    }

    public class PurchaseInvoiceRowModel
    {
        public int RowId { get; set; }

        public int Position { get; set; }

        public string SupplierMaterialIdentifier { get; set; }

        public string SupplierBatchIdentifier { get; set; }

        public string BatchNumber { get; set; }

        public string MaterialName { get; set; }

        public string AmountText { get; set; }

        public string UnitSymbol { get; set; }

        public List<string> UnitOptions { get; set; } = new List<string>();

        public string UntaxedPriceText { get; set; }

        public bool IsExcluded { get; set; }

        public bool IsConfirmed { get; set; }

        public string FinalPriceText { get; set; }

        public List<string> PriceExplanation { get; set; } = new List<string>();

        public bool HasError { get; set; }

        public bool HasWarning { get; set; }
    }

    public class PurchaseInvoiceIssueModel
    {
        public int Id { get; set; }

        public int? RowId { get; set; }

        public string Message { get; set; }

        public bool IsWarning { get; set; }

        public bool IsApproved { get; set; }

        public string ApprovedInfo { get; set; }
    }

    public class PurchaseInvoiceSaveRequest
    {
        public int InvoiceId { get; set; }

        public string InvoiceNumber { get; set; }

        public string VarSymbol { get; set; }

        public string IssueDt { get; set; }

        public string Supplier { get; set; }

        public string CurrencySymbol { get; set; }

        public string ShippingCostText { get; set; }

        public string TotalPriceText { get; set; }

        public string Note { get; set; }

        public List<PurchaseInvoiceRowSaveRequest> Rows { get; set; } = new List<PurchaseInvoiceRowSaveRequest>();
    }

    public class PurchaseInvoiceRowSaveRequest
    {
        public int RowId { get; set; }

        public string BatchNumber { get; set; }

        public string MaterialName { get; set; }

        public string AmountText { get; set; }

        public string UnitSymbol { get; set; }

        public string UntaxedPriceText { get; set; }

        public bool IsExcluded { get; set; }
    }
}
