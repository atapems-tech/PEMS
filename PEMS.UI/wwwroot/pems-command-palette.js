// PEMS command palette. Ctrl+K / Cmd+K (or a click in the top-bar search box) opens one dialog that finds:
//   - menus: read from the rendered sidebar (#pemsSidebar), which the server has already filtered by permission;
//   - actions: GET data-actions-url, each action already checked by the server against the rule of its page;
//   - records: GET data-search-url?q=, only modules whose access rule the user passes, each with its row scope.
// Nothing here decides access: the browser only shows what the server returned or rendered for this user.
// Texts come from data-* attributes of the <script> tag (both resx files). Offline: no library, no external call.
(function () {
    "use strict";

    var Dom = window.PemsDom, normalize = Dom.normalize;

    var MAX_MENUS = 8, MAX_ACTIONS = 6, MIN_RECORD_CHARS = 2, DEBOUNCE_MS = 220;

    // Every word of the query must appear in the text (spaces inside Persian compounds are ignored).
    function hasEveryWord(text, query) {
        var hay = normalize(text).replace(/ /g, "");
        var words = normalize(query).split(" ").filter(Boolean);
        return words.length > 0 && words.every(function (w) { return hay.indexOf(w) !== -1; });
    }

    // Items whose label (or section) matches, label-start matches first; an empty query keeps the first `max`.
    function filterLocal(items, query, max) {
        var q = normalize(query);
        if (!q) return items.slice(0, max);
        var hits = items.filter(function (it) { return hasEveryWord(it.label + " " + (it.sub || ""), q); });
        hits.sort(function (a, b) {
            var sa = normalize(a.label).indexOf(q) === 0 ? 0 : 1, sb = normalize(b.label).indexOf(q) === 0 ? 0 : 1;
            return sa - sb;
        });
        return hits.slice(0, max);
    }

    // Menu links of the sidebar the server rendered for this user (hidden-by-filter items included, real links only).
    function readMenus(doc) {
        var nav = doc.getElementById("pemsSidebar");
        if (!nav) return [];
        var out = [], seen = {};
        Array.prototype.forEach.call(nav.querySelectorAll("a.nav-link[href]"), function (a) {
            var href = a.getAttribute("href");
            if (!href || href === "#" || href.indexOf("javascript:") === 0 || seen[href]) return;
            var labelEl = a.querySelector(".nav-label");
            var label = (labelEl || a).textContent.replace(/\s+/g, " ").trim();
            if (!label) return;
            var section = "", node = a;
            while (node && node.parentElement !== nav) node = node.parentElement;
            for (var p = node && node.previousElementSibling; p; p = p.previousElementSibling) {
                if (p.classList.contains("nav-section-title")) { section = p.textContent.replace(/\s+/g, " ").trim(); break; }
            }
            var icon = a.querySelector("i.bi");
            seen[href] = true;
            out.push({ label: label, sub: section, url: href, icon: icon ? (icon.className.match(/bi-[\w-]+/) || ["bi-list"])[0] : "bi-list" });
        });
        return out;
    }

    // ---- one palette `p`: its elements, the lists it searches, and the state of the search

    function buildPalette(doc, cfg) {
        var t = cfg.texts || {}, uid = "pems-cp-" + Math.random().toString(36).slice(2, 8);
        var backdrop = Dom.tpl("cp-palette", { esc: "Esc", keys: t.keys || "" }, doc);   // built once, hidden until opened
        var p = {
            doc: doc, cfg: cfg, t: t, uid: uid, backdrop: backdrop, dialog: backdrop.querySelector(".pems-cp"), input: backdrop.querySelector(".pems-cp-input"),
            list: backdrop.querySelector(".pems-cp-list"), status: backdrop.querySelector(".pems-cp-status"),
            menus: null, actions: null, actionsLoading: false, records: idle(""), options: [], active: -1, moved: false,
            timer: null, controller: null, opener: null, seq: 0
        };
        p.dialog.setAttribute("aria-label", t.title || "Command palette");
        p.input.placeholder = t.placeholder || "";
        p.input.setAttribute("aria-label", t.placeholder || t.title || "Search");
        p.input.setAttribute("aria-controls", uid + "-list");
        p.list.id = uid + "-list";
        p.list.setAttribute("aria-label", t.title || "Results");
        doc.body.appendChild(backdrop);
        return p;
    }

    /** Records of a question nobody asked yet. The states: idle, loading, done, error. */
    function idle(query) { return { query: query, groups: [], state: "idle" }; }

    function loadActions(p) {
        if (p.actions || p.actionsLoading || !p.cfg.actionsUrl) return;
        p.actionsLoading = true;
        Dom.getJson(Dom.withQuery(p.cfg.actionsUrl, "returnUrl=" + encodeURIComponent(location.pathname + location.search)))
            .then(function (data) { p.actions = data.items || []; })
            .catch(function () { p.actions = []; })
            .then(function () { p.actionsLoading = false; renderPalette(p); });
    }

    function stopSearch(p) {
        clearTimeout(p.timer);
        if (p.controller) p.controller.abort();
        p.controller = null;
    }

    function searchRecords(p, q) {
        stopSearch(p);
        if (normalize(q).length < MIN_RECORD_CHARS || !p.cfg.searchUrl) { p.records = idle(q); return; }
        // while a longer question is answered, the records of its beginning stay on screen
        p.records = { query: q, groups: p.records.query && q.indexOf(p.records.query) === 0 ? p.records.groups : [], state: "loading" };
        var mine = ++p.seq;
        function showRecords(groups, state) { if (mine === p.seq) { p.records = { query: q, groups: groups, state: state }; renderPalette(p); } }
        p.timer = setTimeout(function () {
            p.controller = new AbortController();
            Dom.getJson(Dom.withQuery(p.cfg.searchUrl, "q=" + encodeURIComponent(q)), { signal: p.controller.signal })
                .then(function (data) { showRecords(data.groups || [], "done"); })
                .catch(function (e) { if (e.name !== "AbortError") showRecords([], "error"); });
        }, DEBOUNCE_MS);
    }

    // ---- rendering

    function addGroup(p, title, items, kind) {
        if (!items.length) return;
        var group = Dom.tpl("cp-group", { title: title || null }, p.doc);
        if (title) {
            var id = p.uid + "-g" + p.list.children.length;
            group.querySelector(".pems-cp-group-title").id = id;
            group.setAttribute("aria-labelledby", id);
        }
        items.forEach(function (it) {
            var a = Dom.tpl("cp-option", {
                root: { addClass: "pems-cp-" + kind, attrs: { href: it.url } },
                icon: { addClass: it.icon || "bi-arrow-right-short" }, label: it.label, sub: it.sub || null
            }, p.doc);
            a.id = p.uid + "-o" + p.options.length;
            a.addEventListener("mousemove", function () { p.moved = true; setActive(p, p.options.indexOf(a), false); });
            p.options.push(a);
            group.appendChild(a);
        });
        p.list.appendChild(group);
    }

    function messageOf(p, asked) {
        var t = p.t, records = p.records;
        if (records.state === "loading") return t.loading || "";
        if (records.state === "error") return t.error || "";
        if (asked && asked.length < MIN_RECORD_CHARS) return t.minChars || "";
        if (asked && p.options.length <= 1) return t.empty || "";
        return records.state === "done" ? Dom.fmt(t.count, records.groups.reduce(function (n, g) { return n + g.items.length; }, 0)) : "";
    }

    function hrefOf(option) { return option.getAttribute("href"); }

    function renderPalette(p) {
        if (p.backdrop.hidden) return;
        var q = p.input.value, asked = normalize(q), t = p.t;
        // keep the highlighted entry only when the user moved to it; otherwise start on the first one
        var keep = p.moved && p.options[p.active] ? hrefOf(p.options[p.active]) : null;
        p.list.textContent = "";
        p.options = [];
        p.menus = p.menus || readMenus(p.doc);
        addGroup(p, t.actions || "Actions", filterLocal(p.actions || [], q, MAX_ACTIONS), "action");
        if (asked) addGroup(p, t.menus || "Menus", filterLocal(p.menus, q, MAX_MENUS), "menu");
        p.records.groups.forEach(function (g) { addGroup(p, g.title, g.items, "record"); });
        if (asked.length >= MIN_RECORD_CHARS && p.cfg.allUrl) {
            var text = q.trim();
            addGroup(p, "", [{ label: Dom.fmt(t.showAll, text), url: p.cfg.allUrl + "?q=" + encodeURIComponent(text), icon: "bi-search" }], "all");
        }
        p.status.textContent = messageOf(p, asked);
        p.dialog.setAttribute("aria-busy", p.records.state === "loading" ? "true" : "false");
        var kept = keep ? p.options.map(hrefOf).indexOf(keep) : -1;
        setActive(p, kept >= 0 ? kept : p.options.length ? 0 : -1, false);
    }

    function setActive(p, i, scroll) {
        function markOption(option, on) { option.classList.toggle("active", on); option.setAttribute("aria-selected", on ? "true" : "false"); }
        var next = p.options[i];
        if (p.options[p.active]) markOption(p.options[p.active], false);
        p.active = i;
        if (!next) { p.input.removeAttribute("aria-activedescendant"); return; }
        markOption(next, true);
        p.input.setAttribute("aria-activedescendant", next.id);
        if (scroll !== false) next.scrollIntoView({ block: "nearest" });
    }

    // ---- open, close, and what the keys do

    function openPalette(p, initial) {
        if (p.backdrop.hidden) {
            p.opener = p.doc.activeElement;
            p.backdrop.hidden = false;
            p.doc.documentElement.classList.add("pems-cp-open");
            p.input.value = initial || "";
            p.records = idle("");
            p.menus = null;
            loadActions(p);
            searchRecords(p, p.input.value);
            renderPalette(p);
        }
        p.input.focus();
        if (initial) p.input.setSelectionRange(initial.length, initial.length); else p.input.select();   // who began to type goes on after it
    }

    function closePalette(p) {
        if (p.backdrop.hidden) return;
        p.backdrop.hidden = true;
        p.doc.documentElement.classList.remove("pems-cp-open");
        stopSearch(p);
        if (p.opener && p.opener !== p.doc.body) p.opener.focus({ preventScroll: true });
        p.opener = null;
    }

    function go(p, option, newTab) {
        if (!option) return;
        var href = hrefOf(option);
        if (newTab) { window.open(href, "_blank", "noopener"); return; }
        closePalette(p);
        location.assign(href);
    }

    function step(p, by) {
        var n = p.options.length;
        if (!n) return;
        p.moved = true;
        setActive(p, (Math.max(p.active, -1) + by + n) % n);
    }

    function onPaletteKey(p, e) {
        var jump = e.ctrlKey && p.options.length > 0, last = p.options.length - 1;
        if (e.key === "ArrowDown") step(p, 1);
        else if (e.key === "ArrowUp") step(p, -1);
        else if (e.key === "Home" && jump) setActive(p, 0);
        else if (e.key === "End" && jump) setActive(p, last);
        else if (e.key === "Enter") go(p, p.options[p.active], e.ctrlKey || e.metaKey);
        else if (e.key === "Escape") closePalette(p);
        else if (e.key !== "Tab") return;   // Tab does nothing: the input is the only tab stop of the dialog
        e.preventDefault();
    }

    function wirePalette(p) {
        p.input.addEventListener("input", function () { p.moved = false; searchRecords(p, p.input.value); renderPalette(p); });
        p.input.addEventListener("keydown", function (e) { onPaletteKey(p, e); });
        p.backdrop.addEventListener("mousedown", function (e) { if (e.target === p.backdrop) closePalette(p); });
        p.list.addEventListener("click", function (e) {
            var a = e.target.closest("a.pems-cp-option");
            if (!a || e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0) return;   // let the browser open new tabs
            e.preventDefault();
            go(p, a, false);
        });
        p.doc.addEventListener("keydown", function (e) {
            if (!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey || (e.key !== "k" && e.key !== "K" && e.code !== "KeyK")) return;
            e.preventDefault();
            if (p.backdrop.hidden) openPalette(p, ""); else closePalette(p);
        });
        // the top-bar search box opens the palette with a click, Enter or the first letter, which goes along; reached with Tab it does nothing, so Tab
        // passes it, and it can take the focus back when the palette closes. Without JavaScript it stays a normal form.
        p.doc.querySelectorAll("[data-pems-command-palette-trigger]").forEach(function (box) {
            function fromBox() { var v = box.value; box.value = ""; openPalette(p, v); }
            box.addEventListener("click", fromBox);
            box.addEventListener("input", function () { if (box.value) fromBox(); });
            box.addEventListener("keydown", function (e) { if (e.key === "Enter") { e.preventDefault(); fromBox(); } });
        });
        p.doc.querySelectorAll("[data-pems-command-palette-open]").forEach(function (btn) {
            btn.addEventListener("click", function (e) { e.preventDefault(); openPalette(p, ""); });
        });
    }

    function initPalette(doc, cfg) {
        if (doc.querySelector(".pems-cp-backdrop")) return null;
        var p = buildPalette(doc, cfg);
        wirePalette(p);
        return { open: function (initial) { openPalette(p, initial); }, close: function () { closePalette(p); }, input: p.input, list: p.list };
    }

    var ds = document.currentScript.dataset;
    Dom.ready(function () { initPalette(document, { searchUrl: ds.searchUrl, actionsUrl: ds.actionsUrl, allUrl: ds.allUrl, texts: ds }); });

    window.PemsCommandPalette = { normalize: normalize, matches: hasEveryWord, filterLocal: filterLocal, readMenus: readMenus, init: initPalette };
})();
