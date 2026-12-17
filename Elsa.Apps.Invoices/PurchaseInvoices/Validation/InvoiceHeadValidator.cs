using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.VirtualProducts;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// Zakladni kontroly hlavicky faktury (prevzate z puvodniho importu XLS)
    /// </summary>
    public class InvoiceHeadValidator : IPurchaseInvoiceValidator
    {
        private const decimal PRICE_SUM_TOLERANCE = 0.1m;

        private readonly IPurchaseInvoiceRepository _repository;
        private readonly ISupplierRepository _supplierRepository;
        private readonly ICurrencyRepository _currencyRepository;
        private readonly IMaterialRepository _materialRepository;
        private readonly PurchaseInvoicePriceCalculator _priceCalculator;

        public InvoiceHeadValidator(IPurchaseInvoiceRepository repository, ISupplierRepository supplierRepository, ICurrencyRepository currencyRepository, IMaterialRepository materialRepository, PurchaseInvoicePriceCalculator priceCalculator)
        {
            _repository = repository;
            _supplierRepository = supplierRepository;
            _currencyRepository = currencyRepository;
            _materialRepository = materialRepository;
            _priceCalculator = priceCalculator;
        }

        public IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice)
        {
            var rows = _repository.GetRows(invoice.Id);
            var activeRows = rows.Where(r => r.ExcludeDt == null).ToList();

            if (string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
            {
                yield return InvoiceValidationResult.Error("Chybí číslo faktury");
            }

            if (invoice.SupplierId == null)
            {
                yield return string.IsNullOrWhiteSpace(invoice.SupplierName)
                    ? InvoiceValidationResult.Error("Chybí dodavatel")
                    : InvoiceValidationResult.Error($"Neznámý dodavatel \"{invoice.SupplierName}\"");
            }
            else if (_supplierRepository.GetSupplier(invoice.SupplierId.Value) == null)
            {
                yield return InvoiceValidationResult.Error("Vybraný dodavatel neexistuje");
            }

            if (string.IsNullOrWhiteSpace(invoice.CurrencySymbol))
            {
                yield return InvoiceValidationResult.Error("Chybí měna");
            }
            else if (_currencyRepository.GetCurrency(invoice.CurrencySymbol.Trim()) == null)
            {
                yield return InvoiceValidationResult.Error($"Neznámá měna \"{invoice.CurrencySymbol}\"");
            }
            else
            {
                var calculation = _priceCalculator.Calculate(invoice, rows);
                if ((calculation.ExchangeRate == null) && activeRows.Any())
                {
                    yield return InvoiceValidationResult.Error($"Není dostupný kurz {invoice.CurrencySymbol.Trim()} → {calculation.PrimaryCurrencySymbol}");
                }
            }

            if (string.IsNullOrWhiteSpace(invoice.IssueDt))
            {
                yield return InvoiceValidationResult.Error("Chybí datum faktury");
            }
            else if (InvoiceValueParser.ParseDate(invoice.IssueDt) == null)
            {
                yield return InvoiceValidationResult.Error($"Neplatné datum faktury \"{invoice.IssueDt}\"");
            }

            var shippingValid = string.IsNullOrWhiteSpace(invoice.ShippingCostText) || (InvoiceValueParser.ParseDecimal(invoice.ShippingCostText) != null);
            if (!shippingValid)
            {
                yield return InvoiceValidationResult.Error($"Neplatná cena dopravy \"{invoice.ShippingCostText}\"");
            }

            var total = InvoiceValueParser.ParseDecimal(invoice.TotalPriceText);
            if (string.IsNullOrWhiteSpace(invoice.TotalPriceText))
            {
                yield return InvoiceValidationResult.Error("Chybí celková cena");
            }
            else if (total == null)
            {
                yield return InvoiceValidationResult.Error($"Neplatná celková cena \"{invoice.TotalPriceText}\"");
            }

            if (!activeRows.Any())
            {
                yield return InvoiceValidationResult.Error("Faktura nemá žádné položky k naskladnění");
            }

            // kontrola souctu - celkova cena na fakture obsahuje i vyloucene radky
            var rowPrices = rows.Select(r => InvoiceValueParser.ParseDecimal(r.UntaxedPriceText)).ToList();
            if (shippingValid && (total != null) && rowPrices.All(p => p != null) && rows.Any())
            {
                var shipping = InvoiceValueParser.ParseDecimal(invoice.ShippingCostText) ?? 0m;
                var itemsTotal = rowPrices.Sum(p => p.Value);

                if (Math.Abs(itemsTotal + shipping - total.Value) > PRICE_SUM_TOLERANCE)
                {
                    yield return InvoiceValidationResult.Error(
                        $"Součet cen položek ({InvoiceValueParser.FormatPrice(itemsTotal)}) + cena dopravy ({InvoiceValueParser.FormatPrice(shipping)}) " +
                        $"neodpovídá celkové ceně ({InvoiceValueParser.FormatPrice(total.Value)})");
                }
            }

            if (string.IsNullOrWhiteSpace(invoice.VarSymbol))
            {
                var requiresInvoice = activeRows
                    .Where(r => r.MaterialId != null)
                    .Select(r => _materialRepository.GetMaterialById(r.MaterialId.Value))
                    .Any(m => m?.RequiresInvoice == true);

                if (requiresInvoice)
                {
                    yield return InvoiceValidationResult.Error("Chybí variabilní symbol");
                }
            }
        }
    }
}
