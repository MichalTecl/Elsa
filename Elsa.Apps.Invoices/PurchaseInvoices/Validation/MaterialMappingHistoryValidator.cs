using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core.VirtualProducts;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// WARNING: stejny nazev polozky od dodavatele byl v minulosti prirazen k jinemu materialu v Else
    /// </summary>
    public class MaterialMappingHistoryValidator : IPurchaseInvoiceValidator
    {
        private readonly IPurchaseInvoiceRepository _repository;
        private readonly IMaterialRepository _materialRepository;

        public MaterialMappingHistoryValidator(IPurchaseInvoiceRepository repository, IMaterialRepository materialRepository)
        {
            _repository = repository;
            _materialRepository = materialRepository;
        }

        public IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice)
        {
            if (invoice.SupplierId == null)
            {
                yield break;
            }

            var rows = _repository.GetRows(invoice.Id)
                .Where(r => r.ExcludeDt == null && r.ConfirmDt == null && r.MaterialId != null && !string.IsNullOrWhiteSpace(r.SupplierMaterialIdentifier));

            foreach (var row in rows)
            {
                var otherMaterialIds = _repository.GetMappedRowsOfSupplier(invoice.SupplierId.Value, row.SupplierMaterialIdentifier, invoice.Id)
                    .Select(r => r.MaterialId.Value)
                    .Where(id => id != row.MaterialId.Value)
                    .Distinct()
                    .ToList();

                if (!otherMaterialIds.Any())
                {
                    continue;
                }

                var names = otherMaterialIds
                    .Select(id => _materialRepository.GetMaterialById(id)?.Name)
                    .Where(n => n != null)
                    .OrderBy(n => n);

                yield return InvoiceValidationResult.Warning(
                    $"{PurchaseInvoiceTexts.RowLabel(row)}: tato položka byla od dodavatele dříve přiřazena k jinému materiálu ({string.Join(", ", names)})",
                    row.Id);
            }
        }
    }
}
