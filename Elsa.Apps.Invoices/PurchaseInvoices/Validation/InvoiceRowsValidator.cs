using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.Units;
using Elsa.Commerce.Core.VirtualProducts;
using Elsa.Common.Interfaces;
using Elsa.Core.Entities.Commerce.Inventory.Batches;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// Kontroly jednotlivych radku (prevzate z puvodniho importu XLS a z ulozeni sarze)
    /// </summary>
    public class InvoiceRowsValidator : IPurchaseInvoiceValidator
    {
        private const int MIN_BATCH_NUMBER_LENGTH = 3;

        private readonly IPurchaseInvoiceRepository _repository;
        private readonly IMaterialRepository _materialRepository;
        private readonly IUnitRepository _unitRepository;
        private readonly IUnitConversionHelper _conversionHelper;
        private readonly IDatabase _database;
        private readonly ISession _session;

        public InvoiceRowsValidator(IPurchaseInvoiceRepository repository, IMaterialRepository materialRepository, IUnitRepository unitRepository, IUnitConversionHelper conversionHelper, IDatabase database, ISession session)
        {
            _repository = repository;
            _materialRepository = materialRepository;
            _unitRepository = unitRepository;
            _conversionHelper = conversionHelper;
            _database = database;
            _session = session;
        }

        public IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice)
        {
            var activeRows = _repository.GetRows(invoice.Id).Where(r => r.ExcludeDt == null && r.ConfirmDt == null).ToList();

            foreach (var row in activeRows)
            {
                var label = PurchaseInvoiceTexts.RowLabel(row);

                var material = row.MaterialId == null ? null : _materialRepository.GetMaterialById(row.MaterialId.Value);
                if (material == null)
                {
                    yield return InvoiceValidationResult.Error($"{label}: není přiřazen materiál", row.Id);
                }
                else if (material.IsManufactured)
                {
                    yield return InvoiceValidationResult.Error($"{label}: materiál \"{material.Name}\" je vyráběný, nelze jej naskladnit z faktury", row.Id);
                }

                var amount = InvoiceValueParser.ParseDecimal(row.AmountText);
                if ((amount == null) || (amount.Value < 0.0001m))
                {
                    yield return InvoiceValidationResult.Error($"{label}: neplatné množství \"{row.AmountText}\"", row.Id);
                }

                var price = InvoiceValueParser.ParseDecimal(row.UntaxedPriceText);
                if ((price == null) || (price.Value < 0.0001m))
                {
                    yield return InvoiceValidationResult.Error($"{label}: neplatná cena \"{row.UntaxedPriceText}\"", row.Id);
                }

                var unit = string.IsNullOrWhiteSpace(row.UnitSymbol) ? null : _unitRepository.GetUnitBySymbol(row.UnitSymbol.Trim());
                if (unit == null)
                {
                    yield return InvoiceValidationResult.Error($"{label}: neznámá jednotka \"{row.UnitSymbol}\"", row.Id);
                }
                else if ((material != null) && !_conversionHelper.AreCompatible(material.NominalUnit.Id, unit.Id))
                {
                    yield return InvoiceValidationResult.Error($"{label}: jednotku \"{unit.Symbol}\" nelze použít pro materiál \"{material.Name}\"", row.Id);
                }

                if (material == null)
                {
                    continue;
                }

                var batchNumber = InvoiceValueParser.NormalizeText(row.BatchNumber);
                if (batchNumber == null)
                {
                    if (!material.AutomaticBatches)
                    {
                        yield return InvoiceValidationResult.Error($"{label}: pro materiál \"{material.Name}\" musí být uvedeno číslo šarže", row.Id);
                    }

                    continue;
                }

                if (batchNumber.Length < MIN_BATCH_NUMBER_LENGTH)
                {
                    yield return InvoiceValidationResult.Error($"{label}: číslo šarže musí mít alespoň {MIN_BATCH_NUMBER_LENGTH} znaky", row.Id);
                }

                if (BatchExists(material.Id, batchNumber))
                {
                    yield return InvoiceValidationResult.Error($"{label}: šarže \"{batchNumber}\" materiálu \"{material.Name}\" již existuje", row.Id);
                }

                var duplicateInInvoice = activeRows.Any(r => r.Id != row.Id
                                                             && r.MaterialId == row.MaterialId
                                                             && InvoiceValueParser.TextEquals(r.BatchNumber, batchNumber));
                if (duplicateInInvoice)
                {
                    yield return InvoiceValidationResult.Error($"{label}: šarže \"{batchNumber}\" materiálu \"{material.Name}\" je na faktuře vícekrát", row.Id);
                }
            }
        }

        private bool BatchExists(int materialId, string batchNumber)
        {
            var projectId = _session.Project.Id;

            return _database.SelectFrom<IMaterialBatch>()
                .Where(b => (b.ProjectId == projectId) && (b.MaterialId == materialId) && (b.BatchNumber == batchNumber))
                .Take(1)
                .Execute()
                .Any();
        }
    }
}
