using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Elsa.Common.Logging;
using Elsa.Integration.ChatGpt;
using Elsa.Integration.ChatGpt.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Reading
{
    /// <summary>
    /// Precte dodavatelskou fakturu v libovolnem formatu (PDF, sken / foto, obecny Excel) pomoci OpenAI a vrati ji jako InvoiceDocumentData.
    /// AI fakturu JEN parsuje - dodavatele, materialy, jednotky ani meny z Elsy nepriraduje. Rozpoznani probiha stejne jako u XLS.
    /// </summary>
    public class AiInvoiceDocumentReader
    {
        private const int MAX_TOKENS = 8000;

        private readonly IChatGptClient _ai;
        private readonly PurchaseInvoiceAiConfig _config;
        private readonly ILog _log;

        public AiInvoiceDocumentReader(IChatGptClient ai, PurchaseInvoiceAiConfig config, ILog log)
        {
            _ai = ai;
            _config = config;
            _log = log;
        }

        public InvoiceDocumentData Read(string fileName, byte[] content)
        {
            var kind = InvoiceFileType.Detect(fileName, content, out var mimeType);

            var userMessage = new OpenAiMultimodalRequestBody.Message { Role = "user" };
            userMessage.Content.Add(OpenAiMultimodalRequestBody.ContentPart.ForText("Extract the attached supplier invoice."));

            switch (kind)
            {
                case InvoiceFileKind.Pdf:
                    userMessage.Content.Add(OpenAiMultimodalRequestBody.ContentPart.ForFile(string.IsNullOrWhiteSpace(fileName) ? "faktura.pdf" : fileName, mimeType, content));
                    break;
                case InvoiceFileKind.Image:
                    userMessage.Content.Add(OpenAiMultimodalRequestBody.ContentPart.ForImage(mimeType, content));
                    break;
                case InvoiceFileKind.Spreadsheet:
                    userMessage.Content.Add(OpenAiMultimodalRequestBody.ContentPart.ForText("Faktura (obsah tabulky, bunky oddelene tabulatorem):\n" + InvoiceFileType.SpreadsheetToText(content)));
                    break;
                default:
                    throw new InvalidOperationException("Nepodporovaný formát souboru. Nahrajte XLSX podle šablony, PDF nebo obrázek (JPG, PNG).");
            }

            var request = new OpenAiMultimodalRequestBody
            {
                Model = string.IsNullOrWhiteSpace(_config?.AiModel) ? "gpt-4o" : _config.AiModel.Trim(),
                Temperature = 0f,
                MaxTokens = MAX_TOKENS,
                ResponseFormat = BuildResponseFormat(),
                Messages = new List<OpenAiMultimodalRequestBody.Message>
                {
                    new OpenAiMultimodalRequestBody.Message
                    {
                        Role = "system",
                        Content = new List<OpenAiMultimodalRequestBody.ContentPart> { OpenAiMultimodalRequestBody.ContentPart.ForText(SYSTEM_PROMPT) }
                    },
                    userMessage
                }
            };

            _log.Info($"Reading purchase invoice '{fileName}' ({kind}, {content.Length} B) by AI model {request.Model}");

            var response = _ai.Request(request);
            var choice = response?.Choices?.FirstOrDefault();
            var json = choice?.Message?.Content;

            if (!string.IsNullOrWhiteSpace(choice?.Message?.Refusal))
            {
                throw new InvalidOperationException($"AI odmítla fakturu zpracovat: {choice.Message.Refusal}");
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidOperationException("Nepodařilo se rozpoznat fakturu (AI nevrátila žádná data).");
            }

            AiInvoice parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject<AiInvoice>(json);
            }
            catch (Exception ex)
            {
                _log.Error($"Cannot parse AI invoice result: {json}", ex);
                throw new InvalidOperationException("Nepodařilo se rozpoznat fakturu (neplatná odpověď AI).");
            }

            if (parsed == null)
            {
                throw new InvalidOperationException("Nepodařilo se rozpoznat fakturu.");
            }

            if (!parsed.IsInvoice)
            {
                throw new InvalidOperationException("Soubor nevypadá jako dodavatelská faktura.");
            }

            return Map(parsed);
        }

        private InvoiceDocumentData Map(AiInvoice parsed)
        {
            var data = new InvoiceDocumentData
            {
                InvoiceNumber = parsed.InvoiceNumber,
                VarSymbol = parsed.VariableSymbol,
                IssueDt = ParseIsoDate(parsed.IssueDate),
                SupplierName = parsed.SupplierName,
                CurrencySymbol = parsed.Currency,
                ShippingCost = parsed.ShippingCostWithoutVat,
                TotalPrice = parsed.TotalPriceWithoutVat
            };

            foreach (var item in parsed.Items ?? new List<AiInvoiceItem>())
            {
                if (string.IsNullOrWhiteSpace(item.Description))
                {
                    continue;
                }

                data.Items.Add(new InvoiceDocumentItem
                {
                    MaterialIdentifier = item.Description,
                    BatchIdentifier = item.BatchNumber,
                    Amount = item.Quantity,
                    UnitSymbol = item.Unit,
                    UntaxedPrice = item.PriceWithoutVat
                });
            }

            if (!data.Items.Any())
            {
                throw new InvalidOperationException("Na faktuře se nepodařilo rozpoznat žádné položky.");
            }

            return data;
        }

        private static DateTime? ParseIsoDate(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt.Date
                : InvoiceValueParser.ParseDate(text);
        }

        private const string SYSTEM_PROMPT =
            "You read supplier (purchase) invoices for a small Czech cosmetics manufacturer and extract them into structured data. " +
            "The invoice can be a PDF, a scan or photo, or spreadsheet text. It can be in any language (often Czech, Slovak, English or German).\n" +
            "Rules:\n" +
            "- isInvoice: false only if the document clearly is not an invoice. Otherwise true.\n" +
            "- invoiceNumber: the supplier's invoice number exactly as printed.\n" +
            "- variableSymbol: payment variable symbol (variabilní symbol) if printed, otherwise null.\n" +
            "- issueDate: invoice issue date (datum vystavení) as YYYY-MM-DD; if missing, taxable supply date (DUZP).\n" +
            "- supplierName: the issuer (supplier / dodavatel) name exactly as printed - never the customer (odběratel).\n" +
            "- currency: ISO 4217 code of the invoice currency (e.g. CZK, EUR, USD).\n" +
            "- All prices are WITHOUT VAT (bez DPH). Never include VAT.\n" +
            "- items: one entry per invoice line with goods. priceWithoutVat is the TOTAL line price without VAT after discounts (not the unit price). " +
            "quantity is the line quantity and unit is its unit, both exactly as printed (e.g. kg, g, l, ml, ks, pcs).\n" +
            "- description: item name exactly as printed on the invoice.\n" +
            "- batchNumber: lot / batch / šarže number of the item if printed, otherwise null.\n" +
            "- Shipping, freight, transport, postage, packaging or delivery charges are NOT items: put their sum without VAT into shippingCostWithoutVat (0 if none).\n" +
            "- Other non-goods lines (fees, rounding) keep as items.\n" +
            "- totalPriceWithoutVat: invoice total without VAT (should equal sum of items + shipping). Use the value printed on the invoice.\n" +
            "- Use null for anything that is not on the document. Do not invent values.";

        private static JObject BuildResponseFormat()
        {
            const string schema = @"{
  ""type"": ""object"",
  ""additionalProperties"": false,
  ""required"": [""isInvoice"", ""invoiceNumber"", ""variableSymbol"", ""issueDate"", ""supplierName"", ""currency"", ""shippingCostWithoutVat"", ""totalPriceWithoutVat"", ""items""],
  ""properties"": {
    ""isInvoice"": { ""type"": ""boolean"" },
    ""invoiceNumber"": { ""type"": [""string"", ""null""] },
    ""variableSymbol"": { ""type"": [""string"", ""null""] },
    ""issueDate"": { ""type"": [""string"", ""null""], ""description"": ""YYYY-MM-DD"" },
    ""supplierName"": { ""type"": [""string"", ""null""] },
    ""currency"": { ""type"": [""string"", ""null""] },
    ""shippingCostWithoutVat"": { ""type"": [""number"", ""null""] },
    ""totalPriceWithoutVat"": { ""type"": [""number"", ""null""] },
    ""items"": {
      ""type"": ""array"",
      ""items"": {
        ""type"": ""object"",
        ""additionalProperties"": false,
        ""required"": [""description"", ""batchNumber"", ""quantity"", ""unit"", ""priceWithoutVat""],
        ""properties"": {
          ""description"": { ""type"": [""string"", ""null""] },
          ""batchNumber"": { ""type"": [""string"", ""null""] },
          ""quantity"": { ""type"": [""number"", ""null""] },
          ""unit"": { ""type"": [""string"", ""null""] },
          ""priceWithoutVat"": { ""type"": [""number"", ""null""] }
        }
      }
    }
  }
}";

            return new JObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JObject
                {
                    ["name"] = "purchase_invoice",
                    ["strict"] = true,
                    ["schema"] = JObject.Parse(schema)
                }
            };
        }

        private class AiInvoice
        {
            [JsonProperty("isInvoice")]
            public bool IsInvoice { get; set; }

            [JsonProperty("invoiceNumber")]
            public string InvoiceNumber { get; set; }

            [JsonProperty("variableSymbol")]
            public string VariableSymbol { get; set; }

            [JsonProperty("issueDate")]
            public string IssueDate { get; set; }

            [JsonProperty("supplierName")]
            public string SupplierName { get; set; }

            [JsonProperty("currency")]
            public string Currency { get; set; }

            [JsonProperty("shippingCostWithoutVat")]
            public decimal? ShippingCostWithoutVat { get; set; }

            [JsonProperty("totalPriceWithoutVat")]
            public decimal? TotalPriceWithoutVat { get; set; }

            [JsonProperty("items")]
            public List<AiInvoiceItem> Items { get; set; }
        }

        private class AiInvoiceItem
        {
            [JsonProperty("description")]
            public string Description { get; set; }

            [JsonProperty("batchNumber")]
            public string BatchNumber { get; set; }

            [JsonProperty("quantity")]
            public decimal? Quantity { get; set; }

            [JsonProperty("unit")]
            public string Unit { get; set; }

            [JsonProperty("priceWithoutVat")]
            public decimal? PriceWithoutVat { get; set; }
        }
    }
}
