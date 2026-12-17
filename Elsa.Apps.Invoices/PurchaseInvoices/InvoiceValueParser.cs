using System;
using System.Globalization;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    /// <summary>
    /// Prevody textovych hodnot faktury. Hodnoty na fakture jsou ulozene jako text, aby slo ulozit i neplatny vstup (a nahlasit ho validaci).
    /// </summary>
    public static class InvoiceValueParser
    {
        private const string ISO_DATE_FORMAT = "yyyy-MM-dd";

        private static readonly CultureInfo _czechCulture = CultureInfo.GetCultureInfo("cs-CZ");

        private static readonly string[] _acceptedDateFormats =
        {
            ISO_DATE_FORMAT,
            "d.M.yyyy",
            "d. M. yyyy",
            "d.M.yy",
            "dd.MM.yyyy HH:mm",
            "dd.MM.yy HH:mm"
        };

        public static decimal? ParseDecimal(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var normalized = text.Trim()
                .Replace(" ", string.Empty)
                .Replace("\u00A0", string.Empty)
                .Replace(",", ".");

            if (decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result))
            {
                return result;
            }

            return null;
        }

        public static string FormatDecimal(decimal value)
        {
            return value.ToString("0.####", _czechCulture);
        }

        public static string FormatPrice(decimal value)
        {
            return value.ToString("#,##0.00", _czechCulture);
        }

        public static DateTime? ParseDate(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (DateTime.TryParseExact(text.Trim(), _acceptedDateFormats, _czechCulture, DateTimeStyles.AllowWhiteSpaces, out var result))
            {
                return result.Date;
            }

            return null;
        }

        public static string FormatIsoDate(DateTime value)
        {
            return value.ToString(ISO_DATE_FORMAT, CultureInfo.InvariantCulture);
        }

        public static string FormatDisplayDate(DateTime value)
        {
            return value.ToString("d.M.yyyy", _czechCulture);
        }

        public static string FormatDisplayDateTime(DateTime value)
        {
            return value.ToString("d.M.yyyy HH:mm", _czechCulture);
        }

        public static string NormalizeText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return text.Trim();
        }

        public static bool TextEquals(string a, string b)
        {
            return string.Equals(NormalizeText(a), NormalizeText(b), StringComparison.InvariantCultureIgnoreCase);
        }
    }
}
