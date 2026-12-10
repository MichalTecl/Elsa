using System.Diagnostics;

using Elsa.App.Commerce.Payments;
using Elsa.App.Commerce.Preview;
using Elsa.App.CommonReports;
using Elsa.App.Crm;
using Elsa.App.Emailing;
using Elsa.App.EshopExtensions;
using Elsa.App.ImportExport;
using Elsa.App.Inspector;
using Elsa.App.MaterialLevels;
using Elsa.App.OrdersInfo;
using Elsa.App.OrdersPacking;
using Elsa.App.Profile;
using Elsa.App.PublicFiles;
using Elsa.App.SaleEvents;
using Elsa.App.Shipment;
using Elsa.Apps.CommonData;
using Elsa.Apps.EshopMapping;
using Elsa.Apps.Inventory;
using Elsa.Apps.InvoiceForms;
using Elsa.Apps.Invoices;
using Elsa.Apps.ProductionPlanner;
using Elsa.Apps.ProductionService;
using Elsa.Apps.Reporting;
using Elsa.Apps.ScheduledJobs;
using Elsa.Commerce.Core;
using Elsa.Commerce.Invoicing.ReceivingInvoicesGeneration;
using Elsa.Common;
using Elsa.Common.DbUtils;
using Elsa.Common.EntityComments;
using Elsa.Common.Interfaces;
using Elsa.Common.Logging;
using Elsa.Common.Utils;
using Elsa.Common.XTable;
using Elsa.Core.Entities.Commerce;
using Elsa.Integration.ChatGpt;
using Elsa.Integration.Erp.Flox;
using Elsa.Integration.PaymentSystems.Common;
using Elsa.Integration.PaymentSystems.Fio;
using Elsa.Integration.ShipmentProviders.Dpd;
using Elsa.Integration.ShipmentProviders.Zasilkovna;
using Elsa.Invoicing.Core.Contract;
using Elsa.Jobs.AutomaticQueries;
using Elsa.Jobs.BuildStoresMap;
using Elsa.Jobs.BulletinGeneration;
using Elsa.Jobs.Common;
using Elsa.Jobs.Common.EntityChangeProcessing;
using Elsa.Jobs.CrmMailPull;
using Elsa.Jobs.NightlyShells;
using Elsa.Jobs.CrmRobots;
using Elsa.Jobs.DbBackup;
using Elsa.Jobs.FinancialReportsGeneration;
using Elsa.Jobs.GeocodeAddresses;
using Elsa.Jobs.ImportOrders;
using Elsa.Jobs.LoadCurrencyRates;
using Elsa.Jobs.OrderDataValidation;
using Elsa.Jobs.OrdersPostprocessing;
using Elsa.Jobs.PaymentPairing;
using Elsa.Jobs.PrefillCalender;
using Elsa.Jobs.SetPaidStatus;
using Elsa.Jobs.SyncErpCustomers;
using Elsa.Smtp.Core;
using Elsa.Users;
using Robowire;
using Robowire.Diagnostics;

namespace Elsa.Assembly
{
    public static class DiSetup
    {
        public static IContainer GetContainer(ILogWriter logWriter)
        {
            var container = new Container();
            SetupContainer(container, logWriter);
            return container;
        }

        public static void SetupContainer(IContainer container, ILogWriter logWriter)
        {
            Debug.WriteLine("Setting up the container");
            StartupLog.Write("DiSetup: container setup started");

            container.Setup(s => s.For<IWebSession>().Use<UserWebSession>());
            container.Setup(s => s.For<ISession>().Import.FromFactory(l => l.Get<IWebSession>()));
            container.Setup(s => s.Collect<IStartupJob>());
            
            container.Setup(
                s =>
                {
                    s.ScanAssembly(typeof(ImportExportRegistry).Assembly);
                    s.ScanAssembly(typeof(IInvoiceFormGeneratorFactory).Assembly);
                    s.ScanAssembly(typeof(FloxClient).Assembly);
                    s.ScanAssembly(typeof(FioClient).Assembly);
                    s.ScanAssembly(typeof(ScheduledJobsController).Assembly);
                    s.ScanAssembly(typeof(IScheduledJobsRepository).Assembly);
                    s.ScanAssembly(typeof(ImportOrdersJob).Assembly);
                    s.ScanAssembly(typeof(PairPaymentsJob).Assembly);
                    s.ScanAssembly(typeof(PrefillCalendarJob).Assembly);
                    s.ScanAssembly(typeof(SetOrdersPaid).Assembly);
                    s.ScanAssembly(typeof(IPaymentSystemClientFactory).Assembly);
                    s.ScanAssembly(typeof(InventoryAppRegistry).Assembly);
                    s.ScanAssembly(typeof(PreviewController).Assembly);
                    s.ScanAssembly(typeof(IPurchaseOrderRepository).Assembly);
                    s.ScanAssembly(typeof(PaymentsPairingController).Assembly);
                    s.ScanAssembly(typeof(ZasilkovnaClient).Assembly);
                    s.ScanAssembly(typeof(DpdShipmentProvider).Assembly);
                    s.ScanAssembly(typeof(ShipmentController).Assembly);
                    s.ScanAssembly(typeof(OrdersInfoRegistry).Assembly);
                    s.ScanAssembly(typeof(OrdersPackingRegistry).Assembly);
                    s.ScanAssembly(typeof(CustomersSyncJob).Assembly);
                    s.ScanAssembly(typeof(CustomersController).Assembly);
                    s.ScanAssembly(typeof(ImportRatesJob).Assembly);
                    s.ScanAssembly(typeof(CommonRegistry).Assembly);
                    s.ScanAssembly(typeof(SuppliersAutoController).Assembly);
                    s.ScanAssembly(typeof(InvoiceFormsController).Assembly);
                    s.ScanAssembly(typeof(XTableController).Assembly);
                    s.ScanAssembly(typeof(InvoiceFormsGenerationRunner).Assembly);
                    s.ScanAssembly(typeof(InvoiceFilesController).Assembly);
                    s.ScanAssembly(typeof(SaleEventsController).Assembly);
                    s.ScanAssembly(typeof(ProductionServiceController).Assembly);
                    s.ScanAssembly(typeof(CommonReportsController).Assembly);
                    s.ScanAssembly(typeof(DbBackupJob).Assembly);
                    s.ScanAssembly(typeof(InspectorRegistry).Assembly);
                    s.ScanAssembly(typeof(UserRightsRegistry).Assembly);
                    s.ScanAssembly(typeof(SmtpRegistry).Assembly);
                    s.ScanAssembly(typeof(MaterialLevelsRegistry).Assembly);
                    s.ScanAssembly(typeof(FinDataGenerationRegistry).Assembly);
                    s.ScanAssembly(typeof(AutoQueriesRegistry).Assembly);
                    s.ScanAssembly(typeof(ProfileController).Assembly);
                    s.ScanAssembly(typeof(ReportingRegistry).Assembly);
                    s.ScanAssembly(typeof(EntityChangeProcessingRegistry).Assembly);
                    s.ScanAssembly(typeof(ProductionPlannerRegistry).Assembly);
                    s.ScanAssembly(typeof(StoreMapRegistry).Assembly);
                    s.ScanAssembly(typeof(BulletinGenerationRegistry).Assembly);
                    s.ScanAssembly(typeof(NightlyShellsRegistry).Assembly);
                    s.ScanAssembly(typeof(PublicFilesRegistry).Assembly);
                    s.ScanAssembly(typeof(OrderDataValidationJobRegistry).Assembly);
                    s.ScanAssembly(typeof(OrdersPostprocessingRegistry).Assembly);
                    s.ScanAssembly(typeof(ChatGptRegistry).Assembly);
                    s.ScanAssembly(typeof(EntityCommentsRegistry).Assembly);
                    s.ScanAssembly(typeof(EshopMappingRegistry).Assembly);
                    s.ScanAssembly(typeof(DbUtilsRegistry).Assembly);
                    s.ScanAssembly(typeof(CrmRobotsRegistry).Assembly);
                    s.ScanAssembly(typeof(CrmMailPullRegistry).Assembly);
                    s.ScanAssembly(typeof(EmailingRegistry).Assembly);
                    s.ScanAssembly(typeof(EshopExtensionsRegistry).Assembly);

                    s.For<ILogWriter>().ImportObject.Existing(logWriter);

                    s.Collect<IStartupJob>();
                });

            Debug.WriteLine("Container set up");
            StartupLog.Write("DiSetup: container registrations done");

            Debug.WriteLine("Initializing ElsaDb");
            ElsaDbInstaller.Initialize(container, ElsaEntityAssemblies.Find());
            Debug.WriteLine("ElsaDb initialized");
            StartupLog.Write("DiSetup: ElsaDb initialized");

            TlsSetter.Setup();
            StartupLog.Write("DiSetup: done");
        }
    }    
}
