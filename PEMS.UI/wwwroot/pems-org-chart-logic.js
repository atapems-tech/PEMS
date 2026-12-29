// The rules of the organization chart that need no page (pems-org-chart.js draws it): the nodes of flat rows, the rows of a nested
// tree, the staffing summary, and the filters that keep a connected tree. The script tests load it after pems-dom.js.
(function () {
    "use strict";

    var Dom = window.PemsDom, text = Dom.text, normalize = Dom.normalize;

    // ---- where the rows come from ----
    // A source names the fields of its rows: id, parent, title, subtitle, badge, kindField or one kind for all, stateField, filter, summary; linkOf gives
    // the page of a node.

    function rowsSource(rows, url) {
        return Object.assign({}, rows, {
            url: url,
            linkOf: function (node) { return rows.itemUrl ? rows.itemUrl.split("{id}").join(encodeURIComponent(node.id)) : null; }
        });
    }

    /** The source of a nested tree: its rows are the ones rowsOfTree makes, narrowed by the source itself. */
    function treeSource(tree) {
        var counts = Object.keys(tree.levels).some(function (name) { return tree.levels[name].vacant; });
        return {
            url: tree.url, tree: tree, id: "id", parent: "parent", title: "title", subtitle: "subtitle", badge: "badge", kindField: "kind",
            stateField: "state", countId: "countId",
            summary: counts ? { vacant: "holder", active: "active", where: { counted: "yes" } } : null,
            linkOf: function (node) { return node.row.link; }
        };
    }

    /** The template with every {field} replaced by the value of the row, or by what `missing` gives for an empty one. */
    function filled(template, item, missing) {
        return text(template).replace(/\{(\w+)\}/g, function (_, name) { return field(item, name) || missing(name); });
    }

    function linkTo(level, item) {
        var whole = !!level.itemUrl, address = filled(level.itemUrl, item, function () { whole = false; return ""; });
        return whole ? address : null;
    }

    /** The nested tree as flat rows. A row has an id for every place it stands in, and countId so that the summary counts it once. */
    function rowsOfTree(items, tree, vacantWord) {
        var rows = [];
        function add(item, name, parent, at) {
            var level = tree.levels[name], id = parent + "/" + name + "-" + at, empty = !!level.vacant && item[level.vacant] === true;
            rows.push({
                id: id, parent: parent, countId: field(item, level.id), counted: level.vacant ? "yes" : "",
                active: !level.active || item[level.active] !== false,
                holder: empty ? "" : "yes", title: field(item, level.title), subtitle: empty ? "" : field(item, level.subtitle),
                badge: empty ? vacantWord : filled(level.badge, item, function () { return ""; }), link: linkTo(level, item),
                kind: field(item, level.kindField) || level.kind, state: level.vacant ? (empty ? "vacant" : "filled") : ""
            });
            Object.keys(level.lists || {}).forEach(function (list) {
                (item[list] || []).forEach(function (child, place) { add(child, level.lists[list], id, list + "-" + place); });
            });
        }
        (items || []).forEach(function (item, at) { add(item, tree.first, "", at); });
        return rows;
    }

    // ---- the nodes ----

    /** Whether somebody holds the node: "filled", "vacant", or nothing where that is no question. Rows of one named kind are not asked. */
    function stateOf(source, row, subtitle) {
        if (source.stateField) return field(row, source.stateField);
        return source.subtitle && !source.kind ? (subtitle ? "filled" : "vacant") : "";
    }

    /** The colour of every kind: its place among the lines of the legend that name no state. */
    function tonesOf(legend) {
        var tones = Object.create(null);
        (legend || []).filter(function (line) { return !line.state; }).forEach(function (line, at) {
            [line.kind].concat(line.also || []).forEach(function (kind) { tones[kind] = at % 3 + 1; });
        });
        return tones;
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
                kind: source.kindField ? field(row, source.kindField) : source.kind || "", state: stateOf(source, row, subtitle), row: row
            };
        });
    }

    // ---- the search in the choices of the filter ----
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
    function isCounted(row, summary) {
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
            if (!isCounted(row, summary)) return;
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
        return keepWithAncestors(rows, keys, function (row) { return isCounted(row, summary) && isVacantRow(row, summary) === wantVacant; });
    }

    // The choices of the rows filter: the distinct non-empty values of the field, sorted, as the { value, text } that filterOptions searches.
    function rowOptions(rows, name) {
        if (!name) return [];
        var seen = Object.create(null), values = [];
        (rows || []).forEach(function (row) { var v = field(row, name).trim(); if (v && !seen[v]) { seen[v] = true; values.push(v); } });
        return values.sort(function (a, b) { return a.localeCompare(b); }).map(function (v) { return { value: v, text: v }; });
    }

    window.PemsOrgChartLogic = {
        rowsSource: rowsSource, treeSource: treeSource, rowsOfTree: rowsOfTree, nodes: nodes, tonesOf: tonesOf, normalize: normalize,
        filterOptions: filterOptions,
        summarizeRows: summarizeRows, filterRowsByField: filterRowsByField, filterRowsByVacancy: filterRowsByVacancy, rowOptions: rowOptions, field: field
    };
})();
