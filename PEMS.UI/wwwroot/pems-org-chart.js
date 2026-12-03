// PEMS Dynamic Maintenance Organization — Phase 6A: Graphical Organization Chart.
// طبق سند: فقط visualize -> select -> inspect -> navigate. بدون Drag & Drop، بدون جهش
// ساختاری از این نمودار. داده فقط از Team/OrganizationTree (JSON، خواندنی) خوانده می‌شود.
(function () {
    "use strict";

    var root = document.getElementById("pemsOrgChartRoot");
    if (!root) return;

    // SCRUM-841: the choices of the discipline filter come from the address of the component (a list of { value, label }), then the chart starts
    var disciplinesUrl = root.getAttribute("data-disciplines-url");
    var filterSelect = document.getElementById("orgChartDisciplineFilter");
    if (disciplinesUrl && filterSelect) {
        fetch(disciplinesUrl, { credentials: "same-origin", headers: { "Accept": "application/json" } })
            .then(function (r) { return r.ok ? r.json() : []; })
            .catch(function () { return []; })
            .then(function (list) {
                (list || []).forEach(function (d) { filterSelect.appendChild(new Option(d.label, d.value)); });
                start();
            });
    } else start();

    function start() {

    var treeUrl = root.getAttribute("data-tree-url");
    var detailsUrlTemplate = root.getAttribute("data-details-url-template");
    var emptyText = root.getAttribute("data-empty-text");
    var errorText = root.getAttribute("data-error-text");
    var vacantText = root.getAttribute("data-vacant-text");
    var positionsText = root.getAttribute("data-positions-text");
    var membersText = root.getAttribute("data-members-text");
    var viewDetailsText = root.getAttribute("data-view-details-text");
    var filterEmptyText = root.getAttribute("data-filter-empty-text");
    var noDisciplineText = root.getAttribute("data-no-discipline-text");
    var allDisciplinesText = root.getAttribute("data-all-disciplines-text");

    // Pure helpers (summary, vacancy filter, discipline search) live in pems-org-chart-logic.js
    var Logic = window.PemsOrgChartLogic;

    var loadingEl = document.getElementById("orgChartLoading");
    var errorEl = document.getElementById("orgChartError");
    var errorTextEl = document.getElementById("orgChartErrorText");
    var emptyEl = document.getElementById("orgChartEmpty");
    var emptyTextEl = document.getElementById("orgChartEmptyText");
    var viewportEl = document.getElementById("orgChartViewport");
    var canvasEl = document.getElementById("orgChartCanvas");
    var retryBtn = document.getElementById("orgChartRetry");
    var disciplineFilter = document.getElementById("orgChartDisciplineFilter");
    var disciplineSearch = document.getElementById("orgChartDisciplineSearch");
    var summaryEl = document.getElementById("orgChartSummary");

    // SCRUM-1016: a chart from the flat rows of a data source; the team-only staffing summary is not shown then
    var rowsUrl = root.getAttribute("data-rows-url");
    var rowsCfg = null;
    if (rowsUrl) { try { rowsCfg = JSON.parse(root.getAttribute("data-rows") || "{}"); } catch (e) { rowsCfg = null; } }
    if (!rowsCfg || !rowsCfg.title) rowsUrl = null;
    if (rowsUrl) summaryEl = null;

    var noSelectionEl = document.getElementById("orgChartNoSelection");
    var detailContentEl = document.getElementById("orgChartDetailContent");

    var rawTree = [];          // last tree from the server (unfiltered); the vacancy filter redraws from this
    var filterMode = "all";    // all | filled | vacant

    var zoom = 1;
    var MIN_ZOOM = 0.4, MAX_ZOOM = 2, ZOOM_STEP = 0.15;

    // keepSummary: the staffing summary stays visible when the chart is empty only because of the vacancy filter
    function showState(state, keepSummary) {
        loadingEl.hidden = state !== "loading";
        errorEl.hidden = state !== "error";
        emptyEl.hidden = state !== "empty";
        viewportEl.hidden = state !== "ready";
        if (summaryEl) summaryEl.hidden = !(state === "ready" || keepSummary === true);
    }

    // markup comes from the page's registered templates (script-templates component, pems-template.js), never from a string in this file
    var Tpl = window.PemsTemplate;
    function tpl(name, values) { return Tpl.fill(Tpl.clone(name), values || {}); }
    function nodeEl(kind, icon, kindText, name) {
        return tpl("org-node", { root: { attrs: { "data-kind": kind } }, icon: { addClass: icon }, kind: kindText, name: name });
    }
    function vacantBadge(icon, text) { return tpl("org-badge-vacant", { icon: icon ? { addClass: icon } : null, text: text }); }
    function metaText(text) { return tpl("org-meta-text", { text: text }); }
    // a detail panel: title, sub line, rows [term, value]; a value is text or a list of nodes / strings
    function detail(title, sub, rows, link) {
        var f = Tpl.fill(Tpl.fragment("org-detail"), { title: title, sub: sub });
        var dl = f.querySelector("dl");
        rows.forEach(function (r) {
            var row = Tpl.fill(Tpl.fragment("org-detail-row"), { term: r[0] });
            var dd = row.querySelector("dd");
            dd.replaceChildren.apply(dd, [].concat(r[1]));
            dl.appendChild(row);
        });
        if (link) f.appendChild(Tpl.fill(Tpl.clone("org-detail-link"), { link: { attrs: { href: link.href } }, label: link.label }));
        return f;
    }

    // ---- Node kind → icon/label (kind comes verbatim from Team.NodeKind; never inferred from name) ----
    function teamKindIcon(nodeKind) {
        switch (nodeKind) {
            case "Shift": return "bi-clock-history";
            case "SubTeam": return "bi-diagram-2";
            case "Unit": return "bi-hdd-network";
            default: return "bi-people-fill";
        }
    }

    function buildGroupNode(group) {
        var li = tpl("org-item");
        var hasChildren = (group.children && group.children.length) || (group.teams && group.teams.length);

        li.appendChild(buildToggle(hasChildren));

        var node = nodeEl("Group", "bi-diagram-3", groupKindLabel(group), group.name);
        if (!group.isActive) node.setAttribute("data-inactive", "true");
        node.querySelector("[data-slot=meta]").textContent = (group.code == null ? "" : group.code) + (group.disciplineName ? " · " + group.disciplineName : "");

        node.addEventListener("click", function () { selectGroup(group, node); });
        node.addEventListener("keydown", onNodeKeydown);
        li.appendChild(node);

        if (hasChildren) {
            var ul = tpl("org-group-list");
            (group.children || []).forEach(function (child) { ul.appendChild(buildGroupNode(child)); });
            (group.teams || []).forEach(function (team) { ul.appendChild(buildTeamNode(team)); });
            li.appendChild(ul);
        } else {
            li.classList.add("pems-org-leaf");
        }

        return li;
    }

    function groupKindLabel(group) {
        // طبق بند ۳ سند: تمایز بصری Group/Sub-Group - بدون فیلد جداگانه‌ی سرور، از وجود
        // ParentMaintenanceGroupId استفاده می‌شود (خودِ ساختار داده، نه حدس از روی نام).
        return group.parentMaintenanceGroupId ? "Sub-Group" : "Maintenance Group";
    }

    function buildTeamNode(team) {
        var li = tpl("org-item");
        var hasChildren = (team.children && team.children.length) || (team.positions && team.positions.length);

        li.appendChild(buildToggle(hasChildren));

        var node = nodeEl(team.nodeKind || "Team", teamKindIcon(team.nodeKind), team.nodeKind || "Team", team.name);
        if (!team.isActive) node.setAttribute("data-inactive", "true");
        var meta = node.querySelector("[data-slot=meta]");
        meta.appendChild(metaText(membersText + ": " + (team.memberCount || 0)));
        meta.appendChild(metaText(positionsText + ": " + (team.positionCount || 0)));
        if (team.vacantPositionCount > 0) meta.appendChild(vacantBadge("bi-exclamation-circle", String(team.vacantPositionCount)));

        node.addEventListener("click", function () { selectTeam(team, node); });
        node.addEventListener("keydown", onNodeKeydown);
        li.appendChild(node);

        if (hasChildren) {
            var ul = tpl("org-group-list");
            (team.children || []).forEach(function (child) { ul.appendChild(buildTeamNode(child)); });
            (team.positions || []).forEach(function (position) { ul.appendChild(buildPositionNode(position)); });
            li.appendChild(ul);
        } else {
            li.classList.add("pems-org-leaf");
        }

        return li;
    }

    function buildPositionNode(position) {
        var li = tpl("org-item");
        li.classList.add("pems-org-leaf");

        var node = nodeEl(position.isVacant ? "Position-Vacant" : "Position-Occupied", "bi-person-badge", "Position", position.title);
        if (!position.isActive) node.setAttribute("data-inactive", "true");
        node.querySelector("[data-slot=meta]").appendChild(position.isVacant
            ? vacantBadge("bi-person-dash", vacantText)
            : tpl("org-occupant", { name: position.currentAssignment.employeeName }));

        node.addEventListener("click", function () { selectPosition(position, node); });
        node.addEventListener("keydown", onNodeKeydown);
        li.appendChild(node);
        return li;
    }

    // ---- SCRUM-1016: nodes from rows (id, parent, title, subtitle, badge) ----
    function field(row, name) {
        if (!row || !name) return "";
        var v = row[name];
        if (v === undefined) {
            var lower = String(name).toLowerCase();
            for (var k in row) if (Object.prototype.hasOwnProperty.call(row, k) && k.toLowerCase() === lower) { v = row[k]; break; }
        }
        return v === null || v === undefined ? "" : String(v);
    }

    // the rows as a forest: a row whose parent is empty, unknown or itself is a root; a cycle is broken at its first row
    function rowsForest(items) {
        var byId = {}, roots = [], seen = {};
        items.forEach(function (row) { var id = field(row, rowsCfg.id); if (id !== "" && !byId[id]) byId[id] = { id: id, row: row, children: [], parent: null }; });
        items.forEach(function (row) {
            var n = byId[field(row, rowsCfg.id)];
            if (!n || n.row !== row) return;
            var p = byId[field(row, rowsCfg.parent)];
            if (p && p !== n) { p.children.push(n); n.parent = p; } else roots.push(n);
        });
        function mark(n) { if (seen[n.id]) return; seen[n.id] = true; n.children.forEach(mark); }
        roots.forEach(mark);
        items.forEach(function (row) {
            var n = byId[field(row, rowsCfg.id)];
            if (!n || n.row !== row || seen[n.id]) return;
            if (n.parent) n.parent.children = n.parent.children.filter(function (c) { return c !== n; });
            n.parent = null;
            roots.push(n);
            mark(n);
        });
        return roots;
    }

    function buildRowNode(n) {
        var li = tpl("org-item");
        var hasChildren = n.children.length > 0;
        li.appendChild(buildToggle(hasChildren));
        var title = field(n.row, rowsCfg.title), sub = rowsCfg.subtitle ? field(n.row, rowsCfg.subtitle) : "", badge = rowsCfg.badge ? field(n.row, rowsCfg.badge) : "";
        var node = nodeEl(rowsCfg.subtitle ? (sub ? "Position-Occupied" : "Position-Vacant") : "Team", "bi-person-badge", rowsCfg.kind || "", title);
        var meta = node.querySelector("[data-slot=meta]");
        if (rowsCfg.subtitle) meta.appendChild(sub ? tpl("org-occupant", { name: sub }) : vacantBadge("bi-person-dash", vacantText));
        if (badge) meta.appendChild(metaText((rowsCfg.subtitle ? " · " : "") + badge));
        node.addEventListener("click", function () { selectRow(n, node, title, sub, badge); });
        node.addEventListener("keydown", onNodeKeydown);
        li.appendChild(node);
        if (hasChildren) {
            var ul = tpl("org-group-list");
            n.children.forEach(function (child) { ul.appendChild(buildRowNode(child)); });
            li.appendChild(ul);
        } else {
            li.classList.add("pems-org-leaf");
        }
        return li;
    }

    function selectRow(n, node, title, sub, badge) {
        markSelected(node);
        var line = [rowsCfg.subtitle ? (sub || vacantText) : "", badge].filter(function (x) { return x; }).join(" · ");
        var href = rowsCfg.itemUrl ? rowsCfg.itemUrl.split("{id}").join(encodeURIComponent(n.id)) : null;
        showDetail(detail(title, line, [], href ? { href: href, label: viewDetailsText } : null));
    }

    function renderRows(items) {
        var roots = rowsForest(items || []);
        canvasEl.replaceChildren();
        resetDetail();
        if (roots.length === 0) {
            emptyTextEl.textContent = emptyText;
            showState("empty");
            return;
        }
        var ul = tpl("org-tree");
        roots.forEach(function (n) { ul.appendChild(buildRowNode(n)); });
        canvasEl.appendChild(ul);
        showState("ready");
        zoom = 1;
        applyZoom();
    }

    function buildToggle(hasChildren) {
        if (!hasChildren) return tpl("org-toggle-empty");
        var span = tpl("org-toggle"); span.setAttribute("aria-label", "Toggle");
        span.addEventListener("click", function (e) {
            e.stopPropagation();
            var li = span.closest("li");
            li.classList.toggle("pems-org-children-hidden");
            var icon = span.querySelector("i");
            icon.className = li.classList.contains("pems-org-children-hidden") ? "bi bi-plus" : "bi bi-dash";
        });
        return span;
    }

    // ---- Selection / detail panel ----

    function clearSelection() {
        var prev = canvasEl.querySelector(".pems-org-node-selected");
        if (prev) prev.classList.remove("pems-org-node-selected");
    }

    function markSelected(node) {
        clearSelection();
        node.classList.add("pems-org-node-selected");
        node.focus();
    }

    function showDetail(content) {
        noSelectionEl.hidden = true;
        detailContentEl.hidden = false;
        detailContentEl.replaceChildren(content);
    }

    function selectGroup(group, node) {
        markSelected(node);
        showDetail(detail(group.name, groupKindLabel(group), [
            ["Code", group.code == null ? "" : String(group.code)],
            ["Discipline", group.disciplineName || "—"],
            ["Status", group.isActive ? "Active" : "Inactive"],
            ["Sub-groups", String((group.children || []).length)],
            ["Teams", String((group.teams || []).length)]
        ]));
    }

    function selectTeam(team, node) {
        markSelected(node);
        // طبق «PEMS Dynamic Maintenance Organization — Phase 6B» بند ۳: بعد از افزوده‌شدن
        // صفحه‌ی جزئیات واقعی (Team/TeamDetails)، این لینک به آن‌جا می‌رود، نه صرفاً
        // Highlight کردن کارت در Team/Index (که هنوز به‌عنوان راه جایگزین کار می‌کند).
        var detailsUrl = detailsUrlTemplate + "?teamId=" + encodeURIComponent(team.teamId);
        showDetail(detail(team.name, team.nodeKind || "Team", [
            ["Code", team.code == null ? "" : String(team.code)],
            ["Parent", team.parentTeamId ? ("#" + team.parentTeamId) : "—"],
            ["Status", team.isActive ? "Active" : "Inactive"],
            ["Supervisor", team.supervisorName || "—"],
            [membersText, String(team.memberCount || 0)],
            [positionsText, team.vacantPositionCount
                ? [String(team.positionCount || 0), " ", vacantBadge(null, "(" + team.vacantPositionCount + " " + vacantText + ")")]
                : String(team.positionCount || 0)],
            ["Child nodes", String((team.children || []).length)]
        ], { href: detailsUrl, label: viewDetailsText }));
    }

    function selectPosition(position, node) {
        markSelected(node);
        var occupantRows = position.isVacant
            ? [["Occupant", vacantBadge(null, vacantText)]]
            : [["Occupant", position.currentAssignment.employeeName],
               ["Since", new Date(position.currentAssignment.startDate).toLocaleDateString()]];

        showDetail(detail(position.title, "Position", [["Status", position.isActive ? "Active" : "Inactive"]].concat(occupantRows)));
    }

    // ---- Keyboard navigation (roving focus across visible nodes) ----

    function visibleNodes() {
        return Array.prototype.slice.call(canvasEl.querySelectorAll(".pems-org-node"))
            .filter(function (n) { return n.offsetParent !== null; });
    }

    function onNodeKeydown(e) {
        var nodes = visibleNodes();
        var idx = nodes.indexOf(e.currentTarget);
        if (idx === -1) return;

        if (e.key === "ArrowDown") { e.preventDefault(); if (nodes[idx + 1]) nodes[idx + 1].focus(); }
        else if (e.key === "ArrowUp") { e.preventDefault(); if (nodes[idx - 1]) nodes[idx - 1].focus(); }
        else if (e.key === "Enter" || e.key === " ") { e.preventDefault(); e.currentTarget.click(); }
        else if (e.key === "ArrowRight" || e.key === "ArrowLeft") {
            var li = e.currentTarget.closest("li");
            var isCollapsed = li.classList.contains("pems-org-children-hidden");
            var wantExpand = e.key === "ArrowRight";
            if (li.querySelector(":scope > ul") && isCollapsed === wantExpand) {
                var toggle = li.querySelector(":scope > .pems-org-toggle");
                if (toggle) toggle.click();
            }
        }
    }

    // ---- Expand all / collapse all ----

    document.getElementById("orgChartExpandAll").addEventListener("click", function () {
        canvasEl.querySelectorAll("li.pems-org-children-hidden").forEach(function (li) {
            li.classList.remove("pems-org-children-hidden");
            var icon = li.querySelector(":scope > .pems-org-toggle i");
            if (icon) icon.className = "bi bi-dash";
        });
    });

    document.getElementById("orgChartCollapseAll").addEventListener("click", function () {
        canvasEl.querySelectorAll("li").forEach(function (li) {
            if (li.querySelector(":scope > ul")) {
                li.classList.add("pems-org-children-hidden");
                var icon = li.querySelector(":scope > .pems-org-toggle i");
                if (icon) icon.className = "bi bi-plus";
            }
        });
    });

    // ---- Zoom / Fit ----

    function applyZoom() {
        canvasEl.style.transform = "scale(" + zoom.toFixed(2) + ")";
    }

    document.getElementById("orgChartZoomIn").addEventListener("click", function () {
        zoom = Math.min(MAX_ZOOM, zoom + ZOOM_STEP);
        applyZoom();
    });
    document.getElementById("orgChartZoomOut").addEventListener("click", function () {
        zoom = Math.max(MIN_ZOOM, zoom - ZOOM_STEP);
        applyZoom();
    });
    document.getElementById("orgChartFit").addEventListener("click", function () {
        zoom = 1;
        applyZoom();
        viewportEl.scrollLeft = (canvasEl.scrollWidth - viewportEl.clientWidth) / 2;
        viewportEl.scrollTop = 0;
    });

    viewportEl.addEventListener("wheel", function (e) {
        if (!e.ctrlKey) return; // پیمایش عادی صفحه دست‌نخورده می‌ماند؛ فقط Ctrl+Wheel بزرگ‌نمایی می‌کند
        e.preventDefault();
        zoom = e.deltaY < 0 ? Math.min(MAX_ZOOM, zoom + 0.08) : Math.max(MIN_ZOOM, zoom - 0.08);
        applyZoom();
    }, { passive: false });

    // ---- Pan (drag) ----

    var panning = false, panStartX = 0, panStartY = 0, scrollStartX = 0, scrollStartY = 0;

    viewportEl.addEventListener("mousedown", function (e) {
        if (e.target.closest(".pems-org-node") || e.target.closest(".pems-org-toggle")) return;
        panning = true;
        viewportEl.classList.add("pems-orgchart-panning");
        panStartX = e.clientX; panStartY = e.clientY;
        scrollStartX = viewportEl.scrollLeft; scrollStartY = viewportEl.scrollTop;
    });
    window.addEventListener("mousemove", function (e) {
        if (!panning) return;
        viewportEl.scrollLeft = scrollStartX - (e.clientX - panStartX);
        viewportEl.scrollTop = scrollStartY - (e.clientY - panStartY);
    });
    window.addEventListener("mouseup", function () {
        panning = false;
        viewportEl.classList.remove("pems-orgchart-panning");
    });

    // ---- Load ----

    function setText(id, value) {
        var el = document.getElementById(id);
        if (el) el.textContent = value;
    }

    function updateSummary(s) {
        setText("orgChartStatTotal", s.total);
        setText("orgChartStatFilled", s.filled);
        setText("orgChartStatVacant", s.vacant);
        setText("orgChartStatOccupancy", s.occupancyPercent + "%");
        setText("orgChartFilterFilled", s.filled);
        setText("orgChartFilterVacant", s.vacant);

        var filledPct = s.total === 0 ? 0 : (s.filled * 100) / s.total;
        var filledBar = document.getElementById("orgChartProgressFilled");
        var vacantBar = document.getElementById("orgChartProgressVacant");
        if (filledBar) filledBar.style.width = filledPct.toFixed(1) + "%";
        if (vacantBar) vacantBar.style.width = (s.total === 0 ? 0 : 100 - filledPct).toFixed(1) + "%";

        var progress = document.getElementById("orgChartProgress");
        if (progress) {
            var label = progress.getAttribute("data-base-label") || progress.getAttribute("aria-label") || "";
            progress.setAttribute("data-base-label", label);
            progress.setAttribute("aria-label", label + ": " + s.occupancyPercent + "% (" + s.filled + "/" + s.total + ")");
            progress.title = s.occupancyPercent + "%";
        }
    }

    function resetDetail() {
        detailContentEl.hidden = true;
        detailContentEl.replaceChildren();
        noSelectionEl.hidden = false;
    }

    // Draws the tree for the current vacancy filter. Filtering prunes the data (see pems-org-chart-logic.js) rather
    // than hiding nodes, because the connector lines depend on real first/last children.
    function draw() {
        canvasEl.replaceChildren();
        resetDetail();

        var shown = Logic.filterTree(rawTree, filterMode);
        if (shown.length === 0) {
            emptyTextEl.textContent = filterEmptyText;
            showState("empty", true);
            return;
        }

        var ul = tpl("org-tree");
        shown.forEach(function (group) { ul.appendChild(buildGroupNode(group)); });
        canvasEl.appendChild(ul);

        showState("ready");
        zoom = 1;
        applyZoom();
    }

    function render(tree) {
        rawTree = tree || [];
        if (rawTree.length === 0) {
            canvasEl.replaceChildren();
            emptyTextEl.textContent = emptyText;
            showState("empty");
            return;
        }
        updateSummary(Logic.summarize(rawTree));
        draw();
    }

    function load() {
        showState("loading");
        if (rowsUrl) {
            fetch(rowsUrl + (rowsUrl.indexOf("?") < 0 ? "?" : "&") + "page=1&pageSize=500", { credentials: "same-origin", headers: { "Accept": "application/json" } })
                .then(function (resp) {
                    if (resp.status === 403) throw new Error("unauthorized");
                    if (!resp.ok) throw new Error("http-" + resp.status);
                    return resp.json();
                })
                .then(function (data) { renderRows(Array.isArray(data) ? data : (data && Array.isArray(data.items) ? data.items : [])); })
                .catch(function () { errorTextEl.textContent = errorText; showState("error"); });
            return;
        }
        var url = treeUrl;
        var disciplineId = disciplineFilter.value;
        if (disciplineId) url += "?disciplineId=" + encodeURIComponent(disciplineId);

        fetch(url, { headers: { "X-Requested-With": "XMLHttpRequest" } })
            .then(function (resp) {
                if (resp.status === 403) throw new Error("unauthorized");
                if (!resp.ok) throw new Error("http-" + resp.status);
                return resp.json();
            })
            .then(function (data) { render(data); })
            .catch(function (err) {
                errorTextEl.textContent = err && err.message === "unauthorized"
                    ? "You do not have permission to view the organization chart."
                    : errorText;
                showState("error");
            });
    }

    retryBtn.addEventListener("click", load);
    disciplineFilter.addEventListener("change", load);

    // ---- Vacancy filter (all / filled / vacant) ----

    var filterButtons = Array.prototype.slice.call(document.querySelectorAll("#orgChartVacancyFilter button"));
    filterButtons.forEach(function (btn) {
        btn.addEventListener("click", function () {
            filterMode = btn.getAttribute("data-filter");
            filterButtons.forEach(function (b) {
                var on = b === btn;
                b.classList.toggle("active", on);
                b.setAttribute("aria-pressed", on ? "true" : "false");
            });
            if (rawTree.length) draw();
        });
    });

    // ---- Searchable discipline filter ----
    // The <select> stays the source of truth (load() reads its value); the search box only narrows its options.
    // The selected option is always kept so typing never changes the active filter by itself.

    var disciplineOptions = Array.prototype.slice.call(disciplineFilter.options)
        .filter(function (o) { return o.value !== ""; })
        .map(function (o) { return { value: o.value, text: o.textContent }; });

    function addOption(value, text, disabled) {
        var o = new Option(text, value);
        if (disabled) o.disabled = true;
        disciplineFilter.appendChild(o);
    }

    function rebuildDisciplineOptions() {
        var selected = disciplineFilter.value;
        var query = disciplineSearch.value;
        var matches = Logic.filterOptions(disciplineOptions, query, selected);

        while (disciplineFilter.firstChild) disciplineFilter.removeChild(disciplineFilter.firstChild);
        addOption("", allDisciplinesText, false);
        matches.forEach(function (m) { addOption(m.value, m.text, false); });
        if (Logic.normalize(query) && Logic.filterOptions(disciplineOptions, query, null).length === 0)
            addOption("", noDisciplineText, true);
        disciplineFilter.value = selected;
    }

    if (disciplineSearch) {
        disciplineSearch.addEventListener("input", rebuildDisciplineOptions);
        disciplineSearch.addEventListener("keydown", function (e) {
            if (e.key === "Escape") {
                disciplineSearch.value = "";
                rebuildDisciplineOptions();
            } else if (e.key === "Enter") {
                e.preventDefault();
                var only = Logic.filterOptions(disciplineOptions, disciplineSearch.value, null);
                if (only.length === 1 && disciplineSearch.value.trim()) {
                    disciplineFilter.value = only[0].value;
                    disciplineFilter.dispatchEvent(new Event("change"));
                }
            }
        });
    }

    load();
    }
})();
