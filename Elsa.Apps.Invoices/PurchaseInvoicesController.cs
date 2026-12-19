using System.Collections.Generic;
using Elsa.Apps.Inventory;
using Elsa.Apps.Invoices.Model;
using Elsa.Apps.Invoices.PurchaseInvoices;
using Elsa.Common;
using Elsa.Common.Interfaces;
using Elsa.Common.Logging;
using Robowire.RoboApi;

namespace Elsa.Apps.Invoices
{
    /// <summary>
    /// Sprava dodavatelskych faktur. Kdo muze nahrat fakturu (MaterialStockInApp), muze spravovat i rozpracovane faktury.
    /// </summary>
    [Controller("purchaseInvoices")]
    public class PurchaseInvoicesController : ElsaControllerBase
    {
        private readonly PurchaseInvoiceFacade _facade;

        public PurchaseInvoicesController(IWebSession webSession, ILog log, PurchaseInvoiceFacade facade) : base(webSession, log)
        {
            _facade = facade;
        }

        public List<PurchaseInvoiceListItemModel> GetUnprocessed()
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            return _facade.GetUnprocessedInvoices();
        }

        public PurchaseInvoiceDetailModel GetInvoice(int invoiceId)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            return _facade.OpenDetail(invoiceId);
        }

        public PurchaseInvoiceDetailModel SaveInvoice(PurchaseInvoiceSaveRequest request)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            return _facade.Save(request);
        }

        public PurchaseInvoiceDetailModel ApproveWarning(int invoiceId, int validationId)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            return _facade.ApproveWarning(invoiceId, validationId);
        }

        public PurchaseInvoiceDetailModel Revalidate(int invoiceId)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            return _facade.Revalidate(invoiceId);
        }

        public void ConfirmInvoice(int invoiceId)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            _facade.Confirm(invoiceId);
        }

        public void DeleteInvoice(int invoiceId)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            _facade.Delete(invoiceId);
        }
    }
}
