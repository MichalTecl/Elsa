using System;
using System.Linq;
using Elsa.Apps.Invoices.Model;
using Elsa.Apps.Invoices.PurchaseInvoices;

namespace Elsa.Apps.Invoices
{
    /// <summary>
    /// Prevede nahrany XLS (sablona faktury) na dodavatelskou fakturu (PurchaseInvoice). Sarze se tady nezakladaji - to az po potvrzeni faktury.
    /// </summary>
    public class InvoiceModelProcessor : IInvoiceFileProcessor
    {
        private readonly PurchaseInvoiceFacade _purchaseInvoiceFacade;

        public InvoiceModelProcessor(PurchaseInvoiceFacade purchaseInvoiceFacade)
        {
            _purchaseInvoiceFacade = purchaseInvoiceFacade;
        }

        public InvoiceUploadResult ProcessFile(InvoiceModel model, string fileName, byte[] fileContent, bool allowUpdateOfUnprocessed)
        {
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

            return _purchaseInvoiceFacade.ImportDocument(data, fileName, fileContent, allowUpdateOfUnprocessed);
        }
    }
}
