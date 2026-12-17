using System;
using System.IO;
using System.Text;
using OfficeOpenXml;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Reading
{
    public enum InvoiceFileKind
    {
        Unknown,
        XlsTemplate,
        Spreadsheet,
        Pdf,
        Image
    }

    /// <summary>
    /// Rozpoznani typu nahraneho souboru faktury (podle obsahu, ne jen podle pripony)
    /// </summary>
    public static class InvoiceFileType
    {
        private const string TEMPLATE_SHEET_NAME = "Faktura";

        public static InvoiceFileKind Detect(string fileName, byte[] content, out string mimeType)
        {
            mimeType = null;

            if ((content == null) || (content.Length < 8))
            {
                return InvoiceFileKind.Unknown;
            }

            if (StartsWith(content, "%PDF"))
            {
                mimeType = "application/pdf";
                return InvoiceFileKind.Pdf;
            }

            if ((content[0] == 0x89) && StartsWith(content, 1, "PNG"))
            {
                mimeType = "image/png";
                return InvoiceFileKind.Image;
            }

            if ((content[0] == 0xFF) && (content[1] == 0xD8))
            {
                mimeType = "image/jpeg";
                return InvoiceFileKind.Image;
            }

            if (StartsWith(content, "GIF8"))
            {
                mimeType = "image/gif";
                return InvoiceFileKind.Image;
            }

            if (StartsWith(content, "RIFF") && (content.Length > 12) && StartsWith(content, 8, "WEBP"))
            {
                mimeType = "image/webp";
                return InvoiceFileKind.Image;
            }

            if (StartsWith(content, "PK"))
            {
                // xlsx = zip
                return IsXlsTemplate(content) ? InvoiceFileKind.XlsTemplate : InvoiceFileKind.Spreadsheet;
            }

            return InvoiceFileKind.Unknown;
        }

        /// <summary>
        /// Je to XLS podle nasi sablony? List "Faktura" a hlavicka polozek na radku 7 (Šarže / Materiál / Množství / Jednotka).
        /// </summary>
        public static bool IsXlsTemplate(byte[] content)
        {
            try
            {
                using (var stream = new MemoryStream(content))
                using (var package = new ExcelPackage(stream))
                {
                    var sheet = package.Workbook.Worksheets[TEMPLATE_SHEET_NAME];
                    if (sheet == null)
                    {
                        return false;
                    }

                    return HeaderIs(sheet, "B7", "Šarže")
                           && HeaderIs(sheet, "C7", "Materiál")
                           && HeaderIs(sheet, "D7", "Množství")
                           && HeaderIs(sheet, "E7", "Jednotka");
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Textova podoba libovolneho xlsx (vsechny listy, bunky oddelene tabulatorem) - pro AI, pokud nejde o nasi sablonu
        /// </summary>
        public static string SpreadsheetToText(byte[] content, int maxRows = 2000)
        {
            var sb = new StringBuilder();

            using (var stream = new MemoryStream(content))
            using (var package = new ExcelPackage(stream))
            {
                foreach (var sheet in package.Workbook.Worksheets)
                {
                    if (sheet.Dimension == null)
                    {
                        continue;
                    }

                    sb.AppendLine($"=== List: {sheet.Name} ===");

                    var lastRow = Math.Min(sheet.Dimension.End.Row, sheet.Dimension.Start.Row + maxRows);
                    for (var row = sheet.Dimension.Start.Row; row <= lastRow; row++)
                    {
                        var cells = new string[sheet.Dimension.End.Column - sheet.Dimension.Start.Column + 1];
                        var any = false;

                        for (var col = sheet.Dimension.Start.Column; col <= sheet.Dimension.End.Column; col++)
                        {
                            var text = sheet.Cells[row, col].Text ?? string.Empty;
                            cells[col - sheet.Dimension.Start.Column] = text.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                            any = any || text.Length > 0;
                        }

                        if (any)
                        {
                            sb.AppendLine(string.Join("\t", cells).TrimEnd('\t'));
                        }
                    }
                }
            }

            return sb.ToString();
        }

        private static bool HeaderIs(ExcelWorksheet sheet, string address, string expected)
        {
            return string.Equals((sheet.Cells[address].Text ?? string.Empty).Trim(), expected, StringComparison.InvariantCultureIgnoreCase);
        }

        private static bool StartsWith(byte[] content, string ascii)
        {
            return StartsWith(content, 0, ascii);
        }

        private static bool StartsWith(byte[] content, int offset, string ascii)
        {
            if (content.Length < offset + ascii.Length)
            {
                return false;
            }

            for (var i = 0; i < ascii.Length; i++)
            {
                if (content[offset + i] != (byte)ascii[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
