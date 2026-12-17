using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Elsa.Apps.Invoices.Model;
using Elsa.Apps.Invoices.PurchaseInvoices;
using Elsa.Apps.Invoices.PurchaseInvoices.Reading;
using XlsSerializer.Core;

namespace Elsa.Apps.Invoices
{
    /// <summary>
    /// Prevede nahrany soubor na dodavatelskou fakturu (PurchaseInvoice). Sarze se tady nezakladaji - to az po potvrzeni faktury.
    ///  - XLSX podle nasi sablony => deserializace sablony (jako dosud)
    ///  - cokoli jineho (PDF, sken / foto, obecny Excel) => cteni pomoci AI
    /// </summary>
    public class InvoiceModelProcessor : IInvoiceFileProcessor
    {
        private static readonly TimeSpan AI_RESULT_CACHE_TIME = TimeSpan.FromMinutes(15);

        // vysledek AI si pamatujeme kratce podle obsahu souboru - pri potvrzeni aktualizace rozpracovane faktury se soubor nahrava znovu a AI by se volala zbytecne podruhe
        private static readonly ConcurrentDictionary<string, Tuple<DateTime, InvoiceDocumentData>> _aiResultCache = new ConcurrentDictionary<string, Tuple<DateTime, InvoiceDocumentData>>();

        private readonly PurchaseInvoiceFacade _purchaseInvoiceFacade;
        private readonly AiInvoiceDocumentReader _aiReader;

        public InvoiceModelProcessor(PurchaseInvoiceFacade purchaseInvoiceFacade, AiInvoiceDocumentReader aiReader)
        {
            _purchaseInvoiceFacade = purchaseInvoiceFacade;
            _aiReader = aiReader;
        }

        public InvoiceUploadResult ProcessFile(string fileName, byte[] fileContent, bool allowUpdateOfUnprocessed)
        {
            if ((fileContent == null) || (fileContent.Length == 0))
            {
                throw new InvalidOperationException("Soubor je prázdný");
            }

            var data = InvoiceFileType.IsXlsTemplate(fileContent)
                ? ReadXlsTemplate(fileContent)
                : ReadByAi(fileName, fileContent);

            return _purchaseInvoiceFacade.ImportDocument(data, fileName, fileContent, allowUpdateOfUnprocessed);
        }

        private static InvoiceDocumentData ReadXlsTemplate(byte[] fileContent)
        {
            InvoiceModel model;
            using (var stream = new MemoryStream(fileContent))
            {
                model = XlsxSerializer.Instance.Deserialize<InvoiceModel>(stream);
            }

            if (model == null)
            {
                throw new InvalidOperationException("Invalid model");
            }

            var data = new InvoiceDocumentData
            {
                InvoiceNumber = model.InvoiceNumber,
                VarSymbol = model.VarSymbol,
                IssueDt = model.Date == default(DateTime) ? (DateTime?)null : model.Date.Date,
                SupplierName = model.SupplierName,
                CurrencySymbol = model.Currency,
                ShippingCost = model.ShipmentPrice,
                TotalPrice = model.TotalPrice
            };

            data.Items.AddRange((model.Items ?? Enumerable.Empty<InvoiceItem>())
                .Where(i => !string.IsNullOrWhiteSpace(i.MaterialName))
                .Select(i => new InvoiceDocumentItem
                {
                    BatchIdentifier = i.BatchNumber,
                    MaterialIdentifier = i.MaterialName,
                    Amount = i.Quantity,
                    UnitSymbol = i.Unit,
                    UntaxedPrice = i.Price
                }));

            if (!data.Items.Any())
            {
                throw new InvalidOperationException("Soubor neobsahuje žádné položky");
            }

            return data;
        }

        private InvoiceDocumentData ReadByAi(string fileName, byte[] fileContent)
        {
            var now = DateTime.Now;

            foreach (var expired in _aiResultCache.Where(c => now - c.Value.Item1 > AI_RESULT_CACHE_TIME).Select(c => c.Key).ToList())
            {
                _aiResultCache.TryRemove(expired, out _);
            }

            var key = ComputeHash(fileContent);
            if (_aiResultCache.TryGetValue(key, out var cached))
            {
                return cached.Item2;
            }

            var data = _aiReader.Read(fileName, fileContent);
            _aiResultCache[key] = new Tuple<DateTime, InvoiceDocumentData>(now, data);

            return data;
        }

        private static string ComputeHash(byte[] content)
        {
            using (var sha = SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(content));
            }
        }
    }
}
