using System;
using System.Collections.Generic;
using System.Linq;
using Elsa.Apps.Invoices.Entities;
using Elsa.Common.Interfaces;
using Elsa.Common.Logging;
using RobOrm.Core;
using Robowire;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// Spusti vsechny validatory a promitne vysledek do PurchaseInvoiceValidation:
    ///  - novy problem => novy zaznam
    ///  - problem uz evidovany a nevyreseny => beze zmeny
    ///  - warning, ktery user uz schvalil => zustava schvaleny
    ///  - evidovany nevyreseny problem, ktery validatory uz nevraci => ResolveDt = now (ResolveUserId = null)
    /// Problem se identifikuje dvojici (RowId, Message).
    /// </summary>
    public class PurchaseInvoiceValidationRunner
    {
        private readonly IServiceLocator _serviceLocator;
        private readonly IPurchaseInvoiceRepository _repository;
        private readonly IDatabase _database;
        private readonly ISession _session;
        private readonly ILog _log;

        public PurchaseInvoiceValidationRunner(IServiceLocator serviceLocator, IPurchaseInvoiceRepository repository, IDatabase database, ISession session, ILog log)
        {
            _serviceLocator = serviceLocator;
            _repository = repository;
            _database = database;
            _session = session;
            _log = log;
        }

        public List<IPurchaseInvoiceValidation> Validate(int invoiceId)
        {
            var invoice = _repository.GetInvoice(invoiceId) ?? throw new InvalidOperationException("Faktura neexistuje");

            var results = new List<InvoiceValidationResult>();

            foreach (var validator in _serviceLocator.GetCollection<IPurchaseInvoiceValidator>())
            {
                try
                {
                    results.AddRange(validator.Validate(invoice).Where(r => r != null));
                }
                catch (Exception ex)
                {
                    _log.Error($"Purchase invoice validator {validator.GetType().Name} failed for invoice {invoiceId}", ex);
                    results.Add(InvoiceValidationResult.Error($"Chyba validace ({validator.GetType().Name}): {ex.Message}"));
                }
            }

            // stejny problem jen jednou; error ma prednost pred warningem
            var distinctResults = results
                .GroupBy(r => new { r.RowId, r.Message })
                .Select(g => g.OrderBy(r => r.IsWarning).First())
                .ToList();

            var now = DateTime.Now;
            var userId = _session.User?.Id;

            using (var tx = _database.OpenTransaction())
            {
                var existing = _repository.GetValidations(invoiceId);

                foreach (var result in distinctResults)
                {
                    var matches = existing.Where(e => e.RowId == result.RowId && e.Message == result.Message).ToList();

                    var open = matches.FirstOrDefault(m => m.ResolveDt == null);
                    if (open != null)
                    {
                        if (open.IsWarning != result.IsWarning)
                        {
                            open.IsWarning = result.IsWarning;
                            _database.Save(open);
                        }

                        continue;
                    }

                    if (result.IsWarning && matches.Any(m => m.IsWarning && m.ResolveUserId != null))
                    {
                        // warning uz byl schvalen
                        continue;
                    }

                    var record = _database.New<IPurchaseInvoiceValidation>();
                    record.InvoiceId = invoiceId;
                    record.RowId = result.RowId;
                    record.Message = result.Message;
                    record.IsWarning = result.IsWarning;
                    record.AuthorId = userId;
                    record.DetectDt = now;

                    _database.Save(record);
                }

                foreach (var openRecord in existing.Where(e => e.ResolveDt == null))
                {
                    var stillDetected = distinctResults.Any(r => r.RowId == openRecord.RowId && r.Message == openRecord.Message);
                    if (stillDetected)
                    {
                        continue;
                    }

                    openRecord.ResolveDt = now;
                    openRecord.ResolveUserId = null;
                    _database.Save(openRecord);
                }

                tx.Commit();
            }

            return _repository.GetValidations(invoiceId);
        }

        public void ApproveWarning(int invoiceId, int validationId)
        {
            using (var tx = _database.OpenTransaction())
            {
                var validation = _repository.GetValidations(invoiceId).FirstOrDefault(v => v.Id == validationId)
                                 ?? throw new InvalidOperationException("Varování nebylo nalezeno");

                if (!validation.IsWarning)
                {
                    throw new InvalidOperationException("Chybu nelze schválit, je potřeba ji opravit");
                }

                if (validation.ResolveDt == null)
                {
                    validation.ResolveDt = DateTime.Now;
                    validation.ResolveUserId = _session.User.Id;
                    _database.Save(validation);
                }

                tx.Commit();
            }
        }
    }
}
