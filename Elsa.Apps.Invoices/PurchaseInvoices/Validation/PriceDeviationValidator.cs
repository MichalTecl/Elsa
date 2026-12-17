using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.Units;
using Elsa.Commerce.Core.VirtualProducts;
using Elsa.Common;
using Elsa.Common.Interfaces;
using Elsa.Core.Entities.Commerce.Inventory;
using Elsa.Core.Entities.Commerce.Inventory.Batches;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// WARNING: jednotkova cena materialu se vyrazne lisi od posledniho naskladneni.
    /// Cilem je chytit preklep (napr. v desetinne carce). Porovnava se jednotkova cena v primarni mene a nominalni jednotce materialu
    /// (vcetne podilu dopravy) s posledni nakoupenou sarzi stejneho materialu.
    /// </summary>
    public class PriceDeviationValidator : IPurchaseInvoiceValidator
    {
        /// <summary>
        /// Warning, pokud je nova jednotkova cena vic nez PRICE_DEVIATION_FACTOR-krat vyssi nebo nizsi nez minule
        /// </summary>
        private const decimal PRICE_DEVIATION_FACTOR = 1.5m;

        private const int LOOKBACK_BATCHES = 20;

        private readonly IPurchaseInvoiceRepository _repository;
        private readonly PurchaseInvoicePriceCalculator _priceCalculator;
        private readonly IMaterialRepository _materialRepository;
        private readonly IUnitRepository _unitRepository;
        private readonly AmountProcessor _amountProcessor;
        private readonly IDatabase _database;
        private readonly ISession _session;

        public PriceDeviationValidator(IPurchaseInvoiceRepository repository, PurchaseInvoicePriceCalculator priceCalculator, IMaterialRepository materialRepository, IUnitRepository unitRepository, AmountProcessor amountProcessor, IDatabase database, ISession session)
        {
            _repository = repository;
            _priceCalculator = priceCalculator;
            _materialRepository = materialRepository;
            _unitRepository = unitRepository;
            _amountProcessor = amountProcessor;
            _database = database;
            _session = session;
        }

        public IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice)
        {
            var rows = _repository.GetRows(invoice.Id);
            var calculation = _priceCalculator.Calculate(invoice, rows);

            foreach (var row in rows.Where(r => r.ExcludeDt == null && r.ConfirmDt == null && r.MaterialId != null))
            {
                var result = ValidateRow(row, calculation);
                if (result != null)
                {
                    yield return result;
                }
            }
        }

        private InvoiceValidationResult ValidateRow(IPurchaseInvoiceRow row, InvoicePriceCalculation calculation)
        {
            var material = _materialRepository.GetMaterialById(row.MaterialId.Value);
            var unit = string.IsNullOrWhiteSpace(row.UnitSymbol) ? null : _unitRepository.GetUnitBySymbol(row.UnitSymbol.Trim());
            var amount = InvoiceValueParser.ParseDecimal(row.AmountText);
            var price = calculation.ForRow(row.Id)?.FinalPricePrimary;

            if ((material == null) || (unit == null) || (amount == null) || (amount.Value <= 0m) || (price == null) || (price.Value <= 0m))
            {
                // neplatne hodnoty hlasi InvoiceRowsValidator
                return null;
            }

            var currentUnitPrice = GetUnitPrice(price.Value, new Amount(amount.Value, unit), material.NominalUnit);
            if (currentUnitPrice == null)
            {
                return null;
            }

            var previousBatch = FindPreviousPurchasedBatch(material.Id, out var previousUnitPrice);
            if ((previousBatch == null) || (previousUnitPrice == null) || (previousUnitPrice.Value <= 0m))
            {
                return null;
            }

            var ratio = currentUnitPrice.Value / previousUnitPrice.Value;
            if ((ratio <= PRICE_DEVIATION_FACTOR) && (ratio >= (1m / PRICE_DEVIATION_FACTOR)))
            {
                return null;
            }

            var primarySymbol = calculation.PrimaryCurrencySymbol;
            var nominalSymbol = material.NominalUnit.Symbol;

            return InvoiceValidationResult.Warning(
                $"{PurchaseInvoiceTexts.RowLabel(row)}: jednotková cena ({InvoiceValueParser.FormatPrice(currentUnitPrice.Value)} {primarySymbol}/{nominalSymbol}) " +
                $"se výrazně liší od posledního naskladnění materiálu \"{material.Name}\" " +
                $"({InvoiceValueParser.FormatPrice(previousUnitPrice.Value)} {primarySymbol}/{nominalSymbol}, šarže {previousBatch.BatchNumber})",
                row.Id);
        }

        private IMaterialBatch FindPreviousPurchasedBatch(int materialId, out decimal? unitPrice)
        {
            unitPrice = null;

            var projectId = _session.Project.Id;
            var material = _materialRepository.GetMaterialById(materialId);

            var candidates = _database.SelectFrom<IMaterialBatch>()
                .Join(b => b.Unit)
                .Where(b => (b.ProjectId == projectId) && (b.MaterialId == materialId))
                .OrderByDesc(b => b.Created)
                .Take(LOOKBACK_BATCHES)
                .Execute()
                .Where(b => (b.RecipeId == null) && (b.Produced == null) && (b.Price > 0m) && (b.Volume > 0m));

            foreach (var batch in candidates)
            {
                var batchUnit = batch.Unit ?? _unitRepository.GetUnit(batch.UnitId);
                unitPrice = GetUnitPrice(batch.Price, new Amount(batch.Volume, batchUnit), material.NominalUnit);
                if (unitPrice != null)
                {
                    return batch;
                }
            }

            return null;
        }

        private decimal? GetUnitPrice(decimal price, Amount amount, IMaterialUnit nominalUnit)
        {
            try
            {
                var nominalAmount = _amountProcessor.Convert(amount, nominalUnit);
                if (nominalAmount.Value <= 0m)
                {
                    return null;
                }

                return price / nominalAmount.Value;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
