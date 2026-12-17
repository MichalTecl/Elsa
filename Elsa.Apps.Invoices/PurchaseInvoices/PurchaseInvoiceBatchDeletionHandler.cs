using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core.Warehouse;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    /// <summary>
    /// Pri smazani sarze zrusi referenci z radku faktury (PurchaseInvoiceRow.MaterialBatchId = null)
    /// </summary>
    public class PurchaseInvoiceBatchDeletionHandler : IMaterialBatchDeletionHandler
    {
        private readonly IDatabase _database;

        public PurchaseInvoiceBatchDeletionHandler(IDatabase database)
        {
            _database = database;
        }

        public void OnBatchDeleting(int batchId)
        {
            var rows = _database.SelectFrom<IPurchaseInvoiceRow>()
                .Where(r => r.MaterialBatchId == batchId)
                .Execute()
                .ToList();

            foreach (var row in rows)
            {
                row.MaterialBatchId = null;
                _database.Save(row);
            }
        }
    }
}
