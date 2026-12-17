using Elsa.Apps.Invoices.PurchaseInvoices;
using Elsa.Apps.Invoices.PurchaseInvoices.Reading;
using Elsa.Apps.Invoices.PurchaseInvoices.Validation;
using Robowire;

namespace Elsa.Apps.Invoices
{
    public class Registry : IRobowireRegistry
    {
        public void Setup(IContainerSetup setup)
        {
            setup.For<InvoiceModelFactory>().Use<InvoiceModelFactory>();
            setup.For<IInvoiceFileProcessor>().Use<InvoiceModelProcessor>();

            setup.For<IPurchaseInvoiceRepository>().Use<PurchaseInvoiceRepository>();
            setup.For<PurchaseInvoicePriceCalculator>().Use<PurchaseInvoicePriceCalculator>();
            setup.For<PurchaseInvoiceValidationRunner>().Use<PurchaseInvoiceValidationRunner>();
            setup.For<PurchaseInvoiceFacade>().Use<PurchaseInvoiceFacade>();
            setup.For<PurchaseInvoiceBatchDeletionHandler>().Use<PurchaseInvoiceBatchDeletionHandler>();
            setup.For<AiInvoiceDocumentReader>().Use<AiInvoiceDocumentReader>();

            setup.Collect<IPurchaseInvoiceValidator>();
            setup.For<InvoiceHeadValidator>().Use<InvoiceHeadValidator>();
            setup.For<InvoiceRowsValidator>().Use<InvoiceRowsValidator>();
            setup.For<InvoicePeriodValidator>().Use<InvoicePeriodValidator>();
            setup.For<PriceDeviationValidator>().Use<PriceDeviationValidator>();
            setup.For<SupplierHistoryValidator>().Use<SupplierHistoryValidator>();
            setup.For<MaterialMappingHistoryValidator>().Use<MaterialMappingHistoryValidator>();
        }
    }
}
