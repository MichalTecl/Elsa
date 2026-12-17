using System;
using System.Collections.Generic;
using Elsa.Apps.Invoices.Entities;
using Elsa.Common.Interfaces;
using RobOrm.Core;

namespace Elsa.Apps.Invoices.PurchaseInvoices.Validation
{
    /// <summary>
    /// ERROR: naskladnuje se do mesice, pro ktery uz existuje balicek ucetnich dat
    /// WARNING: naskladnuje se do jineho nez aktualniho mesice
    /// Rozhoduje datum faktury (podle nej se nastavuje MaterialBatch.Created).
    /// </summary>
    public class InvoicePeriodValidator : IPurchaseInvoiceValidator
    {
        private readonly IDatabase _database;
        private readonly ISession _session;

        public InvoicePeriodValidator(IDatabase database, ISession session)
        {
            _database = database;
            _session = session;
        }

        public IEnumerable<InvoiceValidationResult> Validate(IPurchaseInvoice invoice)
        {
            var issueDt = InvoiceValueParser.ParseDate(invoice.IssueDt);
            if (issueDt == null)
            {
                // chybejici / neplatne datum hlasi InvoiceHeadValidator
                yield break;
            }

            var period = $"{issueDt.Value.Month:00}/{issueDt.Value.Year}";

            if (AccountingPackageExists(issueDt.Value))
            {
                yield return InvoiceValidationResult.Error($"Naskladňujete do období {period}, pro které už existuje balíček účetních dat");
            }

            var now = DateTime.Now;
            if ((issueDt.Value.Year != now.Year) || (issueDt.Value.Month != now.Month))
            {
                yield return InvoiceValidationResult.Warning($"Naskladňujete do jiného než aktuálního měsíce ({period})");
            }
        }

        private bool AccountingPackageExists(DateTime dt)
        {
            var exists = false;

            _database.Sql()
                .ExecuteWithParams(
                    "SELECT TOP 1 1 FROM FinDataGenerationClosure WHERE ProjectId = {0} AND [Year] = {1} AND [Month] = {2}",
                    _session.Project.Id,
                    dt.Year,
                    dt.Month)
                .ReadRows<int>(_ => exists = true);

            return exists;
        }
    }
}
