using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    /// <summary>
    /// Vypocet vysledne ceny radku: cena polozky + podil na doprave (pomerne podle ceny, jen mezi nevyloucenymi radky), prevedeno do primarni meny aktualnim kurzem.
    /// </summary>
    public class PurchaseInvoicePriceCalculator
    {
        private readonly ICurrencyRepository _currencyRepository;

        public PurchaseInvoicePriceCalculator(ICurrencyRepository currencyRepository)
        {
            _currencyRepository = currencyRepository;
        }

        public InvoicePriceCalculation Calculate(IPurchaseInvoice invoice, IList<IPurchaseInvoiceRow> rows)
        {
            var result = new InvoicePriceCalculation();

            var currencySymbol = InvoiceValueParser.NormalizeText(invoice.CurrencySymbol) ?? "?";
            var mainCurrency = _currencyRepository.GetAllCurrencies().FirstOrDefault(c => c.IsProjectMainCurrency);
            var mainSymbol = mainCurrency?.Symbol ?? "?";

            result.PrimaryCurrencySymbol = mainSymbol;

            string currencyError = null;
            decimal? rate = null;

            var currency = currencySymbol == "?" ? null : _currencyRepository.GetCurrency(currencySymbol);
            if (currency == null)
            {
                currencyError = $"Neznámá měna \"{invoice.CurrencySymbol}\"";
            }
            else if (currency.IsProjectMainCurrency)
            {
                rate = 1m;
            }
            else if (mainCurrency == null)
            {
                currencyError = "Není nastavena domácí měna";
            }
            else
            {
                rate = _currencyRepository.GetCurrencyRate(currency, mainCurrency)?.Rate;
                if (rate == null)
                {
                    currencyError = $"Není dostupný kurz {currency.Symbol} → {mainSymbol}";
                }
            }

            result.ExchangeRate = rate;

            var shippingInvalid = !string.IsNullOrWhiteSpace(invoice.ShippingCostText) && (InvoiceValueParser.ParseDecimal(invoice.ShippingCostText) == null);
            var shipping = InvoiceValueParser.ParseDecimal(invoice.ShippingCostText) ?? 0m;

            var includedPrices = rows.Where(r => r.ExcludeDt == null)
                .Select(r => InvoiceValueParser.ParseDecimal(r.UntaxedPriceText))
                .ToList();

            var sumIncluded = includedPrices.Where(p => p != null).Sum(p => p.Value);
            var allIncludedPricesValid = includedPrices.All(p => p != null);

            foreach (var row in rows)
            {
                var calc = new RowPriceCalculation { RowId = row.Id };
                result.Rows.Add(calc);

                if (row.ExcludeDt != null)
                {
                    calc.Explanation.Add("Řádek je vyloučen - nevstupuje do Elsy a nemá podíl na dopravě.");
                    continue;
                }

                var price = InvoiceValueParser.ParseDecimal(row.UntaxedPriceText);
                if (price == null)
                {
                    calc.Error = "Neplatná cena položky";
                    continue;
                }

                if (shippingInvalid)
                {
                    calc.Error = "Neplatná cena dopravy";
                    continue;
                }

                if ((Math.Abs(shipping) > 0m) && !allIncludedPricesValid)
                {
                    calc.Error = "Nelze rozpočítat dopravu - některá položka nemá platnou cenu";
                    continue;
                }

                var share = sumIncluded > 0m ? price.Value / sumIncluded : 0m;
                var shippingShare = Math.Round(shipping * share, 4);
                var final = price.Value + shippingShare;

                calc.FinalPrice = final;

                calc.Explanation.Add($"Cena položky: {InvoiceValueParser.FormatPrice(price.Value)} {currencySymbol}");

                if (Math.Abs(shipping) > 0m)
                {
                    calc.Explanation.Add($"Podíl na dopravě: {InvoiceValueParser.FormatPrice(shipping)} {currencySymbol} × " +
                                         $"({InvoiceValueParser.FormatPrice(price.Value)} / {InvoiceValueParser.FormatPrice(sumIncluded)} = {InvoiceValueParser.FormatDecimal(Math.Round(share, 4))}) " +
                                         $"= {InvoiceValueParser.FormatPrice(shippingShare)} {currencySymbol}");

                    calc.Explanation.Add($"Celkem v měně faktury: {InvoiceValueParser.FormatPrice(price.Value)} + {InvoiceValueParser.FormatPrice(shippingShare)} " +
                                         $"= {InvoiceValueParser.FormatPrice(final)} {currencySymbol}");
                }
                else
                {
                    calc.Explanation.Add("Faktura nemá cenu dopravy.");
                }

                if (rate == null)
                {
                    calc.Error = currencyError;
                    continue;
                }

                var primary = Math.Round(final * rate.Value, 4);
                calc.FinalPricePrimary = primary;

                if (rate.Value != 1m)
                {
                    calc.Explanation.Add($"Převod {currencySymbol} → {mainSymbol}: {InvoiceValueParser.FormatPrice(final)} {currencySymbol} × kurz {InvoiceValueParser.FormatDecimal(rate.Value)} " +
                                         $"= {InvoiceValueParser.FormatPrice(primary)} {mainSymbol}");
                    calc.Explanation.Add("Použit aktuální kurz; definitivní cena se určí při naskladnění.");
                }
            }

            return result;
        }
    }

    public class InvoicePriceCalculation
    {
        public string PrimaryCurrencySymbol { get; set; }

        public decimal? ExchangeRate { get; set; }

        public List<RowPriceCalculation> Rows { get; } = new List<RowPriceCalculation>();

        public RowPriceCalculation ForRow(int rowId)
        {
            return Rows.FirstOrDefault(r => r.RowId == rowId);
        }
    }

    public class RowPriceCalculation
    {
        public int RowId { get; set; }

        /// <summary>
        /// Cena v mene faktury vcetne podilu na doprave
        /// </summary>
        public decimal? FinalPrice { get; set; }

        /// <summary>
        /// Cena v primarni mene (aktualni kurz)
        /// </summary>
        public decimal? FinalPricePrimary { get; set; }

        public string Error { get; set; }

        public List<string> Explanation { get; } = new List<string>();
    }
}
