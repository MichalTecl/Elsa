using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Apps.Invoices.Model;
using Elsa.Apps.Invoices.PurchaseInvoices.Validation;
using Elsa.Commerce.Core;
using Elsa.Commerce.Core.Units;
using Elsa.Commerce.Core.VirtualProducts;
using Elsa.Commerce.Core.VirtualProducts.Model;
using Elsa.Commerce.Core.Warehouse;
using Elsa.Common.Interfaces;
using Elsa.Common.Logging;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices
{
    public class PurchaseInvoiceFacade
    {
        private readonly IDatabase _database;
        private readonly ISession _session;
        private readonly ILog _log;
        private readonly IPurchaseInvoiceRepository _repository;
        private readonly PurchaseInvoiceValidationRunner _validationRunner;
        private readonly PurchaseInvoicePriceCalculator _priceCalculator;
        private readonly ISupplierRepository _supplierRepository;
        private readonly ICurrencyRepository _currencyRepository;
        private readonly IMaterialRepository _materialRepository;
        private readonly IMaterialFacade _materialFacade;
        private readonly IUnitRepository _unitRepository;
        private readonly IUnitConversionHelper _conversionHelper;
        private readonly IMaterialBatchRepository _batchRepository;

        public PurchaseInvoiceFacade(
            IDatabase database,
            ISession session,
            ILog log,
            IPurchaseInvoiceRepository repository,
            PurchaseInvoiceValidationRunner validationRunner,
            PurchaseInvoicePriceCalculator priceCalculator,
            ISupplierRepository supplierRepository,
            ICurrencyRepository currencyRepository,
            IMaterialRepository materialRepository,
            IMaterialFacade materialFacade,
            IUnitRepository unitRepository,
            IUnitConversionHelper conversionHelper,
            IMaterialBatchRepository batchRepository)
        {
            _database = database;
            _session = session;
            _log = log;
            _repository = repository;
            _validationRunner = validationRunner;
            _priceCalculator = priceCalculator;
            _supplierRepository = supplierRepository;
            _currencyRepository = currencyRepository;
            _materialRepository = materialRepository;
            _materialFacade = materialFacade;
            _unitRepository = unitRepository;
            _conversionHelper = conversionHelper;
            _batchRepository = batchRepository;
        }

        #region Import

        /// <summary>
        /// Zalozi fakturu ze vstupniho dokumentu, nebo aktualizuje rozpracovanou fakturu se stejnym cislem FA + dodavatelem.
        /// Aktualizace existujici rozpracovane faktury probehne jen s allowUpdateOfUnprocessed = true, jinak se nic neulozi a vrati se zadost o potvrzeni.
        /// </summary>
        public InvoiceUploadResult ImportDocument(InvoiceDocumentData data, string documentName, byte[] documentContent, bool allowUpdateOfUnprocessed)
        {
            if (data == null)
            {
                throw new InvalidOperationException("Neplatný dokument faktury");
            }

            var now = DateTime.Now;
            var userId = _session.User.Id;

            var supplierName = InvoiceValueParser.NormalizeText(data.SupplierName);
            var invoiceNumber = InvoiceValueParser.NormalizeText(data.InvoiceNumber);
            var resolvedSupplierId = ResolveSupplierId(supplierName, 0);

            int invoiceId;

            using (var tx = _database.OpenTransaction())
            {
                var invoice = _repository.FindUnprocessedInvoice(invoiceNumber, resolvedSupplierId, supplierName);
                var isNew = invoice == null;

                if (!isNew && !allowUpdateOfUnprocessed)
                {
                    var existing = _repository.GetInvoice(invoice.Id) ?? invoice;
                    var lastChangeUser = (existing.UpdateUserId != null ? existing.UpdateUser : existing.InsertUser)?.EMail;
                    var lastChangeDt = InvoiceValueParser.FormatDisplayDateTime(existing.UpdateDt ?? existing.InsertDt);

                    return new InvoiceUploadResult
                    {
                        RequiresUpdateConfirmation = true,
                        ConfirmationMessage = $"Faktura {existing.InvoiceNumber} od dodavatele {existing.Supplier?.Name ?? existing.SupplierName} už je rozpracovaná " +
                                              $"(naposledy změněna {lastChangeDt}, {lastChangeUser}).\n\n" +
                                              "Nahráním souboru se tato faktura aktualizuje. Hlavička se přepíše hodnotami ze souboru " +
                                              "a položky, které se v souboru změnily, budou nahrazeny (ruční úpravy u nich se ztratí).\n\n" +
                                              "Pokračovat?"
                    };
                }

                if (isNew)
                {
                    invoice = _database.New<IPurchaseInvoice>();
                    invoice.InsertDt = now;
                    invoice.InsertUserId = userId;
                }
                else
                {
                    invoice.UpdateDt = now;
                    invoice.UpdateUserId = userId;
                    _log.Info($"Purchase invoice upload updates existing unprocessed invoice Id={invoice.Id}");
                }

                invoice.InvoiceNumber = invoiceNumber;
                invoice.VarSymbol = InvoiceValueParser.NormalizeText(data.VarSymbol) ?? invoiceNumber;
                invoice.IssueDt = data.IssueDt == null ? null : InvoiceValueParser.FormatIsoDate(data.IssueDt.Value);
                invoice.SupplierName = supplierName;
                invoice.SupplierId = resolvedSupplierId ?? (isNew ? null : invoice.SupplierId);
                invoice.CurrencySymbol = InvoiceValueParser.NormalizeText(data.CurrencySymbol) ?? GetSupplierCurrencySymbol(invoice.SupplierId);
                invoice.ShippingCostText = data.ShippingCost == null ? null : InvoiceValueParser.FormatDecimal(data.ShippingCost.Value);
                invoice.TotalPriceText = data.TotalPrice == null ? null : InvoiceValueParser.FormatDecimal(data.TotalPrice.Value);

                _database.Save(invoice);

                var existingRows = isNew ? new List<IPurchaseInvoiceRow>() : _repository.GetRows(invoice.Id);
                var rowsToDelete = new List<IPurchaseInvoiceRow>();

                for (var position = 0; position < data.Items.Count; position++)
                {
                    var item = data.Items[position];
                    var existingRow = position < existingRows.Count ? existingRows[position] : null;

                    if ((existingRow != null) && RowLooksUnchanged(existingRow, item))
                    {
                        if (existingRow.SortOrder != position)
                        {
                            existingRow.SortOrder = position;
                            _database.Save(existingRow);
                        }

                        continue;
                    }

                    if (existingRow != null)
                    {
                        rowsToDelete.Add(existingRow);
                    }

                    var row = _database.New<IPurchaseInvoiceRow>();
                    row.InvoiceId = invoice.Id;
                    row.SortOrder = position;
                    row.SupplierMaterialIdentifier = InvoiceValueParser.NormalizeText(item.MaterialIdentifier);
                    row.SupplierBatchIdentifier = InvoiceValueParser.NormalizeText(item.BatchIdentifier);
                    row.BatchNumber = row.SupplierBatchIdentifier;
                    row.MaterialId = ResolveMaterialId(row.SupplierMaterialIdentifier, invoice.SupplierId, invoice.Id);
                    row.AmountText = item.Amount == null ? null : InvoiceValueParser.FormatDecimal(item.Amount.Value);
                    row.UnitSymbol = InvoiceValueParser.NormalizeText(item.UnitSymbol);
                    row.UntaxedPriceText = item.UntaxedPrice == null ? null : InvoiceValueParser.FormatDecimal(item.UntaxedPrice.Value);

                    _database.Save(row);
                }

                rowsToDelete.AddRange(existingRows.Skip(data.Items.Count));
                DeleteRows(invoice.Id, rowsToDelete);

                var document = _database.New<IPurchaseInvoiceDocument>();
                document.InvoiceId = invoice.Id;
                document.InsertDt = now;
                document.SourceDocumentName = documentName;
                document.SourceDocumentContentBase64 = documentContent == null ? null : Convert.ToBase64String(documentContent);
                _database.Save(document);

                invoiceId = invoice.Id;

                tx.Commit();
            }

            _validationRunner.Validate(invoiceId);

            return new InvoiceUploadResult { InvoiceId = invoiceId };
        }

        private static bool RowLooksUnchanged(IPurchaseInvoiceRow row, InvoiceDocumentItem item)
        {
            return InvoiceValueParser.TextEquals(row.SupplierMaterialIdentifier, item.MaterialIdentifier)
                   && InvoiceValueParser.TextEquals(row.SupplierBatchIdentifier, item.BatchIdentifier)
                   && InvoiceValueParser.TextEquals(row.UnitSymbol, item.UnitSymbol)
                   && InvoiceValueParser.ParseDecimal(row.AmountText) == item.Amount
                   && InvoiceValueParser.ParseDecimal(row.UntaxedPriceText) == item.UntaxedPrice;
        }

        private void DeleteRows(int invoiceId, IList<IPurchaseInvoiceRow> rows)
        {
            if (!rows.Any())
            {
                return;
            }

            var rowIds = rows.Select(r => r.Id).ToList();
            var validations = _repository.GetValidations(invoiceId).Where(v => v.RowId != null && rowIds.Contains(v.RowId.Value)).ToList();

            _database.DeleteAll(validations);
            _database.DeleteAll(rows);
        }

        private int? ResolveSupplierId(string supplierName, int exceptInvoiceId)
        {
            if (supplierName == null)
            {
                return null;
            }

            return _supplierRepository.GetSupplier(supplierName)?.Id ?? _repository.FindSupplierIdUsedForName(supplierName, exceptInvoiceId);
        }

        private int? ResolveMaterialId(string supplierMaterialIdentifier, int? supplierId, int invoiceId)
        {
            if (supplierMaterialIdentifier == null)
            {
                return null;
            }

            return _materialRepository.GetMaterialByName(supplierMaterialIdentifier)?.Id
                   ?? _repository.FindMaterialIdUsedForIdentifier(supplierMaterialIdentifier, supplierId, invoiceId);
        }

        private string GetSupplierCurrencySymbol(int? supplierId)
        {
            if (supplierId == null)
            {
                return null;
            }

            var supplier = _supplierRepository.GetSupplier(supplierId.Value);
            return supplier == null ? null : _currencyRepository.GetCurrency(supplier.CurrencyId)?.Symbol;
        }

        #endregion

        #region Read

        public List<PurchaseInvoiceListItemModel> GetUnprocessedInvoices()
        {
            return _repository.GetUnprocessedInvoices()
                .Select(invoice =>
                {
                    var openIssues = _repository.GetValidations(invoice.Id).Where(v => v.ResolveDt == null).ToList();

                    return new PurchaseInvoiceListItemModel
                    {
                        Id = invoice.Id,
                        LastChangeDt = InvoiceValueParser.FormatDisplayDateTime(invoice.UpdateDt ?? invoice.InsertDt),
                        LastChangeUser = (invoice.UpdateUserId != null ? invoice.UpdateUser : invoice.InsertUser)?.EMail,
                        Supplier = invoice.Supplier?.Name ?? invoice.SupplierName,
                        InvoiceNumber = invoice.InvoiceNumber,
                        HasErrors = openIssues.Any(v => !v.IsWarning),
                        HasWarnings = openIssues.Any(v => v.IsWarning)
                    };
                })
                .ToList();
        }

        /// <summary>
        /// Otevreni faktury v dialogu - rozpracovana faktura se pri kazdem otevreni znovu zvaliduje
        /// (od minula se mohlo zmenit neco mimo fakturu - materialy, sarze, dodavatele, ucetni balicky...)
        /// </summary>
        public PurchaseInvoiceDetailModel OpenDetail(int invoiceId)
        {
            if (!_repository.IsProcessed(invoiceId))
            {
                _validationRunner.Validate(invoiceId);
            }

            return GetDetail(invoiceId);
        }

        public PurchaseInvoiceDetailModel GetDetail(int invoiceId)
        {
            var invoice = _repository.GetInvoice(invoiceId) ?? throw new InvalidOperationException("Faktura neexistuje");
            var rows = _repository.GetRows(invoiceId);
            var validations = _repository.GetValidations(invoiceId);
            var calculation = _priceCalculator.Calculate(invoice, rows);
            var isProcessed = rows.Any(r => r.ConfirmDt != null);

            var openIssues = validations.Where(v => v.ResolveDt == null).ToList();
            var approvedWarnings = validations.Where(v => v.ResolveDt != null && v.IsWarning && v.ResolveUserId != null).ToList();

            var issueDt = InvoiceValueParser.ParseDate(invoice.IssueDt);

            var model = new PurchaseInvoiceDetailModel
            {
                Id = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber,
                VarSymbol = invoice.VarSymbol,
                IssueDt = issueDt == null ? invoice.IssueDt : InvoiceValueParser.FormatIsoDate(issueDt.Value),
                Supplier = invoice.Supplier?.Name ?? invoice.SupplierName,
                SupplierFromDocument = invoice.SupplierName,
                CurrencySymbol = invoice.CurrencySymbol,
                ShippingCostText = invoice.ShippingCostText,
                TotalPriceText = invoice.TotalPriceText,
                Note = invoice.Note,
                CreatedInfo = $"Založil/a {invoice.InsertUser?.EMail} {InvoiceValueParser.FormatDisplayDateTime(invoice.InsertDt)}",
                ChangedInfo = invoice.UpdateDt == null ? null : $"naposledy změnil/a {invoice.UpdateUser?.EMail} {InvoiceValueParser.FormatDisplayDateTime(invoice.UpdateDt.Value)}",
                PrimaryCurrencySymbol = calculation.PrimaryCurrencySymbol,
                IsProcessed = isProcessed,
                HasErrors = openIssues.Any(v => !v.IsWarning),
                HasWarnings = openIssues.Any(v => v.IsWarning),
                CanConfirm = !isProcessed && !openIssues.Any()
            };

            foreach (var row in rows)
            {
                var material = row.MaterialId == null ? null : _materialRepository.GetMaterialById(row.MaterialId.Value);
                var rowCalc = calculation.ForRow(row.Id);

                var rowModel = new PurchaseInvoiceRowModel
                {
                    RowId = row.Id,
                    Position = row.SortOrder + 1,
                    SupplierMaterialIdentifier = row.SupplierMaterialIdentifier,
                    SupplierBatchIdentifier = row.SupplierBatchIdentifier,
                    BatchNumber = row.BatchNumber,
                    MaterialName = material?.Name,
                    AmountText = row.AmountText,
                    UnitSymbol = row.UnitSymbol,
                    UnitOptions = GetUnitOptions(material, row.UnitSymbol),
                    UntaxedPriceText = row.UntaxedPriceText,
                    IsExcluded = row.ExcludeDt != null,
                    IsConfirmed = row.ConfirmDt != null,
                    HasError = openIssues.Any(v => v.RowId == row.Id && !v.IsWarning),
                    HasWarning = openIssues.Any(v => v.RowId == row.Id && v.IsWarning)
                };

                if (rowCalc != null)
                {
                    rowModel.PriceExplanation.AddRange(rowCalc.Explanation);

                    if (rowCalc.FinalPricePrimary != null)
                    {
                        rowModel.FinalPriceText = $"{InvoiceValueParser.FormatPrice(rowCalc.FinalPricePrimary.Value)} {calculation.PrimaryCurrencySymbol}";
                    }
                    else if (rowCalc.Error != null)
                    {
                        rowModel.FinalPriceText = "?";
                        rowModel.PriceExplanation.Add(rowCalc.Error);
                    }
                    else
                    {
                        rowModel.FinalPriceText = "-";
                    }
                }

                model.Rows.Add(rowModel);
            }

            model.Issues.AddRange(openIssues
                .OrderBy(v => v.IsWarning)
                .ThenBy(v => v.Id)
                .Select(v => new PurchaseInvoiceIssueModel { Id = v.Id, RowId = v.RowId, Message = v.Message, IsWarning = v.IsWarning }));

            model.Issues.AddRange(approvedWarnings
                .OrderBy(v => v.Id)
                .Select(v => new PurchaseInvoiceIssueModel
                {
                    Id = v.Id,
                    RowId = v.RowId,
                    Message = v.Message,
                    IsWarning = true,
                    IsApproved = true,
                    ApprovedInfo = $"schválil/a {GetUserEmail(v.ResolveUserId)} {InvoiceValueParser.FormatDisplayDateTime(v.ResolveDt.Value)}"
                }));

            return model;
        }

        private List<string> GetUnitOptions(IExtendedMaterialModel material, string currentSymbol)
        {
            var options = material == null
                ? _unitRepository.GetAllUnits().Select(u => u.Symbol).ToList()
                : _conversionHelper.GetCompatibleUnits(material.NominalUnit.Id).Select(u => u.Symbol).ToList();

            currentSymbol = InvoiceValueParser.NormalizeText(currentSymbol);
            if ((currentSymbol != null) && !options.Any(o => InvoiceValueParser.TextEquals(o, currentSymbol)))
            {
                options.Insert(0, currentSymbol);
            }

            return options.Distinct().ToList();
        }

        private string GetUserEmail(int? userId)
        {
            if (userId == null)
            {
                return null;
            }

            var uid = userId.Value;
            return _database.SelectFrom<Elsa.Core.Entities.Commerce.Common.Security.IUser>().Where(u => u.Id == uid).Take(1).Execute().FirstOrDefault()?.EMail;
        }

        #endregion

        #region Edit

        public PurchaseInvoiceDetailModel Save(PurchaseInvoiceSaveRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var now = DateTime.Now;
            var userId = _session.User.Id;

            using (var tx = _database.OpenTransaction())
            {
                var invoice = EnsureUnprocessedInvoice(request.InvoiceId);
                var rows = _repository.GetRows(invoice.Id);

                invoice.InvoiceNumber = InvoiceValueParser.NormalizeText(request.InvoiceNumber);
                invoice.VarSymbol = InvoiceValueParser.NormalizeText(request.VarSymbol);
                invoice.IssueDt = NormalizeDate(request.IssueDt);
                invoice.CurrencySymbol = InvoiceValueParser.NormalizeText(request.CurrencySymbol);
                invoice.ShippingCostText = InvoiceValueParser.NormalizeText(request.ShippingCostText);
                invoice.TotalPriceText = InvoiceValueParser.NormalizeText(request.TotalPriceText);
                invoice.Note = InvoiceValueParser.NormalizeText(request.Note);

                ApplySupplier(invoice, InvoiceValueParser.NormalizeText(request.Supplier));

                invoice.UpdateDt = now;
                invoice.UpdateUserId = userId;

                _database.Save(invoice);

                foreach (var rowRequest in request.Rows ?? new List<PurchaseInvoiceRowSaveRequest>())
                {
                    var row = rows.FirstOrDefault(r => r.Id == rowRequest.RowId) ?? throw new InvalidOperationException("Neplatný řádek faktury");

                    if (rowRequest.IsExcluded && row.ExcludeDt == null)
                    {
                        row.ExcludeDt = now;
                        row.ExcludeUserId = userId;
                    }
                    else if (!rowRequest.IsExcluded && row.ExcludeDt != null)
                    {
                        row.ExcludeDt = null;
                        row.ExcludeUserId = null;
                    }

                    row.BatchNumber = InvoiceValueParser.NormalizeText(rowRequest.BatchNumber);
                    row.AmountText = InvoiceValueParser.NormalizeText(rowRequest.AmountText);
                    row.UnitSymbol = InvoiceValueParser.NormalizeText(rowRequest.UnitSymbol);
                    row.UntaxedPriceText = InvoiceValueParser.NormalizeText(rowRequest.UntaxedPriceText);

                    // neznamy material => bez materialu, problem nahlasi validace
                    var materialName = InvoiceValueParser.NormalizeText(rowRequest.MaterialName);
                    row.MaterialId = materialName == null ? null : _materialRepository.GetMaterialByName(materialName)?.Id;

                    _database.Save(row);
                }

                tx.Commit();
            }

            _validationRunner.Validate(request.InvoiceId);

            return GetDetail(request.InvoiceId);
        }

        private void ApplySupplier(IPurchaseInvoice invoice, string supplierText)
        {
            if (supplierText == null)
            {
                invoice.SupplierId = null;
                return;
            }

            if (invoice.SupplierId != null)
            {
                var current = _supplierRepository.GetSupplier(invoice.SupplierId.Value);
                if ((current != null) && InvoiceValueParser.TextEquals(current.Name, supplierText))
                {
                    return;
                }
            }

            var supplier = _supplierRepository.GetSupplier(supplierText);
            if (supplier != null)
            {
                invoice.SupplierId = supplier.Id;

                // SupplierName zustava nazev z dokumentu - vznika tim mapovani "nazev z dokumentu" -> dodavatel pro dalsi faktury
                if (invoice.SupplierName == null)
                {
                    invoice.SupplierName = supplierText;
                }

                return;
            }

            // neznamy dodavatel - ulozi se zadany text, problem nahlasi validace
            invoice.SupplierId = null;
            invoice.SupplierName = supplierText;
        }

        private static string NormalizeDate(string text)
        {
            text = InvoiceValueParser.NormalizeText(text);
            var parsed = InvoiceValueParser.ParseDate(text);

            return parsed == null ? text : InvoiceValueParser.FormatIsoDate(parsed.Value);
        }

        public PurchaseInvoiceDetailModel ApproveWarning(int invoiceId, int validationId)
        {
            EnsureUnprocessedInvoice(invoiceId);

            _validationRunner.ApproveWarning(invoiceId, validationId);

            return GetDetail(invoiceId);
        }

        public PurchaseInvoiceDetailModel Revalidate(int invoiceId)
        {
            EnsureUnprocessedInvoice(invoiceId);

            _validationRunner.Validate(invoiceId);

            return GetDetail(invoiceId);
        }

        public void Delete(int invoiceId)
        {
            _repository.DeleteInvoice(invoiceId);
        }

        private IPurchaseInvoice EnsureUnprocessedInvoice(int invoiceId)
        {
            var invoice = _repository.GetInvoice(invoiceId) ?? throw new InvalidOperationException("Faktura neexistuje");

            if (_repository.IsProcessed(invoiceId))
            {
                throw new InvalidOperationException("Faktura již byla zpracována (šarže byly vytvořeny), nelze ji měnit");
            }

            return invoice;
        }

        #endregion

        #region Confirm

        /// <summary>
        /// Vytvori sarze ze vsech nevyloucenych radku. Probehne jen pokud faktura nema zadne nevyresene validacni problemy.
        /// </summary>
        public void Confirm(int invoiceId)
        {
            EnsureUnprocessedInvoice(invoiceId);

            var openIssues = _validationRunner.Validate(invoiceId).Where(v => v.ResolveDt == null).ToList();
            if (openIssues.Any())
            {
                throw new InvalidOperationException("Faktura má nevyřešené problémy, nelze naskladnit");
            }

            var now = DateTime.Now;
            var userId = _session.User.Id;

            using (var tx = _database.OpenTransaction())
            {
                var invoice = EnsureUnprocessedInvoice(invoiceId);
                var rows = _repository.GetRows(invoiceId);
                var calculation = _priceCalculator.Calculate(invoice, rows);

                var supplier = _supplierRepository.GetSupplier(invoice.SupplierId ?? 0) ?? throw new InvalidOperationException("Neznámý dodavatel");
                var issueDt = InvoiceValueParser.ParseDate(invoice.IssueDt) ?? throw new InvalidOperationException("Neplatné datum faktury");

                foreach (var row in rows.Where(r => r.ExcludeDt == null && r.MaterialBatchId == null))
                {
                    var material = _materialRepository.GetMaterialById(row.MaterialId ?? 0) ?? throw new InvalidOperationException("Neznámý materiál");
                    var unit = _unitRepository.GetUnitBySymbol(row.UnitSymbol?.Trim()) ?? throw new InvalidOperationException($"Neznámá jednotka \"{row.UnitSymbol}\"");
                    var amount = InvoiceValueParser.ParseDecimal(row.AmountText) ?? throw new InvalidOperationException("Neplatné množství");
                    var price = calculation.ForRow(row.Id)?.FinalPrice ?? throw new InvalidOperationException("Nelze spočítat cenu položky");

                    var batchNumber = InvoiceValueParser.NormalizeText(row.BatchNumber);
                    if (batchNumber == null)
                    {
                        batchNumber = _materialFacade.GetMaterialInfo(material.Id)?.AutoBatchNr
                                      ?? throw new InvalidOperationException($"Pro materiál \"{material.Name}\" musí být uvedeno číslo šarže");
                    }

                    var batch = _batchRepository.SaveBottomLevelMaterialBatch(
                        0,
                        material.Adaptee,
                        amount,
                        unit,
                        batchNumber,
                        issueDt,
                        price,
                        invoice.InvoiceNumber,
                        supplier.Name,
                        invoice.CurrencySymbol?.Trim(),
                        invoice.VarSymbol);

                    row.BatchNumber = batchNumber;
                    row.MaterialBatchId = batch.Batch.Id;
                    row.ConfirmDt = now;
                    row.ConfirmUserId = userId;

                    _database.Save(row);
                }

                tx.Commit();
            }

            _log.Info($"Purchase invoice Id={invoiceId} confirmed - batches created");
        }

        #endregion
    }
}
