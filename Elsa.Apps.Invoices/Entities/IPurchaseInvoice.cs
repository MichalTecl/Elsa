using System;
using Elsa.Core.Entities.Commerce.Commerce;
using Elsa.Core.Entities.Commerce.Common;
using Elsa.Core.Entities.Commerce.Common.Security;
using RobOrm.Core;
using RobOrm.SqlServer.Attributes;

namespace Elsa.Apps.Invoices.Entities
{
    [Entity]
    public interface IPurchaseInvoice : IIntIdEntity
    {
        [NVarchar(100, true)]
        string InvoiceNumber { get; set; }

        [NVarchar(100, true)]
        string VarSymbol { get; set; }

        /// <summary>
        /// Datum z faktury, ulozene jako yyyy-MM-dd (pokud jde rozpoznat), jinak tak, jak bylo zadano
        /// </summary>
        [NVarchar(50, true)]
        string IssueDt { get; set; }

        /// <summary>
        /// Nazev dodavatele tak, jak je v dokumentu
        /// </summary>
        [NVarchar(300, true)]
        string SupplierName { get; set; }

        int? SupplierId { get; set; }
        ISupplier Supplier { get; }

        [NVarchar(20, true)]
        string CurrencySymbol { get; set; }

        [NVarchar(50, true)]
        string ShippingCostText { get; set; }

        [NVarchar(50, true)]
        string TotalPriceText { get; set; }

        DateTime InsertDt { get; set; }

        int InsertUserId { get; set; }
        IUser InsertUser { get; }

        DateTime? UpdateDt { get; set; }

        int? UpdateUserId { get; set; }
        IUser UpdateUser { get; }

        [NVarchar(NVarchar.Max, true)]
        string Note { get; set; }
    }
}
