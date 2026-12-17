using System;
using Elsa.Core.Entities.Commerce.Common;
using Elsa.Core.Entities.Commerce.Common.Security;
using RobOrm.Core;
using RobOrm.SqlServer.Attributes;

namespace Elsa.Apps.Invoices.Entities
{
    [Entity]
    public interface IPurchaseInvoiceValidation : IIntIdEntity
    {
        int InvoiceId { get; set; }
        IPurchaseInvoice Invoice { get; }

        int? RowId { get; set; }
        IPurchaseInvoiceRow Row { get; }

        [NVarchar(2000, false)]
        string Message { get; set; }

        bool IsWarning { get; set; }

        /// <summary>
        /// User, ktery spustil validaci
        /// </summary>
        int? AuthorId { get; set; }
        IUser Author { get; }

        DateTime DetectDt { get; set; }

        /// <summary>
        /// Bud problem pri dalsi validaci uz nebyl nalezen (ResolveUserId == null), nebo slo o warning, ktery user schvalil (ResolveUserId != null)
        /// </summary>
        DateTime? ResolveDt { get; set; }

        int? ResolveUserId { get; set; }
        IUser ResolveUser { get; }
    }
}
