var app = app || {};
app.bulkProduction = app.bulkProduction || {};
app.bulkProduction.VM = app.bulkProduction.VM || function () {

    const self = this;
    const AMOUNT_SCALE = 10000;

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
    self.confirmError = "";
    self.hasConfirmError = false;
    self.isProcessing = false;

    // kontrola mnozstvi v potvrzovacim dialogu
    let openDetailKey = null;

    // odpis nezpracovaneho zbytku zdrojove sarze do odpadu (nastaveni ze serveru)
    self.canDiscard = false;
    let discardRequiresNote = true;
    let minNoteLength = 5;
    let lastDiscardNote = "";

    // okno pro zadani duvodu odpisu zbytku do odpadu
    let discardDialogKey = null;
    self.discardDialogOpen = false;
    self.discardDialogInfo = "";
    self.discardDialogNote = "";
    self.discardDialogPlaceholder = "";
    self.discardDialogDisabled = true;
    self.unresolvedCount = 0;
    self.hasUnresolved = false;
    self.unresolvedText = "";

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

            const invalid = isNaN(amount)
                || amount <= 0
                || (candidate.IntegerOnly && !Number.isInteger(amount));

            candidate.amount = amount;
            candidate.amountInvalid = invalid && (candidate.selected || String(candidate.amountText || "").trim().length > 0);
            candidate.amountIsValid = !invalid;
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
        } else if (selected.some(function (c) { return !c.amountIsValid; })) {
            setMessage("U všech vybraných položek vyplňte platné množství (větší než nula" + (selected.some(function (c) { return c.IntegerOnly; }) ? ", celé číslo" : "") + ").");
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
            c.amountText = "";
            c.amountInvalid = false;
            c.amountIsValid = false;
            // mnozstvi (scaled), u ktereho obsluha potvrdila, ze cast vstupni sarze zustane nezpracovana
            c.confirmedShortfallAmount = null;
            // mnozstvi (scaled), u ktereho obsluha zvolila odpis zbytku do odpadu, a duvod odpisu
            c.discardAmount = null;
            c.discardNote = "";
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
        setConfirmError("");
        openDetailKey = null;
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

    self.setAmount = function (key, text) {
        const candidate = getCandidate(key);
        if (!candidate) {
            return;
        }

        candidate.amountText = text;

        // vyplnene mnozstvi rovnou zaskrtne radek
        if (String(text || "").trim().length > 0) {
            candidate.selected = true;
        }

        recalculate();

        // potvrzeni nezpracovaneho zbytku i odpis do odpadu plati jen pro mnozstvi, u ktereho byly zvoleny
        if (candidate.confirmedShortfallAmount !== null && toScaled(candidate.amount) !== candidate.confirmedShortfallAmount) {
            candidate.confirmedShortfallAmount = null;
        }

        if (candidate.discardAmount !== null && toScaled(candidate.amount) !== candidate.discardAmount) {
            candidate.discardAmount = null;
            candidate.discardNote = "";
        }
    };

    function updateConfirmButton() {
        self.confirmDisabled = self.isProcessing || self.confirmCountdown > 0 || self.unresolvedCount > 0;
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

    // stav radku v potvrzovacim dialogu: ok / over (vic nez dostupne) / under (min nez dostupne)
    // / confirmed (mene, potvrzeno) / discard (mene, zbytek do odpadu)
    const getAmountStatus = function (c) {
        const amount = toScaled(c.amount);
        const available = toScaled(c.ProducibleAmount);

        if (amount === available) {
            return "ok";
        }

        if (amount > available) {
            return "over";
        }

        if (c.discardAmount === amount) {
            return "discard";
        }

        return c.confirmedShortfallAmount === amount ? "confirmed" : "under";
    };

    const isNoteValid = function (note) {
        return (!discardRequiresNote) || String(note || "").trim().length >= minNoteLength;
    };

    const buildConfirmRows = function () {
        const selected = getSelected();
        let unresolved = 0;

        self.confirmRows = selected
            .map(function (c) {
                const status = getAmountStatus(c);
                const unit = " " + c.UnitSymbol;
                const amountText = formatAmount(c.amount) + unit;
                const availableText = formatAmount(c.ProducibleAmount) + unit;
                const remainderText = formatAmount((toScaled(c.ProducibleAmount) - toScaled(c.amount)) / AMOUNT_SCALE) + unit;

                if (status === "over" || status === "under") {
                    unresolved++;
                }

                const isShortfall = status === "under" || status === "confirmed" || status === "discard";

                let detailHeadline = "";
                if (status === "over") {
                    detailHeadline = "Zadáno " + amountText + ", ve vstupní šarži je ale jen " + availableText + ".";
                } else if (isShortfall) {
                    detailHeadline = "Zadáno " + amountText + " z dostupných " + availableText + ". Co se zbytkem " + remainderText + "?";
                }


                return {
                    Key: c.Key,
                    TargetMaterialName: c.TargetMaterialName,
                    BatchNumber: c.BatchNumber,
                    amountText: amountText,
                    statusClass: "bpStatus_" + status,
                    isOk: status === "ok",
                    isOver: status === "over",
                    isUnder: status === "under",
                    isConfirmed: status === "confirmed",
                    isDiscard: status === "discard",
                    detailOpen: openDetailKey === c.Key && status !== "ok",
                    detailHeadline: detailHeadline,
                    changeAmountText: "Změnit množství na " + availableText,
                    showShortfallOptions: isShortfall,
                    keepChosen: status === "confirmed",
                    keepButtonText: (status === "confirmed" ? "✓ " : "") + "Ponechat " + remainderText + " nezpracovaných",
                    showDiscard: self.canDiscard && isShortfall,
                    discardChosen: status === "discard",
                    discardButtonText: (status === "discard" ? "✓ " : "") + "Odepsat " + remainderText + " do odpadu…",
                    discardReasonText: status === "discard" ? ("Důvod odpisu: " + c.discardNote) : "",
                    discardTitle: status === "discard" ? ("Zbytek bude odepsán do odpadu. Důvod: " + c.discardNote) : ""
                };
            })
            .sort(function (a, b) {
                return a.TargetMaterialName.localeCompare(b.TargetMaterialName, "cs")
                    || a.BatchNumber.localeCompare(b.BatchNumber, "cs", { numeric: true });
            });

        self.unresolvedCount = unresolved;
        self.hasUnresolved = unresolved > 0;
        self.unresolvedText = unresolved > 0
            ? ("Před spuštěním výroby vyřešte označené řádky (" + unresolved + ") – klikněte na červený nebo oranžový symbol.")
            : "";

        updateConfirmButton();
    };

    self.openConfirm = function () {
        recalculate();

        if (!self.canStart) {
            return;
        }

        const selected = getSelected();

        openDetailKey = null;
        buildConfirmRows();

        self.confirmUnit = selected[0].UnitSymbol;
        self.confirmRecipeName = self.selectedRecipeName;
        setConfirmError("");
        self.confirmOpen = true;

        startConfirmCountdown();
    };

    self.closeConfirm = function () {
        if (self.isProcessing) {
            return;
        }

        stopConfirmCountdown();
        openDetailKey = null;
        closeDiscardDialog();
        self.confirmOpen = false;
        self.confirmRows = [];
        self.unresolvedCount = 0;
        self.hasUnresolved = false;
    };

    // otevre / zavre vysvetleni a moznosti u radku
    self.toggleRowDetail = function (key) {
        openDetailKey = (openDetailKey === key) ? null : key;
        buildConfirmRows();
    };

    self.changeToAvailable = function (key) {
        const candidate = getCandidate(key);
        if (!candidate) {
            return;
        }

        candidate.amountText = formatAmount(candidate.ProducibleAmount);
        candidate.confirmedShortfallAmount = null;
        recalculate();

        openDetailKey = null;
        buildConfirmRows();
    };

    self.confirmShortfall = function (key) {
        const candidate = getCandidate(key);
        if (!candidate) {
            return;
        }

        candidate.confirmedShortfallAmount = toScaled(candidate.amount);
        candidate.discardAmount = null;
        candidate.discardNote = "";

        openDetailKey = null;
        buildConfirmRows();
    };

    const updateDiscardDialog = function () {
        self.discardDialogDisabled = !isNoteValid(self.discardDialogNote);
    };

    const closeDiscardDialog = function () {
        discardDialogKey = null;
        self.discardDialogOpen = false;
    };

    // otevre okno pro zadani duvodu odpisu zbytku do odpadu
    self.openDiscardDialog = function (key) {
        const candidate = getCandidate(key);
        if (!candidate || !self.canDiscard) {
            return;
        }

        const remainderText = formatAmount((toScaled(candidate.ProducibleAmount) - toScaled(candidate.amount)) / AMOUNT_SCALE) + " " + candidate.UnitSymbol;

        discardDialogKey = key;
        self.discardDialogInfo = "Šarže " + candidate.BatchNumber + " – " + candidate.TargetMaterialName
            + ": vyrábí se " + formatAmount(candidate.amount) + " " + candidate.UnitSymbol
            + ", zbytek " + remainderText + " vstupní šarže se před výrobou odepíše do odpadu.";
        self.discardDialogNote = (getAmountStatus(candidate) === "discard" ? candidate.discardNote : "") || lastDiscardNote;
        self.discardDialogPlaceholder = discardRequiresNote
            ? ("Napište důvod odpisu (alespoň " + minNoteLength + " znaků)")
            : "Napište důvod odpisu";
        updateDiscardDialog();
        self.discardDialogOpen = true;
    };

    self.setDiscardDialogNote = function (note) {
        self.discardDialogNote = note || "";
        updateDiscardDialog();
    };

    self.cancelDiscardDialog = function () {
        closeDiscardDialog();
    };

    // zbytek zdrojove sarze se pred vyrobou odepise do odpadu
    self.confirmDiscardDialog = function () {
        const candidate = getCandidate(discardDialogKey);
        if (!candidate) {
            closeDiscardDialog();
            return;
        }

        const note = String(self.discardDialogNote || "").trim();
        if (!isNoteValid(note)) {
            return;
        }

        candidate.discardAmount = toScaled(candidate.amount);
        candidate.discardNote = note;
        candidate.confirmedShortfallAmount = null;
        lastDiscardNote = note;

        closeDiscardDialog();
        openDetailKey = null;
        buildConfirmRows();
    };


    const setConfirmError = function (message) {
        self.confirmError = message || "";
        self.hasConfirmError = self.confirmError.length > 0;
    };

    self.startProduction = function () {

        if (self.isProcessing || self.confirmCountdown > 0) {
            return;
        }

        recalculate();
        if (!self.canStart) {
            setConfirmError(self.validationMessage || "Výrobu nelze spustit");
            return;
        }

        buildConfirmRows();
        if (self.unresolvedCount > 0) {
            return;
        }

        const selected = getSelected();

        let scaledTotal = 0;
        for (let c of selected) {
            scaledTotal += toScaled(c.amount);
        }

        setConfirmError("");
        clearMessages();

        const request = {
            "RecipeName": self.selectedRecipeName,
            "Items": selected.map(function (c) {
                return {
                    "RecipeId": c.RecipeId,
                    "SourceMaterialId": c.SourceMaterialId,
                    "BatchNumber": c.BatchNumber,
                    "Amount": c.amount,
                    "RemainderConfirmed": getAmountStatus(c) === "confirmed",
                    "DiscardRemainder": getAmountStatus(c) === "discard",
                    "DiscardNote": getAmountStatus(c) === "discard" ? c.discardNote : null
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
                const discardCount = request.Items.filter(function (i) { return i.DiscardRemainder; }).length;
                const unit = self.confirmUnit;

                self.isProcessing = false;
                self.resetForm();

                alert("Hromadná výroba byla dokončena.\n\n"
                    + "Vyrobeno šarží: " + batchCount + "\n"
                    + "Celkem: " + formatAmount(scaledTotal / AMOUNT_SCALE) + " " + unit
                    + (discardCount > 0 ? ("\nZbytek odepsán do odpadu u šarží: " + discardCount) : ""));

                showTodaysBatches();
            });
    };

    loadSortPreference();
    updateSortIndicators();

    const loadDiscardOptions = function () {
        lt.api("/bulkProduction/getDiscardOptions").get(function (options) {
            self.canDiscard = !!(options && options.IsAvailable);
            discardRequiresNote = !options || options.RequiresNote !== false;
            minNoteLength = (options && options.MinNoteLength) || minNoteLength;
            lt.notify();
        });
    };

    setTimeout(self.loadRecipeNames, 0);
    setTimeout(loadDiscardOptions, 0);
};

app.bulkProduction.vm = app.bulkProduction.vm || new app.bulkProduction.VM();
