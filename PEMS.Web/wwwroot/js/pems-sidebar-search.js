// PEMS sidebar menu search. Adds a search box to the top of #pemsSidebar (both the static and the data-driven sidebar share that id and the
// .nav-section-title / .collapse / .nav-link structure) and filters the existing items in the browser: sections with a match are expanded, everything else is
// hidden, and clearing the box restores exactly the expanded/collapsed state the user had. The markup of the sidebar is not touched.
(function () {
    "use strict";

    var Dom = window.PemsDom, normalize = Dom.normalize;

    var HIDDEN = "pems-sb-hidden";

    // q must already be normalised. Spaces are ignored on both sides: Persian compounds are written both as
    // "ابزار دقیق" and "ابزاردقیق", and a user should find the item either way.
    function containsQuery(label, q) {
        var needle = q.replace(/ /g, "");
        return needle !== "" && normalize(label).replace(/ /g, "").indexOf(needle) !== -1;
    }

    // ---- the entries: { title, body } for a section with its links below it, { link } for a link beside the sections

    function entriesOf(nav) {
        return Array.prototype.map.call(nav.children, function (el) {
            var body = el.nextElementSibling;
            if (el.classList.contains("nav-section-title")) return { title: el, body: body && body.classList.contains("collapse") ? body : null };
            return el.classList.contains("nav-link") ? { link: el } : null;
        }).filter(Boolean);
    }

    function label(el) { return (el.querySelector(".nav-label") || el).textContent; }

    function showEntry(el, on) { el.classList.toggle(HIDDEN, !on); }

    function expand(section, on) {
        if (!section.body) return;
        section.body.classList.toggle("show", on);
        section.title.setAttribute("aria-expanded", on ? "true" : "false");
        var chevron = section.title.querySelector(".nav-section-chevron");
        if (chevron) chevron.classList.toggle("rotated", on);
    }

    /** Shows a link that matches, or that stands under a title that does; gives how many are shown (1 or 0). */
    function filterLink(link, q, all) {
        var on = all || containsQuery(label(link), q);
        showEntry(link, on);
        return on ? 1 : 0;
    }

    /** A sub-heading is shown only while at least one item below it (up to the next sub-heading) is shown. */
    function filterSubheadings(body) {
        var head = null;
        Array.prototype.forEach.call(body.children, function (c) {
            if (c.classList.contains("nav-subheading")) { head = c; showEntry(head, false); }
            else if (head && c.matches("a.nav-link:not(." + HIDDEN + ")")) showEntry(head, true);
        });
    }

    function filterSection(section, q) {
        var all = containsQuery(section.title.textContent, q), shown = 0;
        if (section.body) {
            section.body.querySelectorAll("a.nav-link").forEach(function (link) { shown += filterLink(link, q, all); });
            filterSubheadings(section.body);
            showEntry(section.body, all || shown > 0);
        }
        showEntry(section.title, all || shown > 0);
        if (all || shown > 0) expand(section, true);
        return shown;
    }

    function initSearch(doc, cfg) {
        var nav = doc.getElementById("pemsSidebar");
        if (!nav || nav.querySelector(".pems-sb-search")) return null;
        var box = Dom.tpl("sb-search", null, doc), input = box.querySelector("input"), status = Dom.tpl("sb-status", null, doc);
        var saved = null, timer = null;   // saved: which sections were expanded before the first keystroke
        input.placeholder = cfg.placeholder || "";
        input.setAttribute("aria-label", cfg.placeholder || "Search menu");
        nav.insertBefore(box, nav.firstChild);
        nav.insertBefore(status, box.nextElementSibling);

        function restore() {
            nav.querySelectorAll("." + HIDDEN).forEach(function (el) { showEntry(el, true); });
            (saved || []).forEach(function (s) { expand(s.section, s.shown); });
            saved = null;
            status.textContent = "";
            return 0;
        }

        function filterMenu(raw) {
            var q = normalize(raw), entries = entriesOf(nav);
            if (!q) return restore();
            saved = saved || entries.filter(function (e) { return e.body; })
                .map(function (e) { return { section: e, shown: e.body.classList.contains("show") }; });
            var total = entries.reduce(function (n, e) { return n + (e.link ? filterLink(e.link, q, false) : filterSection(e, q)); }, 0);
            status.textContent = total > 0 ? Dom.fmt(cfg.results, total) : (cfg.empty || "");
            return total;
        }

        input.addEventListener("input", function () {
            clearTimeout(timer);
            timer = setTimeout(function () { filterMenu(input.value); }, 80);
        });
        input.addEventListener("keydown", function (e) {
            var first = nav.querySelector("a.nav-link:not(." + HIDDEN + ")");
            if (e.key === "Escape") { input.value = ""; filterMenu(""); }
            if (!first || (e.key !== "ArrowDown" && !(e.key === "Enter" && input.value.trim()))) return;
            e.preventDefault();
            if (e.key === "Enter") first.click(); else first.focus();
        });
        return { input: input, status: status, filter: filterMenu };
    }

    // the script is loaded at the end of <body>, so the sidebar already exists; its texts are the data-* attributes of the script tag
    initSearch(document, document.currentScript.dataset);

    window.PemsSidebarSearch = { normalize: normalize, matches: containsQuery, init: initSearch };
})();
