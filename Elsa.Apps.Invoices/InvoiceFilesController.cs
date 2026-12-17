using System.IO;
using System.Web.Routing;
using Elsa.Apps.Inventory;
using Elsa.Apps.Invoices.Model;
using Elsa.Common;
using Elsa.Common.Interfaces;
using Elsa.Common.Logging;
using Robowire.RoboApi;
using XlsSerializer.Core;

namespace Elsa.Apps.Invoices
{
    [Controller("InvoiceFiles")]
    public class InvoiceFilesController : ElsaControllerBase
    {
        private readonly InvoiceModelFactory _invoiceModelFactory;
        private readonly IInvoiceFileProcessor _invoiceFileProcessor;

        public InvoiceFilesController(IWebSession webSession, ILog log, InvoiceModelFactory invoiceModelFactory, IInvoiceFileProcessor invoiceFileProcessor) : base(webSession, log)
        {
            _invoiceModelFactory = invoiceModelFactory;
            _invoiceFileProcessor = invoiceFileProcessor;
        }

        public FileResult GetTemplate()
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            return new FileResult("sablona_faktura.xlsx", XlsxSerializer.Instance.Serialize(_invoiceModelFactory.Create()));
        }

        /// <summary>
        /// Nahraje XLS faktury a zalozi / aktualizuje rozpracovanou dodavatelskou fakturu.
        /// Aktualizace existujici rozpracovane faktury jen s query parametrem allowUpdate=true, jinak vrati zadost o potvrzeni.
        /// </summary>
        public InvoiceUploadResult UploadInvoiceFile(RequestContext context)
        {
            EnsureUserRight(InventoryUserRights.MaterialStockInApp);

            var file = context.HttpContext.Request.Files[0];

            byte[] content;
            using (var buffer = new MemoryStream())
            {
                file.InputStream.CopyTo(buffer);
                content = buffer.ToArray();
            }

            InvoiceModel deserializedModel;
            using (var stream = new MemoryStream(content))
            {
                deserializedModel = XlsxSerializer.Instance.Deserialize<InvoiceModel>(stream);
            }

            var allowUpdate = "true".Equals(context.HttpContext.Request.QueryString["allowUpdate"], System.StringComparison.InvariantCultureIgnoreCase);

            return _invoiceFileProcessor.ProcessFile(deserializedModel, Path.GetFileName(file.FileName), content, allowUpdate);
        }
    }
}
