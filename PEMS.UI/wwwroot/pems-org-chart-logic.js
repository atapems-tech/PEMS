// The rules of the organization chart that need no page (pems-org-chart.js draws it): the nodes of flat rows, the rows of a nested tree of teams and
// positions, the staffing summary, and the filters that keep a connected tree. Also loaded by the script tests under Node.
(function (root, factory) {
    if (typeof module === "object" && module.exports) module.exports = factory();
    else root.PemsOrgChartLogic = factory();
})(typeof self !== "undefined" ? self : this, function () {
    "use strict";

    // ---- where the rows come from ----
    // A source names the fields of its rows: id, parent, title, subtitle, badge, kindField or one kind for all, filter, summary; linkOf gives the
    // page of a node.

    function rowsSource(rows, url) {
        return Object.assign({}, rows, {
            url: url,
            linkOf: function (node) { return rows.itemUrl ? rows.itemUrl.split("{id}").join(encodeURIComponent(node.id)) : null; }
        });
    }

    /** The source of the nested tree: its rows are the ones rowsOfTree makes. */
    function treeSource(url, detailsUrl) {
        return {
            url: url, tree: true, id: "id", parent: "parent", title: "title", subtitle: "subtitle", badge: "badge", kindField: "kind", countId: "countId",
            summary: { vacant: "holder", active: "active", where: { type: "position" } },
            linkOf: function (node) { return node.row.teamId && detailsUrl ? detailsUrl + "?teamId=" + encodeURIComponent(node.row.teamId) : null; }
        };
    }

    /**
     * The nested tree as flat rows. Its shape: groups [{ children: groups, teams: [{ children: teams, positions }] }]. words: { positions, vacant }.
     * A position has an id for every place it stands in, and countId so that the summary counts it once.
     */
    function rowsOfTree(tree, words) {
        var rows = [];
        function add(item, id, parent, more) {
            rows.push(Object.assign({ id: id, parent: parent, teamId: text(item.teamId) }, more));
            return id;
        }
        function group(g, parent) {
            var id = add(g, "group-" + g.maintenanceGroupId, parent, {
                title: text(g.name), subtitle: text(g.code), badge: text(g.disciplineName), kind: "Group"
            });
            (g.children || []).forEach(function (child) { group(child, id); });
            (g.teams || []).forEach(function (child) { team(child, id); });
        }
        function team(t, parent) {
            var badge = text(t.positionCount || 0) + " " + words.positions;
            var id = add(t, "team-" + t.teamId, parent, {
                title: text(t.name), subtitle: text(t.supervisorName), badge: badge, kind: text(t.nodeKind || "Team")
            });
            (t.children || []).forEach(function (child) { team(child, id); });
            (t.positions || []).forEach(function (child, at) { position(child, id, at); });
        }
        function position(p, parent, at) {
            add(p, "position-" + parent + "-" + at, parent, {
                type: "position", countId: text(p.positionId), active: p.isActive !== false, holder: p.isVacant ? "" : "yes", title: text(p.title),
                subtitle: p.isVacant ? "" : text(p.employeeName), badge: p.isVacant ? words.vacant : "",
                kind: p.isVacant ? "Position-Vacant" : "Position-Occupied"
            });
        }
        (tree || []).forEach(function (g) { group(g, ""); });
        return rows;
    }

    // ---- the nodes ----

    function kindOf(source, row, subtitle) {
        if (source.kindField) return field(row, source.kindField);
        if (source.kind) return source.kind;
        if (!source.subtitle) return "Team";
        return subtitle ? "Position-Occupied" : "Position-Vacant";
    }

    /** One node per row id. A row whose parent is empty, unknown, itself or part of a circle stands under the root. */
    function nodes(rows, source, rootId) {
        var byId = Object.create(null), order = [];
        (rows || []).forEach(function (row, at) {
            var id = field(row, source.id) || "row-" + at;
            if (!byId[id]) { byId[id] = row; order.push(id); }
        });
        function parentOf(id) { return field(byId[id], source.parent); }
        function hangsUnder(id) {
            var seen = Object.create(null), parent = parentOf(id);
            for (var up = parent; up && byId[up] && !seen[up]; up = parentOf(up)) seen[up] = true;
            return parent && byId[parent] && !seen[id] ? parent : rootId;
        }
        return order.map(function (id) {
            var row = byId[id], subtitle = field(row, source.subtitle);
            return {
                id: id, parentId: hangsUnder(id), title: field(row, source.title), subtitle: subtitle, badge: field(row, source.badge),
                kind: kindOf(source, row, subtitle), row: row
            };
        });
    }

    // ---- the search in the choices of the filter ----
    // Persian text is typed with either Arabic or Persian letter forms and sometimes with ZWNJ; compare on a
    // normalised form so "کنترل" finds "كنترل" and "ابزاردقیق" finds "ابزار‌دقیق".

    function normalize(text) {
        return String(text == null ? "" : text)
            .replace(/ي|ى/g, "ی")   // Arabic yeh / alef maksura -> Persian yeh
            .replace(/ك/g, "ک")          // Arabic kaf -> Persian kaf
            .replace(/[‌​‍ـ]/g, "")   // ZWNJ, ZWSP, ZWJ, tatweel
            .replace(/\s+/g, " ")
            .trim()
            .toLowerCase();
    }

    // options: [{ value, text }] (without the "all" placeholder). The currently selected option is always kept so the
    // select never silently changes its value while the user types.
    function filterOptions(options, query, selectedValue) {
        var q = normalize(query);
        if (!q) return options.slice();
        return options.filter(function (o) {
            return String(o.value) === String(selectedValue) || normalize(o.text).indexOf(q) !== -1;
        });
    }

    // ---- rows ----
    // keys = { id, parent }: the fields of the tree. The name of a field matches in any case.

    function text(value) { return value === null || value === undefined ? "" : String(value); }

    function field(row, name) {
        if (!row || !name) return "";
        if (row[name] !== undefined && row[name] !== null) return text(row[name]);
        var wanted = String(name).toLowerCase(), names = Object.keys(row);
        for (var i = 0; i < names.length; i++) if (names[i].toLowerCase() === wanted) return text(row[names[i]]);
        return "";
    }

    function isFalse(value) { var v = text(value).trim().toLowerCase(); return v === "false" || v === "0"; }

    // summary = { vacant, active, where }: vacant names the field that is empty on a vacant row (a position nobody holds); active, when named, the
    // field that is false on an inactive row (not counted); where, when given, the field values a counted row has (e.g. { "node-type": "Position" }).
    function counted(row, summary) {
        if (!row || !summary) return false;
        if (summary.active && isFalse(field(row, summary.active))) return false;
        var where = summary.where || {};
        return Object.keys(where).every(function (name) { return field(row, name) === text(where[name]); });
    }

    function isVacantRow(row, summary) { return !field(row, summary.vacant).trim(); }

    // Each row id is counted once; rows without an id are each counted.
    function summarizeRows(rows, keys, summary) {
        var seen = Object.create(null), total = 0, vacant = 0;
        (rows || []).forEach(function (row) {
            if (!counted(row, summary)) return;
            var id = field(row, keys && keys.id);
            if (id) { if (seen[id]) return; seen[id] = true; }
            total++;
            if (isVacantRow(row, summary)) vacant++;
        });
        var filled = total - vacant;
        return { total: total, filled: filled, vacant: vacant, occupancyPercent: total === 0 ? 0 : Math.round((filled * 100) / total) };
    }

    // Keeps the rows that match and every ancestor of them (through the parent field), in the input order, so the chart still draws
    // a connected tree; a parent cycle stops at the first row seen again. Returns a new list; the rows are not changed.
    function keepWithAncestors(rows, keys, match) {
        var list = rows || [], parentOf = Object.create(null), keep = Object.create(null), keepIndex = [];
        list.forEach(function (row) { var id = field(row, keys && keys.id); if (id && !(id in parentOf)) parentOf[id] = field(row, keys && keys.parent); });
        list.forEach(function (row, i) {
            if (!match(row)) return;
            var id = field(row, keys && keys.id);
            if (!id) { keepIndex[i] = true; return; }
            var seen = Object.create(null), p = id;
            while (p && p in parentOf && !seen[p]) { seen[p] = true; keep[p] = true; p = parentOf[p]; }
        });
        return list.filter(function (row, i) { var id = field(row, keys && keys.id); return id ? !!keep[id] : !!keepIndex[i]; });
    }

    // The rows whose field equals the chosen value, with their ancestors; an empty choice keeps every row.
    function filterRowsByField(rows, keys, name, value) {
        if (!name || text(value) === "") return rows || [];
        return keepWithAncestors(rows, keys, function (row) { return field(row, name) === text(value); });
    }

    // mode: "all" | "filled" | "vacant": the counted rows of that kind stay with their ancestors; "all" or no summary keeps the rows.
    function filterRowsByVacancy(rows, keys, summary, mode) {
        if (!summary || !summary.vacant || (mode !== "filled" && mode !== "vacant")) return rows || [];
        var wantVacant = mode === "vacant";
        return keepWithAncestors(rows, keys, function (row) { return counted(row, summary) && isVacantRow(row, summary) === wantVacant; });
    }

    // The choices of the rows filter: the distinct non-empty values of the field, sorted, as the { value, text } that filterOptions searches.
    function rowOptions(rows, name) {
        if (!name) return [];
        var seen = Object.create(null), values = [];
        (rows || []).forEach(function (row) { var v = field(row, name).trim(); if (v && !seen[v]) { seen[v] = true; values.push(v); } });
        return values.sort(function (a, b) { return a.localeCompare(b); }).map(function (v) { return { value: v, text: v }; });
    }

    return {
        rowsSource: rowsSource, treeSource: treeSource, rowsOfTree: rowsOfTree, nodes: nodes, normalize: normalize, filterOptions: filterOptions,
        summarizeRows: summarizeRows, filterRowsByField: filterRowsByField, filterRowsByVacancy: filterRowsByVacancy, rowOptions: rowOptions, field: field
    };
});
