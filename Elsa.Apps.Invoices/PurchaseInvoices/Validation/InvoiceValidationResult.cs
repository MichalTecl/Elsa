namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// Vysledek validace. Pro stejny problem musi validator generovat vzdy stejny text - podle (RowId, Message) se paruje se schvalenymi / vyresenymi problemy.
    /// </summary>
    public class InvoiceValidationResult
    {
        public int? RowId { get; set; }

        public bool IsWarning { get; set; }

        public string Message { get; set; }

        public static InvoiceValidationResult Error(string message, int? rowId = null)
        {
            return new InvoiceValidationResult { Message = message, RowId = rowId, IsWarning = false };
        }

        public static InvoiceValidationResult Warning(string message, int? rowId = null)
        {
            return new InvoiceValidationResult { Message = message, RowId = rowId, IsWarning = true };
        }
    }
}
