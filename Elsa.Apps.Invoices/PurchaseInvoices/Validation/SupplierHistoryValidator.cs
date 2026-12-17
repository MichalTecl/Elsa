using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.Warehouse;
using Elsa.Common.Interfaces;
using Elsa.Core.Entities.Commerce.Inventory.Batches;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// WARNING: stejny dodavatel v minulosti pouzival jinou menu (podle posledni sarze dodavatele - funguje i pro sarze naskladnene pred zavedenim faktur)
    /// WARNING: stejny dodavatel v minulosti pouzival cenu dopravy, ale ted je nula (jen z historie PurchaseInvoice)
    /// WARNING: sarze se stejnym cislem FA pro stejneho dodavatele uz existuji (vic MaterialBatch se stejnou FA muze byt validne vic segmentu jedne sarze, proto jen warning)
    /// </summary>
    public class SupplierHistoryValidator : IPurchaseInvoiceValidator
    {
        private readonly IPurchaseInvoiceRepository _repository;
        private readonly ICurrencyRepository _currencyRepository;
        private readonly IMaterialBatchRepository _batchRepository;
        private readonly IDatabase _database;
        private readonly ISession _session;

        public SupplierHistoryValidator(IPurchaseInvoiceRepository repository, ICurrencyRepository currencyRepository, IMaterialBatchRepository batchRepository, IDatabase database, ISession session)
        {
            _repository = repository;
            _currencyRepository = currencyRepository;
            _batchRepository = batchRepository;
            _database = database;
            _session = session;
        }

        public IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice)
        {
            if (invoice.SupplierId == null)
            {
                yield break;
            }

            var supplierId = invoice.SupplierId.Value;

            var currencyWarning = CheckCurrency(invoice, supplierId);
            if (currencyWarning != null)
            {
                yield return currencyWarning;
            }

            var shipping = InvoiceValueParser.ParseDecimal(invoice.ShippingCostText) ?? 0m;
            if (shipping == 0m)
            {
                var previousWithShipping = _repository.GetProcessedInvoicesOfSupplier(supplierId, invoice.Id)
                    .Any(i => (InvoiceValueParser.ParseDecimal(i.ShippingCostText) ?? 0m) != 0m);

                if (previousWithShipping)
                {
                    yield return InvoiceValidationResult.Warning("Dodavatel v minulosti účtoval cenu dopravy, ale na této faktuře je nulová");
                }
            }

            var invoiceNumber = InvoiceValueParser.NormalizeText(invoice.InvoiceNumber);
            if ((invoiceNumber != null) && _batchRepository.GetBatchesByInvoiceNumber(invoiceNumber, supplierId).Any())
            {
                yield return InvoiceValidationResult.Warning($"Šarže s číslem faktury {invoiceNumber} od tohoto dodavatele již existují");
            }
        }

        private InvoiceValidationResult CheckCurrency(IPurchaseInvoice invoice, int supplierId)
        {
            var currency = string.IsNullOrWhiteSpace(invoice.CurrencySymbol) ? null : _currencyRepository.GetCurrency(invoice.CurrencySymbol.Trim());
            if (currency == null)
            {
                return null;
            }

            var projectId = _session.Project.Id;

            var lastBatch = _database.SelectFrom<IMaterialBatch>()
                .Join(b => b.PriceConversion)
                .Where(b => (b.ProjectId == projectId) && (b.SupplierId == supplierId))
                .OrderByDesc(b => b.Created)
                .Take(1)
                .Execute()
                .FirstOrDefault();

            if (lastBatch == null)
            {
                return null;
            }

            var previousCurrency = lastBatch.PriceConversion == null
                ? _currencyRepository.GetAllCurrencies().FirstOrDefault(c => c.IsProjectMainCurrency)
                : _currencyRepository.GetCurrency(lastBatch.PriceConversion.SourceCurrencyId);

            if ((previousCurrency == null) || (previousCurrency.Id == currency.Id))
            {
                return null;
            }

            return InvoiceValidationResult.Warning($"Dodavatel v minulosti fakturoval v jiné měně ({previousCurrency.Symbol})");
        }
    }
}
