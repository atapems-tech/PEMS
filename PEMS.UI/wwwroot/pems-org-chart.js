// Registered pems-org-chart component. Both team trees and flat row sources use the vendored d3-org-chart runtime.
(function () {
    "use strict";
    var root = document.getElementById("pemsOrgChartRoot");
    if (!root) return;
    var E = function (id) { return document.getElementById(id); };
    var Tpl = window.PemsTemplate, canvas = E("orgChartCanvas"), viewport = E("orgChartViewport");
    var loading = E("orgChartLoading"), error = E("orgChartError"), empty = E("orgChartEmpty");
    var errorText = E("orgChartErrorText"), emptyText = E("orgChartEmptyText"), detailPanel = E("orgChartDetailContent"), noSelection = E("orgChartNoSelection");
    var presentation = parse(root.getAttribute("data-presentation"), {}), rows = parse(root.getAttribute("data-rows"), null);
    var chart, nodes = [], byId = {}, compact = presentation.compact !== false, rawTree = [], rawRows = [], filterMode = "all", disciplineOptions = [];
    var Logic = window.PemsOrgChartLogic;
    var detailsUrl = root.getAttribute("data-details-url-template"), vacant = root.getAttribute("data-vacant-text"), viewDetails = root.getAttribute("data-view-details-text");

    function parse(value, fallback) { try { return JSON.parse(value || ""); } catch (_) { return fallback; } }
    function text(value) { return value === null || value === undefined ? "" : String(value); }
    function field(row, name) {
        if (!row || !name) return "";
        if (row[name] !== undefined && row[name] !== null) return text(row[name]);
        var wanted = name.toLowerCase(), keys = Object.keys(row);
        for (var i = 0; i < keys.length; i++) if (keys[i].toLowerCase() === wanted) return text(row[keys[i]]);
        return "";
    }
    function state(name) {
        loading.hidden = name !== "loading"; error.hidden = name !== "error"; empty.hidden = name !== "empty"; viewport.hidden = name !== "ready";
    }
    function template(name, values) { return Tpl.fill(Tpl.clone(name), values || {}); }
    function add(node) { byId[node.id] = node; nodes.push(node); }
    function virtualRoot() { return { id: "__pems_org_root__", parentId: null, title: "Organization", kind: "Group", virtual: true }; }

    // The existing nested maintenance data is flattened, not changed; d3 owns layout, paging and zoom.
    function flattenTeam(tree) {
        var top = virtualRoot(); add(top);
        function group(g, parent) {
            var node = { id: "group-" + g.maintenanceGroupId, parentId: parent, title: text(g.name), subtitle: text(g.code), badge: text(g.disciplineName), kind: "Group", raw: g };
            add(node); (g.children || []).forEach(function (x) { group(x, node.id); }); (g.teams || []).forEach(function (x) { team(x, node.id); });
        }
        function team(t, parent) {
            var node = { id: "team-" + t.teamId, parentId: parent, title: text(t.name), subtitle: text(t.supervisorName), badge: text(t.positionCount || 0) + " " + root.getAttribute("data-positions-text"), kind: text(t.nodeKind || "Team"), raw: t };
            add(node); (t.children || []).forEach(function (x) { team(x, node.id); }); (t.positions || []).forEach(function (x, index) { position(x, node.id, index); });
        }
        function position(p, parent, index) {
            add({ id: "position-" + parent + "-" + index, parentId: parent, title: text(p.title), subtitle: p.isVacant ? "" : text(p.currentAssignment && p.currentAssignment.employeeName), badge: p.isVacant ? vacant : "", kind: p.isVacant ? "Position-Vacant" : "Position-Occupied", raw: p });
        }
        (tree || []).forEach(function (g) { group(g, top.id); });
    }
    // Missing parents and cycles are safely anchored at the virtual root.
    function flattenRows(items) {
        var top = virtualRoot(); add(top); var index = {}, parent = {}, ids = {};
        (items || []).forEach(function (row, i) { var key = field(row, rows.id) || "row-" + i; if (!ids[key]) { ids[key] = true; index[key] = row; parent[key] = field(row, rows.parent); } });
        Object.keys(index).forEach(function (key) {
            var seen = {}, p = parent[key];
            while (p && index[p] && !seen[p]) { seen[p] = true; p = parent[p]; }
            var valid = parent[key] && index[parent[key]] && parent[key] !== key && !seen[key], sub = rows.subtitle ? field(index[key], rows.subtitle) : "";
            add({ id: key, parentId: valid ? parent[key] : top.id, title: field(index[key], rows.title), subtitle: sub, badge: rows.badge ? field(index[key], rows.badge) : "", kind: rows.kind || (rows.subtitle ? (sub ? "Position-Occupied" : "Position-Vacant") : "Team"), raw: index[key], rowId: key });
        });
    }
    // d3 requires an HTML string, so the registered template is cloned and serialised; no handwritten node markup.
    function nodeHtml(d) {
        var n = d.data || d, el = template("org-node", { root: { attrs: { "data-kind": n.kind || "Team" } }, icon: { addClass: n.kind === "Position-Vacant" ? "bi-person-dash" : "bi-diagram-3" }, kind: n.kind || "", name: n.title || "" });
        var meta = el.querySelector("[data-slot=meta]");
        if (n.subtitle) meta.appendChild(template("org-occupant", { name: n.subtitle }));
        else if (n.kind === "Position-Vacant") meta.appendChild(template("org-badge-vacant", { icon: { addClass: "bi-person-dash" }, text: n.badge || vacant }));
        else if (n.badge) meta.textContent = n.badge;
        return el.outerHTML;
    }
    function buttonHtml(o) {
        var el = template("org-toggle", {}), icon = el.querySelector("i");
        if (icon) icon.className = "bi " + (o.node && o.node.children ? "bi-dash" : "bi-plus");
        return el.outerHTML;
    }
    function draw() {
        if (!nodes.length) { emptyText.textContent = root.getAttribute("data-empty-text"); state("empty"); return; }
        state("ready"); canvas.replaceChildren();
        chart = new d3.OrgChart()
            .container(canvas).data(nodes).nodeId(function (d) { return d.id; }).parentNodeId(function (d) { return d.parentId; })
            .svgHeight(canvas.clientHeight || 520).nodeWidth(function () { return presentation.nodeWidth || 230; }).nodeHeight(function () { return presentation.nodeHeight || 118; })
            .duration(presentation.duration || 350).layout(presentation.layout || "top").compact(compact).pagingStep(function () { return presentation.pagingStep || 5; })
            .initialExpandLevel(presentation.initialExpandLevel || 2).connections((presentation.connections || []).map(function (c) { return { from: c.from, to: c.to, label: c.label || "" }; }))
            .nodeContent(nodeHtml).buttonContent(buttonHtml).onNodeClick(function (d) { select((d.data || d).id); }).render();
        chart.fit();
    }
    function updateSummary(tree) { if (Logic) showSummary(Logic.summarize(tree)); }
    function showSummary(totals) {
        var summary = E("orgChartSummary");
        if (!summary) return;
        E("orgChartStatTotal").textContent = totals.total;
        E("orgChartStatFilled").textContent = totals.filled;
        E("orgChartStatVacant").textContent = totals.vacant;
        E("orgChartStatOccupancy").textContent = totals.occupancyPercent + "%";
        E("orgChartFilterFilled").textContent = totals.filled;
        E("orgChartFilterVacant").textContent = totals.vacant;
        E("orgChartProgressFilled").style.width = totals.occupancyPercent + "%";
        E("orgChartProgressVacant").style.width = (100 - totals.occupancyPercent) + "%";
        summary.hidden = false;
    }
    function redrawTeam() {
        nodes = []; byId = {};
        flattenTeam(Logic ? Logic.filterTree(rawTree, filterMode) : rawTree);
        draw();
    }
    // SCRUM-1299 (E2 IB8a): rows mode, when the inputs name them, narrows the loaded rows by the filter field (the discipline-style filter, its choices taken
    // from the rows) and by the vacancy buttons, and shows the summary of the rows the filter keeps, as the team tree does with its disciplineId tree.
    function fillRowChoices() {
        var choice = E("orgChartDisciplineFilter"); if (!rows.filter || !choice) return;
        var selected = choice.value; disciplineOptions = Logic.rowOptions(rawRows, rows.filter);
        Array.prototype.slice.call(choice.options, 1).forEach(function (option) { option.remove(); });
        disciplineOptions.forEach(function (option) { choice.appendChild(new Option(option.text, option.value)); });
        choice.value = disciplineOptions.some(function (option) { return option.value === selected; }) ? selected : "";
    }
    function redrawRows() {
        nodes = []; byId = {};
        if (!Logic) { flattenRows(rawRows); draw(); return; }
        var choice = E("orgChartDisciplineFilter"), list = rows.filter && choice && choice.value ? Logic.filterRowsByField(rawRows, rows, rows.filter, choice.value) : rawRows;
        if (rows.summary) { showSummary(Logic.summarizeRows(list, rows, rows.summary)); list = Logic.filterRowsByVacancy(list, rows, rows.summary, filterMode); }
        if (rawRows.length && !list.length) { emptyText.textContent = root.getAttribute("data-filter-empty-text"); state("empty"); return; }
        flattenRows(list); draw();
    }
    function select(nodeId) {
        var n = byId[nodeId]; if (!n || n.virtual) return;
        noSelection.hidden = true; detailPanel.hidden = false;
        var link = rows && rows.itemUrl ? rows.itemUrl.split("{id}").join(encodeURIComponent(n.rowId || nodeId)) : (n.raw && n.raw.teamId ? detailsUrl + "?teamId=" + encodeURIComponent(n.raw.teamId) : null);
        var fragment = Tpl.fill(Tpl.fragment("org-detail"), { title: n.title, sub: [n.subtitle || (n.kind === "Position-Vacant" ? vacant : ""), n.badge].filter(Boolean).join(" · ") });
        if (link) fragment.appendChild(Tpl.fill(Tpl.clone("org-detail-link"), { link: { attrs: { href: link } }, label: viewDetails }));
        detailPanel.replaceChildren(fragment);
        chart.clearHighlighting().setHighlighted(nodeId).render().setCentered(nodeId).render();
    }
    function bind(id, action) { var el = E(id); if (el) el.addEventListener("click", action); }
    function search(value) {
        if (!chart) return; var q = text(value).trim().toLowerCase(); chart.clearHighlighting();
        if (!q) { chart.render(); return; }
        var hit = nodes.find(function (n) { return !n.virtual && [n.title, n.subtitle, n.badge, n.kind].join(" ").toLowerCase().indexOf(q) >= 0; });
        if (hit) select(hit.id); else chart.render();
    }
    function wire() {
        bind("orgChartFit", function () { chart && chart.fit(); }); bind("orgChartZoomIn", function () { chart && chart.zoomIn(); }); bind("orgChartZoomOut", function () { chart && chart.zoomOut(); });
        bind("orgChartExpandAll", function () { if (chart) { chart.expandAll().render(); chart.fit(); } });
        bind("orgChartCollapseAll", function () { if (chart) { chart.collapseAll().setExpanded("__pems_org_root__", true).render(); chart.fit(); } });
        bind("orgChartFullscreen", function () { chart && chart.fullscreen(E("orgChartViewport")); });
        bind("orgChartExportImage", function () { if (chart) chart.imageName(presentation.imageName || "organization-chart").exportImg({ full: true }); });
        bind("orgChartExportSvg", function () { if (chart) chart.imageName(presentation.imageName || "organization-chart").exportSvg(); });
        bind("orgChartCompact", function (e) { compact = !compact; e.currentTarget.setAttribute("aria-pressed", String(compact)); if (chart) chart.compact(compact).render().fit(); });
        var layout = E("orgChartLayout"); if (layout) layout.addEventListener("change", function () { if (chart) chart.layout(layout.value).render().fit(); });
        var input = E("orgChartSearch"); if (input) input.addEventListener("input", function () { search(input.value); });
        var discipline = E("orgChartDisciplineFilter");
        if (discipline) discipline.addEventListener("change", function () { if (rows) redrawRows(); else load(); });
        var disciplineSearch = E("orgChartDisciplineSearch");
        if (disciplineSearch && Logic) disciplineSearch.addEventListener("input", function () {
            var selected = E("orgChartDisciplineFilter").value, available = Logic.filterOptions(disciplineOptions, disciplineSearch.value, selected), select = E("orgChartDisciplineFilter");
            Array.prototype.slice.call(select.options, 1).forEach(function (option) { option.remove(); });
            available.forEach(function (option) { select.appendChild(new Option(option.text, option.value)); });
        });
        Array.prototype.slice.call(document.querySelectorAll("#orgChartVacancyFilter [data-filter]")).forEach(function (button) {
            button.addEventListener("click", function () {
                filterMode = button.getAttribute("data-filter");
                Array.prototype.slice.call(document.querySelectorAll("#orgChartVacancyFilter [data-filter]")).forEach(function (item) { item.classList.toggle("active", item === button); item.setAttribute("aria-pressed", String(item === button)); });
                if (rows) redrawRows(); else redrawTeam();
            });
        });
        var retry = E("orgChartRetry"); if (retry) retry.addEventListener("click", load);
    }
    function load() {
        state("loading"); nodes = []; byId = {};
        var url = root.getAttribute(rows ? "data-rows-url" : "data-tree-url");
        if (!url) { emptyText.textContent = root.getAttribute("data-empty-text"); state("empty"); return; }
        if (rows) url += (url.indexOf("?") >= 0 ? "&" : "?") + "page=1&pageSize=500";
        else { var discipline = E("orgChartDisciplineFilter"); if (discipline && discipline.value) url += (url.indexOf("?") >= 0 ? "&" : "?") + "disciplineId=" + encodeURIComponent(discipline.value); }
        fetch(url, { credentials: "same-origin", headers: { Accept: "application/json" } })
            .then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.json(); })
            .then(function (data) {
                if (rows) { rawRows = Array.isArray(data) ? data : (data.items || []); if (Logic) fillRowChoices(); redrawRows(); return; }
                rawTree = Array.isArray(data) ? data : (data.items || []); updateSummary(rawTree); flattenTeam(Logic ? Logic.filterTree(rawTree, filterMode) : rawTree);
                draw();
            })
            .catch(function () { errorText.textContent = root.getAttribute("data-error-text"); state("error"); });
    }
    if (!window.d3 || !d3.OrgChart || !Tpl) { errorText.textContent = root.getAttribute("data-error-text"); state("error"); return; }
    wire();
    var disciplinesUrl = root.getAttribute("data-disciplines-url"), disciplineSelect = E("orgChartDisciplineFilter");
    if (disciplinesUrl && disciplineSelect) {
        fetch(disciplinesUrl, { credentials: "same-origin", headers: { Accept: "application/json" } })
            .then(function (r) { return r.ok ? r.json() : []; }).catch(function () { return []; })
            .then(function (items) { disciplineOptions = (items || []).map(function (item) { return { value: item.value, text: item.label }; }); disciplineOptions.forEach(function (item) { disciplineSelect.appendChild(new Option(item.text, item.value)); }); load(); });
    } else load();
})();
