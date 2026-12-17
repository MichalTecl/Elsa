var app = app || {};
app.purchaseInvoices = app.purchaseInvoices || {};
app.purchaseInvoices.ViewModel = app.purchaseInvoices.ViewModel || function () {

    var self = this;

    var SAVE_DELAY_MS = 250;

    var batchesCreatedListeners = [];
    var saveTimer = null;
    var saving = false;
    var saveAgain = false;
    var afterSaveCallbacks = [];
    var supplierNames = null;
    var supplierCallbacks = [];

    // ---------- seznam rozpracovanych faktur ----------

    self.unprocessed = [];
    self.hasUnprocessed = false;

    self.loadUnprocessed = function () {
        lt.api("/purchaseInvoices/getUnprocessed").get(function (list) {
            (list || []).forEach(function (i) {
                i.LastChangeUser = i.LastChangeUser || "";
                i.Supplier = i.Supplier || "";
                i.InvoiceNumber = i.InvoiceNumber || "";
                i.HasIssues = i.HasErrors || i.HasWarnings;
                i.IssuesTitle = i.HasErrors ? "Faktura obsahuje chyby" : "Faktura obsahuje neschválená varování";
            });

            self.unprocessed = list || [];
            self.hasUnprocessed = self.unprocessed.length > 0;
        });
    };

    self.deleteInvoice = function (invoiceId) {
        lt.api("/purchaseInvoices/deleteInvoice").query({ "invoiceId": invoiceId }).post(function () {
            self.loadUnprocessed();
        });
    };

    self.onBatchesCreated = function (listener) {
        batchesCreatedListeners.push(listener);
    };

    // ---------- dialog faktury ----------

    self.dialogOpen = false;
    self.invoice = null;
    self.saveStateText = "";
    self.confirmDisabled = true;
    self.confirmTitle = "";

    self.explainOpen = false;
    self.explainTitle = "";
    self.explainLines = [];

    var isBusy = function () {
        return saving || !!saveTimer;
    };

    var updateState = function () {
        var invoice = self.invoice;
        var processed = !!invoice && invoice.IsProcessed;

        if (isBusy()) {
            self.saveStateText = "Ukládám…";
        } else if (invoice && !processed) {
            self.saveStateText = "Uloženo";
        } else {
            self.saveStateText = "";
        }

        self.confirmDisabled = !invoice || processed || isBusy() || !invoice.CanConfirm;

        if (!invoice) {
            self.confirmTitle = "";
        } else if (processed) {
            self.confirmTitle = "Faktura již byla naskladněna";
        } else if (isBusy()) {
            self.confirmTitle = "Probíhá ukládání";
        } else if (!invoice.CanConfirm) {
            self.confirmTitle = "Faktura má nevyřešené chyby nebo neschválená varování";
        } else {
            self.confirmTitle = "Vytvořit šarže z faktury";
        }

        lt.notify();
    };

    var toUnitOptions = function (symbols, selected) {
        var values = (symbols || []).slice();

        if (selected && values.indexOf(selected) < 0) {
            values.unshift(selected);
        }

        if (!selected) {
            values.unshift("");
        }

        return values.map(function (s) {
            return { Symbol: s, IsSelected: s === (selected || "") };
        });
    };

    var prepareRow = function (row, invoice) {
        row.UnitSymbol = row.UnitSymbol || "";
        row.SupplierBatchIdentifier = row.SupplierBatchIdentifier || "";
        row.UnitOptions = toUnitOptions(row.UnitOptions, row.UnitSymbol);
        row.BatchDiffers = !!row.SupplierBatchIdentifier && (row.SupplierBatchIdentifier !== (row.BatchNumber || ""));
        row.Title = row.Position + ". " + (row.SupplierMaterialIdentifier || "(bez označení)");
        updateRowFlags(row, invoice);
    };

    var updateRowFlags = function (row, invoice) {
        row.IsLocked = invoice.IsProcessed || row.IsExcluded || row.IsConfirmed;
        row.CanExclude = !invoice.IsProcessed && !row.IsExcluded;
        row.CanInclude = !invoice.IsProcessed && row.IsExcluded;
        row.ShowWarning = !row.HasError && row.HasWarning;
        row.FinalPriceText = row.FinalPriceText || "-";
    };

    var prepareIssues = function (invoice) {
        invoice.Issues.forEach(function (issue) {
            issue.ApprovedInfo = issue.ApprovedInfo || "";
            issue.CanApprove = issue.IsWarning && !issue.IsApproved && !invoice.IsProcessed;
            issue.IsOpenWarning = issue.IsWarning && !issue.IsApproved;
            issue.IsOpenError = !issue.IsWarning;
        });
    };

    var prepareInvoice = function (invoice) {
        invoice.Title = "Faktura " + (invoice.InvoiceNumber || "") + (invoice.IsProcessed ? " (naskladněno)" : "");
        invoice.AuditText = (invoice.CreatedInfo || "") + (invoice.ChangedInfo ? ", " + invoice.ChangedInfo : "");
        invoice.ShowSupplierFromDocument = !!invoice.SupplierFromDocument && invoice.SupplierFromDocument !== invoice.Supplier;
        invoice.Rows.forEach(function (row) { prepareRow(row, invoice); });
        prepareIssues(invoice);
        return invoice;
    };

    // vysledek ze serveru se do modelu promitne jen v "pocitanych" hodnotach - editovane hodnoty zustavaji, aby se neprepsal rozepsany input
    var applyServerDetail = function (d) {
        var invoice = self.invoice;
        if (!invoice || invoice.Id !== d.Id) {
            return;
        }

        invoice.Issues = d.Issues;
        invoice.CanConfirm = d.CanConfirm;
        invoice.HasErrors = d.HasErrors;
        invoice.HasWarnings = d.HasWarnings;
        invoice.IsProcessed = d.IsProcessed;
        invoice.InvoiceNumber = d.InvoiceNumber;
        invoice.CreatedInfo = d.CreatedInfo;
        invoice.ChangedInfo = d.ChangedInfo;
        invoice.Title = "Faktura " + (invoice.InvoiceNumber || "") + (invoice.IsProcessed ? " (naskladněno)" : "");
        invoice.AuditText = (invoice.CreatedInfo || "") + (invoice.ChangedInfo ? ", " + invoice.ChangedInfo : "");

        d.Rows.forEach(function (r) {
            var local = invoice.Rows.find(function (x) { return x.RowId === r.RowId; });
            if (local) {
                local.HasError = r.HasError;
                local.HasWarning = r.HasWarning;
                local.FinalPriceText = r.FinalPriceText;
                local.PriceExplanation = r.PriceExplanation;
                updateRowFlags(local, invoice);
            }
        });

        prepareIssues(invoice);
        updateState();
    };

    var buildRequest = function () {
        var invoice = self.invoice;

        return {
            InvoiceId: invoice.Id,
            InvoiceNumber: invoice.InvoiceNumber,
            VarSymbol: invoice.VarSymbol,
            IssueDt: invoice.IssueDt,
            Supplier: invoice.Supplier,
            CurrencySymbol: invoice.CurrencySymbol,
            ShippingCostText: invoice.ShippingCostText,
            TotalPriceText: invoice.TotalPriceText,
            Note: invoice.Note,
            Rows: invoice.Rows.map(function (row) {
                return {
                    RowId: row.RowId,
                    BatchNumber: row.BatchNumber,
                    MaterialName: row.MaterialName,
                    AmountText: row.AmountText,
                    UnitSymbol: row.UnitSymbol,
                    UntaxedPriceText: row.UntaxedPriceText,
                    IsExcluded: !!row.IsExcluded
                };
            })
        };
    };

    var finishSave = function () {
        saving = false;

        if (saveAgain) {
            saveAgain = false;
            saveNow();
            return;
        }

        updateState();

        while (afterSaveCallbacks.length && !isBusy()) {
            afterSaveCallbacks.shift()();
        }
    };

    var saveNow = function () {
        saveTimer = null;

        if (!self.invoice || self.invoice.IsProcessed) {
            updateState();
            return;
        }

        if (saving) {
            saveAgain = true;
            return;
        }

        saving = true;
        updateState();

        lt.api("/purchaseInvoices/saveInvoice")
            .body(buildRequest())
            .onerror(function (error) {
                saving = false;
                saveAgain = false;
                afterSaveCallbacks = [];
                updateState();
                self.saveStateText = "Uložení selhalo";
                alert((error && (error.message || error.Message)) || error || "Uložení faktury selhalo");
            })
            .post(function (d) {
                applyServerDetail(d);
                self.loadUnprocessed();
                finishSave();
            });
    };

    var whenSaved = function (callback) {
        if (!isBusy()) {
            callback();
            return;
        }

        afterSaveCallbacks.push(callback);

        if (saveTimer) {
            clearTimeout(saveTimer);
            saveNow();
        }
    };

    self.scheduleSave = function () {
        if (!self.invoice || self.invoice.IsProcessed) {
            return;
        }

        if (saveTimer) {
            clearTimeout(saveTimer);
        }

        saveTimer = setTimeout(saveNow, SAVE_DELAY_MS);
        updateState();
    };

    self.openInvoice = function (invoiceId) {
        whenSaved(function () {
            lt.api("/purchaseInvoices/getInvoice").query({ "invoiceId": invoiceId }).get(function (d) {
                self.invoice = prepareInvoice(d);
                self.explainOpen = false;
                self.dialogOpen = true;
                updateState();
            });
        });
    };

    self.closeInvoice = function () {
        whenSaved(function () {
            self.dialogOpen = false;
            self.explainOpen = false;
            self.invoice = null;
            updateState();
        });
    };

    self.setRowExcluded = function (row, excluded) {
        row.IsExcluded = excluded;
        updateRowFlags(row, self.invoice);
        self.scheduleSave();
    };

    self.updateRowUnits = function (row) {
        try {
            app.warehouseActions.vm.searchMaterialUnits(null, function (units) {
                if (units && units.length) {
                    var selected = units.indexOf(row.UnitSymbol) >= 0 ? row.UnitSymbol : units[0];
                    row.UnitSymbol = selected;
                    row.UnitOptions = toUnitOptions(units, selected);
                }
            }, row.MaterialName);
        } catch (e) {
            // jednotky materialu jeste nejsou nactene - nechame puvodni moznosti
        }
    };

    self.approveWarning = function (validationId) {
        var invoiceId = self.invoice.Id;

        whenSaved(function () {
            lt.api("/purchaseInvoices/approveWarning")
                .query({ "invoiceId": invoiceId, "validationId": validationId })
                .post(function (d) {
                    applyServerDetail(d);
                    self.loadUnprocessed();
                });
        });
    };

    self.showExplanation = function (row) {
        var lines = row.PriceExplanation && row.PriceExplanation.length ? row.PriceExplanation : ["Výpočet není k dispozici."];

        self.explainTitle = row.Title;
        self.explainLines = lines.map(function (l, i) { return { Key: i, Text: l }; });
        self.explainOpen = true;
    };

    self.hideExplanation = function () {
        self.explainOpen = false;
    };

    self.confirmInvoice = function () {
        whenSaved(function () {
            var invoice = self.invoice;
            if (!invoice || !invoice.CanConfirm) {
                return;
            }

            if (!confirm("Naskladnit fakturu " + (invoice.InvoiceNumber || "") + "? Vytvoří se šarže ze všech nevyloučených položek.")) {
                return;
            }

            lt.api("/purchaseInvoices/confirmInvoice").query({ "invoiceId": invoice.Id }).post(function () {
                self.dialogOpen = false;
                self.explainOpen = false;
                self.invoice = null;
                updateState();
                self.loadUnprocessed();

                batchesCreatedListeners.forEach(function (l) { l(invoice.Id); });
            });
        });
    };

    self.getSupplierNames = function (query, callback) {
        if (supplierNames) {
            callback(supplierNames);
            return;
        }

        supplierCallbacks.push(callback);
        if (supplierCallbacks.length > 1) {
            return;
        }

        lt.api("/suppliers/getSupplierCurrencyMap").get(function (map) {
            supplierNames = Object.keys(map || {});
            while (supplierCallbacks.length) {
                supplierCallbacks.shift()(supplierNames);
            }
        });
    };

    setTimeout(self.loadUnprocessed, 0);
};

app.purchaseInvoices.vm = app.purchaseInvoices.vm || new app.purchaseInvoices.ViewModel();
