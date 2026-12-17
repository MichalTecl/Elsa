using System;
using Elsa.Core.Entities.Commerce.Common;
using RobOrm.Core;
using RobOrm.SqlServer.Attributes;

namespace Elsa.Apps.Invoices.Entities
{
    /// <summary>
    /// Zdrojovy dokument faktury. Samostatna tabulka, aby se binarni obsah nenacital pri vypisu faktur.
    /// </summary>
    [Entity]
    public interface IPurchaseInvoiceDocument : IIntIdEntity
    {
        int InvoiceId { get; set; }
        IPurchaseInvoice Invoice { get; }

        [NVarchar(500, true)]
        string SourceDocumentName { get; set; }

        /// <summary>
        /// Obsah souboru v Base64 (RobOrm nema overenou podporu byte[] / varbinary)
        /// </summary>
        [NVarchar(NVarchar.Max, true)]
        string SourceDocumentContentBase64 { get; set; }

        DateTime InsertDt { get; set; }
    }
}
