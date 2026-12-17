using System.Collections.Generic;
using Elsa.Apps.Invoices.Entities;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// Validator dodavatelske faktury. Implementace se registruji v Registry (setup.For&lt;X&gt;().Use&lt;X&gt;()) a PurchaseInvoiceValidationRunner je postupne provola vsechny.
    /// Vyloucene (excluded) a jiz potvrzene radky se nevaliduji.
    /// </summary>
    public interface IPurchaseInvoiceValidator
    {
        IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice);
    }
}
