// PEMS Organization Chart: pure, DOM-free helpers (staffing summary, vacancy filter, discipline search), for the team tree and for flat rows.
// Kept separate from pems-org-chart.js so they can be unit-tested under Node and reused without the page.
// Tree shape (Team/OrganizationTree): groups[] -> { children: group[], teams: team[] };
//                                      team       -> { children: team[], positions: position[] }.
(function (root, factory) {
    if (typeof module === "object" && module.exports) module.exports = factory();
    else root.PemsOrgChartLogic = factory();
})(typeof self !== "undefined" ? self : this, function () {
    "use strict";

    // ---- walking ----

    function walkTeams(team, onPosition) {
        (team.positions || []).forEach(onPosition);
        (team.children || []).forEach(function (child) { walkTeams(child, onPosition); });
    }

    function walkGroups(groups, onPosition) {
        (groups || []).forEach(function (group) {
            walkGroups(group.children, onPosition);
            (group.teams || []).forEach(function (team) { walkTeams(team, onPosition); });
        });
    }

    // ---- staffing summary ----
    // Only ACTIVE positions are counted (inactive ones are drawn dimmed and are neither filled nor vacant).
    // A position that is reachable through more than one path is counted once (by PositionId when present).

    function summarize(tree) {
        var seen = Object.create(null);
        var total = 0, vacant = 0;
        walkGroups(tree, function (position) {
            if (!position || position.isActive === false) return;
            if (position.positionId != null) {
                if (seen[position.positionId]) return;
                seen[position.positionId] = true;
            }
            total++;
            if (position.isVacant) vacant++;
        });
        var filled = total - vacant;
        return {
            total: total,
            filled: filled,
            vacant: vacant,
            occupancyPercent: total === 0 ? 0 : Math.round((filled * 100) / total)
        };
    }

    // ---- vacancy filter ----
    // mode: "all" | "filled" | "vacant". Returns a pruned COPY: positions that do not match (and inactive ones) are
    // dropped, and teams/groups that end up with no matching position anywhere below them are dropped too, so the
    // existing renderer draws a correct tree (connectors depend on real first/last children, so nodes are removed
    // from the data instead of being hidden with CSS).

    function pruneTeam(team, wantVacant) {
        var children = (team.children || []).map(function (c) { return pruneTeam(c, wantVacant); }).filter(Boolean);
        var positions = (team.positions || []).filter(function (p) {
            return p && p.isActive !== false && (wantVacant ? !!p.isVacant : !p.isVacant);
        });
        if (!children.length && !positions.length) return null;
        return Object.assign({}, team, { children: children, positions: positions });
    }

    function pruneGroup(group, wantVacant) {
        var children = (group.children || []).map(function (c) { return pruneGroup(c, wantVacant); }).filter(Boolean);
        var teams = (group.teams || []).map(function (t) { return pruneTeam(t, wantVacant); }).filter(Boolean);
        if (!children.length && !teams.length) return null;
        return Object.assign({}, group, { children: children, teams: teams });
    }

    function filterTree(tree, mode) {
        if (mode !== "filled" && mode !== "vacant") return tree || [];
        var wantVacant = mode === "vacant";
        return (tree || []).map(function (g) { return pruneGroup(g, wantVacant); }).filter(Boolean);
    }

    // ---- discipline search ----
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

    // ---- rows mode (SCRUM-1299, E2 IB8a) ----
    // A rows chart draws flat rows with an id and a parent field. keys = { id, parent }: the row fields of the tree. Field names match in any case,
    // as the chart's own field reading does. The helpers mirror the team-tree ones above, so rows mode gets the same filter and summary.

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

    // Each row id is counted once (rows without an id are each counted); the shape is the one of summarize.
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

    // mode: "all" | "filled" | "vacant", as filterTree: the counted rows of that kind stay with their ancestors; "all" or no summary keeps the rows.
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
        summarize: summarize, filterTree: filterTree, normalize: normalize, filterOptions: filterOptions,
        summarizeRows: summarizeRows, filterRowsByField: filterRowsByField, filterRowsByVacancy: filterRowsByVacancy, rowOptions: rowOptions, field: field
    };
});
