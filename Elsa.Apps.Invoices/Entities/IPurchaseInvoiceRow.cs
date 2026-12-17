using System;
using Elsa.Core.Entities.Commerce.Common;
using Elsa.Core.Entities.Commerce.Common.Security;
using Elsa.Core.Entities.Commerce.Inventory;
using RobOrm.Core;
using RobOrm.SqlServer.Attributes;

namespace Elsa.Apps.Invoices.Entities
{
    [Entity]
    public interface IPurchaseInvoiceRow : IIntIdEntity
    {
        int InvoiceId { get; set; }
        IPurchaseInvoice Invoice { get; }

        /// <summary>
        /// Poradi radku na fakture
        /// </summary>
        int SortOrder { get; set; }

        [NVarchar(200, true)]
        string SupplierBatchIdentifier { get; set; }

        /// <summary>
        /// Vychozi jako od dodavatele, nebo nastaveno uzivatelem, nebo null pokud se ma vygenerovat automaticky (material.AutomaticBatches)
        /// </summary>
        [NVarchar(64, true)]
        string BatchNumber { get; set; }

        [NVarchar(500, true)]
        string SupplierMaterialIdentifier { get; set; }

        int? MaterialId { get; set; }
        IMaterial Material { get; }

        [NVarchar(50, true)]
        string AmountText { get; set; }

        [NVarchar(20, true)]
        string UnitSymbol { get; set; }

        [NVarchar(50, true)]
        string UntaxedPriceText { get; set; }

        /// <summary>
        /// Sarze vytvorena z tohoto radku. Zamerne bez FK ([NotFk]) - pri smazani sarze se nastavuje na null (PurchaseInvoiceBatchDeletionHandler)
        /// </summary>
        [NotFk]
        int? MaterialBatchId { get; set; }

        DateTime? ConfirmDt { get; set; }

        int? ConfirmUserId { get; set; }
        IUser ConfirmUser { get; }

        DateTime? ExcludeDt { get; set; }

        int? ExcludeUserId { get; set; }
        IUser ExcludeUser { get; }
    }
}
