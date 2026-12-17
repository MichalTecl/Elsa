using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    public class PurchaseInvoiceRepository : IPurchaseInvoiceRepository
    {
        private readonly IDatabase _database;

        public PurchaseInvoiceRepository(IDatabase database)
        {
            _database = database;
        }

        public IPurchaseInvoice GetInvoice(int invoiceId)
        {
            return _database.SelectFrom<IPurchaseInvoice>()
                .Join(i => i.Supplier)
                .Join(i => i.InsertUser)
                .Join(i => i.UpdateUser)
                .Where(i => i.Id == invoiceId)
                .Take(1)
                .Execute()
                .FirstOrDefault();
        }

        public List<IPurchaseInvoiceRow> GetRows(int invoiceId)
        {
            return _database.SelectFrom<IPurchaseInvoiceRow>()
                .Where(r => r.InvoiceId == invoiceId)
                .Execute()
                .OrderBy(r => r.SortOrder)
                .ThenBy(r => r.Id)
                .ToList();
        }

        public List<IPurchaseInvoiceValidation> GetValidations(int invoiceId)
        {
            return _database.SelectFrom<IPurchaseInvoiceValidation>()
                .Where(v => v.InvoiceId == invoiceId)
                .Execute()
                .OrderBy(v => v.Id)
                .ToList();
        }

        public List<IPurchaseInvoice> GetUnprocessedInvoices()
        {
            var ids = new List<int>();

            _database.Sql()
                .ExecuteWithParams(
                    "SELECT i.Id FROM PurchaseInvoice i " +
                    "WHERE NOT EXISTS (SELECT 1 FROM PurchaseInvoiceRow r WHERE r.InvoiceId = i.Id AND r.ConfirmDt IS NOT NULL)")
                .ReadRows<int>(id => ids.Add(id));

            if (ids.Count == 0)
            {
                return new List<IPurchaseInvoice>(0);
            }

            return _database.SelectFrom<IPurchaseInvoice>()
                .Join(i => i.Supplier)
                .Join(i => i.InsertUser)
                .Join(i => i.UpdateUser)
                .Where(i => i.Id.InCsv(ids))
                .Execute()
                .OrderByDescending(i => i.UpdateDt ?? i.InsertDt)
                .ToList();
        }

        public bool IsProcessed(int invoiceId)
        {
            return _database.SelectFrom<IPurchaseInvoiceRow>()
                .Where(r => r.InvoiceId == invoiceId)
                .Execute()
                .Any(r => r.ConfirmDt != null);
        }

        public IPurchaseInvoice FindUnprocessedInvoice(string invoiceNumber, int? supplierId, string supplierName)
        {
            invoiceNumber = InvoiceValueParser.NormalizeText(invoiceNumber);
            if (invoiceNumber == null)
            {
                return null;
            }

            var candidates = _database.SelectFrom<IPurchaseInvoice>()
                .Where(i => i.InvoiceNumber == invoiceNumber)
                .Execute()
                .Where(i => (supplierId != null && i.SupplierId != null)
                    ? i.SupplierId == supplierId
                    : InvoiceValueParser.TextEquals(i.SupplierName, supplierName))
                .OrderByDescending(i => i.Id)
                .ToList();

            return candidates.FirstOrDefault(c => !IsProcessed(c.Id));
        }

        public int? FindSupplierIdUsedForName(string supplierName, int exceptInvoiceId)
        {
            supplierName = InvoiceValueParser.NormalizeText(supplierName);
            if (supplierName == null)
            {
                return null;
            }

            return _database.SelectFrom<IPurchaseInvoice>()
                .Where(i => i.SupplierName == supplierName)
                .Execute()
                .Where(i => i.Id != exceptInvoiceId && i.SupplierId != null)
                .OrderByDescending(i => i.Id)
                .Select(i => i.SupplierId)
                .FirstOrDefault();
        }

        public int? FindMaterialIdUsedForIdentifier(string supplierMaterialIdentifier, int? supplierId, int exceptInvoiceId)
        {
            supplierMaterialIdentifier = InvoiceValueParser.NormalizeText(supplierMaterialIdentifier);
            if (supplierMaterialIdentifier == null)
            {
                return null;
            }

            var mappedRows = _database.SelectFrom<IPurchaseInvoiceRow>()
                .Join(r => r.Invoice)
                .Where(r => r.SupplierMaterialIdentifier == supplierMaterialIdentifier)
                .Execute()
                .Where(r => r.InvoiceId != exceptInvoiceId && r.MaterialId != null)
                .OrderByDescending(r => r.Id)
                .ToList();

            var preferred = mappedRows.FirstOrDefault(r => supplierId != null && r.Invoice?.SupplierId == supplierId) ?? mappedRows.FirstOrDefault();

            return preferred?.MaterialId;
        }

        public List<IPurchaseInvoiceRow> GetMappedRowsOfSupplier(int supplierId, string supplierMaterialIdentifier, int exceptInvoiceId)
        {
            supplierMaterialIdentifier = InvoiceValueParser.NormalizeText(supplierMaterialIdentifier);
            if (supplierMaterialIdentifier == null)
            {
                return new List<IPurchaseInvoiceRow>(0);
            }

            return _database.SelectFrom<IPurchaseInvoiceRow>()
                .Join(r => r.Invoice)
                .Where(r => r.SupplierMaterialIdentifier == supplierMaterialIdentifier)
                .Execute()
                .Where(r => r.InvoiceId != exceptInvoiceId && r.MaterialId != null && r.Invoice?.SupplierId == supplierId)
                .OrderByDescending(r => r.Id)
                .ToList();
        }

        public List<IPurchaseInvoice> GetProcessedInvoicesOfSupplier(int supplierId, int exceptInvoiceId)
        {
            var ids = new List<int>();

            _database.Sql()
                .ExecuteWithParams(
                    "SELECT i.Id FROM PurchaseInvoice i " +
                    "WHERE i.SupplierId = {0} AND i.Id <> {1} " +
                    "AND EXISTS (SELECT 1 FROM PurchaseInvoiceRow r WHERE r.InvoiceId = i.Id AND r.ConfirmDt IS NOT NULL)",
                    supplierId,
                    exceptInvoiceId)
                .ReadRows<int>(id => ids.Add(id));

            if (ids.Count == 0)
            {
                return new List<IPurchaseInvoice>(0);
            }

            return _database.SelectFrom<IPurchaseInvoice>()
                .Where(i => i.Id.InCsv(ids))
                .Execute()
                .OrderByDescending(i => i.Id)
                .ToList();
        }

        public void DeleteInvoice(int invoiceId)
        {
            using (var tx = _database.OpenTransaction())
            {
                var invoice = _database.SelectFrom<IPurchaseInvoice>().Where(i => i.Id == invoiceId).Take(1).Execute().FirstOrDefault();
                if (invoice == null)
                {
                    throw new InvalidOperationException("Faktura neexistuje");
                }

                if (IsProcessed(invoiceId))
                {
                    throw new InvalidOperationException("Zpracovanou fakturu nelze smazat");
                }

                _database.DeleteAll(GetValidations(invoiceId));
                _database.DeleteAll(GetRows(invoiceId));
                _database.DeleteAll(_database.SelectFrom<IPurchaseInvoiceDocument>().Where(d => d.InvoiceId == invoiceId).Execute().ToList());
                _database.Delete(invoice);

                tx.Commit();
            }
        }
    }
}
