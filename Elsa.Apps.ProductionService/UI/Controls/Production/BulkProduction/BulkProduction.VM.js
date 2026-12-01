var app = app || {};
app.bulkProduction = app.bulkProduction || {};
app.bulkProduction.VM = app.bulkProduction.VM || function () {

    const self = this;
    const AMOUNT_SCALE = 10000;

    // true = v potvrzovacim dialogu musi obsluha kontrolne zadat celkove vyrabene mnozstvi
    const REQUIRE_TOTAL_CHECK = false;

    // po otevreni potvrzovaciho dialogu jde vyroba spustit az po uplynuti teto doby
    const CONFIRM_DELAY_SECONDS = 5;
    const CONFIRM_BUTTON_TEXT = "Spustit výrobu";

    self.recipeNames = [];
    self.selectedRecipeName = null;
    self.candidates = [];
    self.hasCandidates = false;
    self.showNoCandidates = false;
    self.allSelected = false;
    self.isLoading = false;

    // vsechny nactene radky; self.candidates obsahuje jen ty, ktere nejsou vyloucene
    let allCandidates = [];
    const excludedMaterials = new Set();
    const excludedBatches = new Set();
    self.hiddenCount = 0;

    // filtr podle cisel sarzi zadanych do textoveho pole (oddelovac carka, strednik nebo mezera)
    self.batchFilterText = "";
    self.batchFilterMessage = "";
    self.hasBatchFilterMessage = false;
    self.isBatchFilterActive = false;
    self.hasLoadedCandidates = false;

    // trideni: null = poradi ze serveru (nejnovejsi sarze nahore), "material", "batch"
    const SORT_STORAGE_KEY = "elsa.bulkProduction.sort";
    self.sortKey = null;
    self.sortDesc = false;
    self.materialSortIndicator = "";
    self.batchSortIndicator = "";
    self.hasHidden = false;
    self.hiddenText = "";

    self.selectedCount = 0;
    self.selectedCountText = "";
    self.canStart = false;
    self.startDisabled = true;
    self.validationMessage = "";
    self.hasValidationMessage = false;

    self.confirmOpen = false;
    self.confirmRows = [];
    self.confirmUnit = "";
    self.confirmRecipeName = "";
    self.expectedTotalError = "";
    self.hasExpectedTotalError = false;
    self.isProcessing = false;

    self.requireTotalCheck = REQUIRE_TOTAL_CHECK;
    self.confirmCountdown = 0;
    self.confirmDisabled = true;
    self.confirmButtonText = CONFIRM_BUTTON_TEXT;
    let confirmTimer = null;

    self.resultMessage = "";
    self.hasResultMessage = false;
    self.errorMessage = "";
    self.hasErrorMessage = false;

    const toScaled = function (value) {
        return Math.round(value * AMOUNT_SCALE);
    };

    const parseAmount = function (text) {
        if (text === null || text === undefined) {
            return NaN;
        }

        const normalized = String(text).replace(/\s/g, "").replace(",", ".");
        if (normalized.length === 0 || !/^-?\d*\.?\d+$/.test(normalized)) {
            return NaN;
        }

        return Number(normalized);
    };

    const formatAmount = function (value) {
        return String(toScaled(value) / AMOUNT_SCALE).replace(".", ",");
    };

    const getCandidate = function (key) {
        for (let candidate of self.candidates) {
            if (candidate.Key === key) {
                return candidate;
            }
        }

        return null;
    };

    const getSelected = function () {
        return self.candidates.filter(function (c) { return c.selected; });
    };

    const pluralizeItems = function (count) {
        if (count === 1) {
            return "1 položka";
        }

        if (count >= 2 && count <= 4) {
            return count + " položky";
        }

        return count + " položek";
    };

    const setMessage = function (validationMessage) {
        self.validationMessage = validationMessage || "";
        self.hasValidationMessage = self.validationMessage.length > 0;
    };

    const recalculate = function () {

        for (let candidate of self.candidates) {
            const amount = parseAmount(candidate.amountText);

            candidate.amount = amount;
            candidate.amountInvalid = isNaN(amount)
                || amount <= 0
                || toScaled(amount) > toScaled(candidate.ProducibleAmount)
                || (candidate.IntegerOnly && !Number.isInteger(amount));
        }

        const selected = getSelected();
        const units = new Set(selected.map(function (c) { return c.UnitSymbol; }));

        self.selectedCount = selected.length;
        self.selectedCountText = selected.length > 0 ? ("Vybráno: " + pluralizeItems(selected.length)) : "";
        self.hasCandidates = self.candidates.length > 0;
        self.allSelected = self.candidates.length > 0 && selected.length === self.candidates.length;
        self.hasLoadedCandidates = allCandidates.length > 0;
        self.showNoCandidates = (!self.isLoading) && (!!self.selectedRecipeName) && self.candidates.length === 0;
        self.hiddenCount = allCandidates.length - self.candidates.length;
        self.hasHidden = self.hiddenCount > 0;
        self.hiddenText = "Zobrazit skryté řádky (" + self.hiddenCount + ")";

        if (units.size > 1) {
            setMessage("Vybrané položky nemají stejnou jednotku (" + Array.from(units).join(", ") + "), hromadnou výrobu nelze spustit.");
        } else if (selected.some(function (c) { return c.amountInvalid; })) {
            setMessage("Některá vybraná položka má neplatné množství (musí být větší než nula a nejvýše dostupné maximum).");
        } else {
            setMessage("");
        }

        self.canStart = (!self.isProcessing) && selected.length > 0 && !self.hasValidationMessage;
        self.startDisabled = !self.canStart;
        updateConfirmButton();
    };

    const clearMessages = function () {
        self.resultMessage = "";
        self.hasResultMessage = false;
        self.errorMessage = "";
        self.hasErrorMessage = false;
    };

    const loadSortPreference = function () {
        try {
            const stored = JSON.parse(window.localStorage.getItem(SORT_STORAGE_KEY) || "null");
            if (stored && (stored.key === "material" || stored.key === "batch")) {
                self.sortKey = stored.key;
                self.sortDesc = !!stored.desc;
            }
        } catch (e) {
            console.warn("Cannot read bulk production sort preference", e);
        }
    };

    const saveSortPreference = function () {
        try {
            if (self.sortKey) {
                window.localStorage.setItem(SORT_STORAGE_KEY, JSON.stringify({ "key": self.sortKey, "desc": self.sortDesc }));
            } else {
                window.localStorage.removeItem(SORT_STORAGE_KEY);
            }
        } catch (e) {
            console.warn("Cannot store bulk production sort preference", e);
        }
    };

    const compareText = function (a, b) {
        return (a || "").localeCompare(b || "", "cs", { numeric: true, sensitivity: "base" });
    };

    const sortCandidates = function (list) {
        const direction = self.sortDesc ? -1 : 1;

        return list.sort(function (a, b) {
            let result = 0;

            if (self.sortKey === "material") {
                result = direction * compareText(a.TargetMaterialName, b.TargetMaterialName)
                    || direction * compareText(a.BatchNumber, b.BatchNumber);
            } else if (self.sortKey === "batch") {
                result = direction * compareText(a.BatchNumber, b.BatchNumber)
                    || direction * compareText(a.TargetMaterialName, b.TargetMaterialName);
            }

            return result || (a.serverOrder - b.serverOrder);
        });
    };

    const updateSortIndicators = function () {
        const arrow = self.sortDesc ? "▼" : "▲";
        self.materialSortIndicator = self.sortKey === "material" ? arrow : "";
        self.batchSortIndicator = self.sortKey === "batch" ? arrow : "";
    };

    const normalizeBatch = function (batchNumber) {
        return String(batchNumber || "").trim().toUpperCase();
    };

    // vrati mnozinu platnych (normalizovanych) cisel sarzi z filtru, nebo null pokud filtr neni aktivni
    const evaluateBatchFilter = function () {
        const text = self.batchFilterText || "";
        const tokens = text.split(/[,;\s]+/).map(normalizeBatch).filter(function (t) { return t.length > 0; });

        const known = new Set(allCandidates.map(function (c) { return normalizeBatch(c.BatchNumber); }));

        const valid = new Set();
        const unknown = [];

        // posledni token, za kterym jeste neni oddelovac, se teprve pise - nehlasime ho jako neznamy,
        // pokud muze byt zacatkem nektereho cisla sarze
        const endsWithSeparator = /[,;\s]$/.test(text);

        tokens.forEach(function (token, index) {
            if (known.has(token)) {
                valid.add(token);
                return;
            }

            const isTyping = (!endsWithSeparator) && index === tokens.length - 1;
            if (isTyping && Array.from(known).some(function (k) { return k.indexOf(token) === 0; })) {
                return;
            }

            if (unknown.indexOf(token) < 0) {
                unknown.push(token);
            }
        });

        self.batchFilterMessage = unknown.length > 0 ? ("Neznámé šarže: " + unknown.join(", ")) : "";
        self.hasBatchFilterMessage = unknown.length > 0;
        self.isBatchFilterActive = valid.size > 0;

        return valid.size > 0 ? valid : null;
    };

    const applyExclusions = function () {
        const batchFilter = evaluateBatchFilter();

        self.candidates = sortCandidates(allCandidates.filter(function (c) {
            const excluded = excludedMaterials.has(c.TargetMaterialId)
                || excludedBatches.has(c.BatchNumber)
                || (batchFilter !== null && !batchFilter.has(normalizeBatch(c.BatchNumber)));
            if (excluded) {
                c.selected = false;
            }

            return !excluded;
        }));

        updateSortIndicators();
        recalculate();
    };

    // kliknuti na sloupec: vzestupne -> sestupne -> vychozi poradi
    self.sortBy = function (key) {
        if (self.sortKey !== key) {
            self.sortKey = key;
            self.sortDesc = false;
        } else if (!self.sortDesc) {
            self.sortDesc = true;
        } else {
            self.sortKey = null;
            self.sortDesc = false;
        }

        saveSortPreference();
        applyExclusions();
    };

    const receiveCandidates = function (received) {

        self.isLoading = false;

        allCandidates = (received || []).map(function (c, index) {
            c.serverOrder = index;
            c.selected = false;
            c.amountText = formatAmount(c.ProducibleAmount);
            c.amountInvalid = false;
            return c;
        });

        applyExclusions();
        lt.notify();
    };

    const loadCandidates = function () {

        allCandidates = [];
        self.candidates = [];
        self.isLoading = !!self.selectedRecipeName;
        recalculate();

        if (!self.selectedRecipeName) {
            lt.notify();
            return;
        }

        lt.api("/bulkProduction/getCandidates").query({ "recipeName": self.selectedRecipeName }).get(receiveCandidates);
    };

    self.loadRecipeNames = function () {
        lt.api("/bulkProduction/getRecipeNames").get(function (received) {
            self.recipeNames = received || [];

            if (self.selectedRecipeName && self.recipeNames.indexOf(self.selectedRecipeName) < 0) {
                self.selectedRecipeName = null;
                self.candidates = [];
                recalculate();
            }

            // jedina dostupna receptura se vybere automaticky
            if ((!self.selectedRecipeName) && self.recipeNames.length === 1) {
                self.selectRecipe(self.recipeNames[0]);
            }

            lt.notify();
        });
    };

    const todayIso = function () {
        const now = new Date();
        const pad = function (n) { return (n < 10 ? "0" : "") + n; };
        return now.getFullYear() + "-" + pad(now.getMonth() + 1) + "-" + pad(now.getDate());
    };

    // Prepne na tab Sarze a vyhleda sarze vytvorene dnes.
    // ts zajisti, ze se hash zmeni i pri opakovane vyrobe ve stejny den.
    const showTodaysBatches = function () {
        if (app.urlBus) {
            app.urlBus.set("findBatches", { "from": todayIso(), "ts": Date.now() }, true);
        }

        // prepnuti tabu probehne az v obsluze hashchange, proto scrollujeme az potom
        setTimeout(scrollToTop, 0);
        setTimeout(scrollToTop, 300);
    };

    const scrollToTop = function () {
        window.scrollTo(0, 0);
        document.documentElement.scrollTop = 0;
        document.body.scrollTop = 0;
    };

    // Uvede formular do stavu jako po prvnim otevreni
    self.resetForm = function () {
        clearMessages();
        stopConfirmCountdown();
        self.confirmOpen = false;
        self.confirmRows = [];
        self.confirmUnit = "";
        self.confirmRecipeName = "";
        setExpectedTotalError("");
        self.selectedRecipeName = null;
        excludedMaterials.clear();
        excludedBatches.clear();
        self.batchFilterText = "";
        allCandidates = [];
        self.candidates = [];
        self.isLoading = false;
        recalculate();
        self.loadRecipeNames();
    };

    self.selectRecipe = function (recipeName) {
        clearMessages();
        self.confirmOpen = false;
        self.selectedRecipeName = recipeName || null;
        excludedMaterials.clear();
        excludedBatches.clear();
        self.batchFilterText = "";
        loadCandidates();
    };

    self.reload = function () {
        clearMessages();
        self.loadRecipeNames();
        loadCandidates();
    };

    self.setSelected = function (key, isSelected) {
        const candidate = getCandidate(key);
        if (!candidate) {
            return;
        }

        candidate.selected = !!isSelected;
        recalculate();
    };

    self.excludeMaterial = function (materialId) {
        excludedMaterials.add(materialId);
        applyExclusions();
    };

    self.excludeBatch = function (batchNumber) {
        excludedBatches.add(batchNumber);
        applyExclusions();
    };

    // zaskrtne / odskrtne vsechny zobrazene radky (skryte zustavaji odskrtnute)
    self.setAllSelected = function (isSelected) {
        for (let c of self.candidates) {
            c.selected = !!isSelected;
        }

        recalculate();
    };

    self.setBatchFilter = function (text) {
        self.batchFilterText = text || "";
        applyExclusions();
    };

    self.showHidden = function () {
        excludedMaterials.clear();
        excludedBatches.clear();
        self.batchFilterText = "";
        applyExclusions();
    };

    // vraci text, ktery ma byt v inputu - mnozstvi nad maximem se orizne na maximum
    self.setAmount = function (key, text) {
        const candidate = getCandidate(key);
        if (!candidate) {
            return text;
        }

        const amount = parseAmount(text);
        if (!isNaN(amount) && toScaled(amount) > toScaled(candidate.ProducibleAmount)) {
            text = formatAmount(candidate.ProducibleAmount);
        }

        candidate.amountText = text;
        recalculate();

        return text;
    };

    function updateConfirmButton() {
        self.confirmDisabled = self.isProcessing || self.confirmCountdown > 0;
        self.confirmButtonText = self.confirmCountdown > 0
            ? (CONFIRM_BUTTON_TEXT + " (" + self.confirmCountdown + ")")
            : CONFIRM_BUTTON_TEXT;
    }

    const stopConfirmCountdown = function () {
        if (confirmTimer !== null) {
            clearInterval(confirmTimer);
            confirmTimer = null;
        }

        self.confirmCountdown = 0;
        updateConfirmButton();
    };

    const startConfirmCountdown = function () {
        stopConfirmCountdown();

        self.confirmCountdown = CONFIRM_DELAY_SECONDS;
        updateConfirmButton();

        if (self.confirmCountdown <= 0) {
            return;
        }

        confirmTimer = setInterval(function () {
            self.confirmCountdown--;

            if (self.confirmCountdown <= 0) {
                stopConfirmCountdown();
            } else {
                updateConfirmButton();
            }

            lt.notify();
        }, 1000);
    };

    self.openConfirm = function () {
        recalculate();

        if (!self.canStart) {
            return;
        }

        const selected = getSelected();

        self.confirmRows = selected
            .map(function (c) {
                return {
                    Key: c.Key,
                    TargetMaterialName: c.TargetMaterialName,
                    BatchNumber: c.BatchNumber,
                    amountText: formatAmount(c.amount) + " " + c.UnitSymbol
                };
            })
            .sort(function (a, b) {
                return a.TargetMaterialName.localeCompare(b.TargetMaterialName, "cs")
                    || a.BatchNumber.localeCompare(b.BatchNumber, "cs", { numeric: true });
            });

        self.confirmUnit = selected[0].UnitSymbol;
        self.confirmRecipeName = self.selectedRecipeName;
        self.expectedTotalError = "";
        self.hasExpectedTotalError = false;
        self.confirmOpen = true;

        startConfirmCountdown();
    };

    self.closeConfirm = function () {
        if (self.isProcessing) {
            return;
        }

        stopConfirmCountdown();
        self.confirmOpen = false;
        self.confirmRows = [];
    };

    const setExpectedTotalError = function (message) {
        self.expectedTotalError = message || "";
        self.hasExpectedTotalError = self.expectedTotalError.length > 0;
    };

    self.startProduction = function (expectedTotalText) {

        if (self.isProcessing || self.confirmCountdown > 0) {
            return;
        }

        recalculate();
        if (!self.canStart) {
            setExpectedTotalError(self.validationMessage || "Výrobu nelze spustit");
            return;
        }

        const selected = getSelected();

        let scaledTotal = 0;
        for (let c of selected) {
            scaledTotal += toScaled(c.amount);
        }

        // bez kontrolniho zadani posilame soucet vybranych polozek (server ho stejne overuje proti polozkam)
        const expected = REQUIRE_TOTAL_CHECK ? parseAmount(expectedTotalText) : (scaledTotal / AMOUNT_SCALE);
        if (isNaN(expected)) {
            setExpectedTotalError("Zadejte celkové vyráběné množství");
            return;
        }

        if (toScaled(expected) !== scaledTotal) {
            setExpectedTotalError("Zadané celkové množství nesouhlasí s vybranými položkami. Zkontrolujte, co se skutečně vyrábí.");
            return;
        }

        setExpectedTotalError("");
        clearMessages();

        const request = {
            "RecipeName": self.selectedRecipeName,
            "ExpectedTotalAmount": expected,
            "Items": selected.map(function (c) {
                return {
                    "RecipeId": c.RecipeId,
                    "SourceMaterialId": c.SourceMaterialId,
                    "BatchNumber": c.BatchNumber,
                    "Amount": c.amount
                };
            })
        };

        self.isProcessing = true;
        recalculate();

        lt.api("/bulkProduction/produce")
            .body(request)
            .onerror(function (error) {
                self.isProcessing = false;
                self.confirmOpen = false;
                const message = String((error && error.message) ? error.message : (error || "")).replace(/^\d{3}:\s*/, "");
                self.errorMessage = "Hromadná výroba se nezdařila, nic nebylo vyrobeno. " + message;
                self.hasErrorMessage = true;
                loadCandidates();
                lt.notify();
            })
            .post(function () {
                const batchCount = request.Items.length;
                const unit = self.confirmUnit;

                self.isProcessing = false;
                self.resetForm();

                alert("Hromadná výroba byla dokončena.\n\n"
                    + "Vyrobeno šarží: " + batchCount + "\n"
                    + "Celkem: " + formatAmount(scaledTotal / AMOUNT_SCALE) + " " + unit);

                showTodaysBatches();
            });
    };

    loadSortPreference();
    updateSortIndicators();

    setTimeout(self.loadRecipeNames, 0);
};

app.bulkProduction.vm = app.bulkProduction.vm || new app.bulkProduction.VM();
