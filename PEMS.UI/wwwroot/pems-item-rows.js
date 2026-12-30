// PEMS.UI item rows: a text area whose lines are rows of values. The field component writes
// <textarea data-pems-item-rows='{"columns":[{key,label,kind,source,valueField,labelField,fill}],"add","remove","notCatalogued","up","down"}'>; this script
// shows the lines of the textarea as a table of rows (one input per column, Add item, Remove; with "up" and "down" two buttons that move a row) and writes
// them back on every change: one line per row, the
// values joined by " | " in the order of the columns, so the post and the action are unchanged and the textarea is the fallback without script.
//  - text and number columns are plain inputs.
//  - a lookup column suggests the items of a local data source (source with {q} for the typed text; { items }) by valueField and labelField. A value that is
//    not one of those items is kept and marked with the notCatalogued text ({0} is the value); choosing an item fills the empty columns named in fill.
//  - a select column offers its options, or the items of its source read once ({name} in the source is the value of that field of the form); a value that is
//    not offered stays as it is.
// The markup is the field's ir-* script templates, rendered only next to a text area with item rows; texts come from the definition.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, text = Dom.text, valueOf = Dom.valueOf, isLocal = Dom.isLocal;

    var DEBOUNCE_MS = 250;
    var seq = 0;

    // a value may not break the line format: no line break, no column separator (a formula says its || with the word or)
    function clean(v) { return text(v).replace(/\|\|/g, ' or ').replace(/[\r\n|]+/g, ' ').trim(); }

    function parse(value, count) {
        return text(value).split(/\r?\n/).filter(function (line) { return line.trim() !== ''; }).map(function (line) {
            var parts = line.split('|').map(function (p) { return p.trim(); });
            if (parts.length > count) parts = parts.slice(0, count - 1).concat([parts.slice(count - 1).join(' ')]);
            while (parts.length < count) parts.push('');
            return parts;
        });
    }

    function rowInputs(tr) { return Array.prototype.slice.call(tr.querySelectorAll('[data-pems-item-col]')); }

    // ---- one text area `r`: its columns, the table body and the options read for it

    /** The rows as the lines of the text area; an empty row is no line. */
    function write(r) {
        r.area.value = Array.prototype.map.call(r.body.rows, function (tr) { return rowInputs(tr).map(function (input) { return clean(input.value); }); })
            .filter(function (values) { return values.some(Boolean); })
            .map(function (values) { return values.join(' | '); }).join('\n');
    }

    /** The first row carries the requirement of the field; the server checks the field itself. */
    function markRequired(r) {
        Array.prototype.forEach.call(r.body.rows, function (tr, i) { var first = rowInputs(tr)[0]; if (first) first.required = r.required && i === 0; });
    }

    // ---- a lookup column

    /** Checks the chosen value: marks one that is not catalogued, fills the empty columns from a known one. */
    function choose(r, row, column, input, flag, item) {
        var value = input.value.trim(), fill = column.fill;
        flag.hidden = !value || !!item;
        if (!flag.hidden) flag.textContent = text(r.config.notCatalogued).split('{0}').join(value);
        if (!item || !fill) return;
        Object.keys(fill).forEach(function (target) {
            var other = row.querySelector('[data-pems-item-col="' + target + '"]');
            if (other && !other.value) other.value = text(valueOf(item, fill[target]));
        });
        write(r);
    }

    function lookupCell(r, row, column, input, cell) {
        var known = {}, timer = null, asked = 0, list = tpl('ir-lookup'), flag = tpl('ir-flag');
        list.id = (r.area.id || r.area.name) + '-items-' + (++seq);
        input.setAttribute('list', list.id);
        input.autocomplete = 'off';
        cell.appendChild(list);
        cell.appendChild(flag);

        function offer(items) {
            list.textContent = '';
            items.forEach(function (item) {
                var value = text(valueOf(item, column.valueField)), label = text(valueOf(item, column.labelField));
                if (!value) return;
                known[value] = item;
                var option = new Option('', value);
                if (label && label !== value) option.label = label;
                list.appendChild(option);
            });
        }
        input.addEventListener('input', function () {
            clearTimeout(timer);
            var q = input.value.trim();
            if (!q || !isLocal(column.source)) return;
            timer = setTimeout(function () {
                var mine = ++asked;
                Dom.getItems(column.source.split('{q}').join(encodeURIComponent(q))).then(function (items) { if (mine === asked) offer(items); })
                    .catch(function () { /* the typed value is kept as not catalogued */ });
            }, DEBOUNCE_MS);
        });
        input.addEventListener('change', function () { choose(r, row, column, input, flag, known[input.value.trim()]); });
    }

    // ---- a select column

    /** The options of a column, read once for all rows and again when a field its source names changes. */
    function optionsOf(r, column) {
        if (!column.source) return Promise.resolve(column.options || []);
        var empty = false, source = column.source.replace(/\{(\w+)\}/g, function (all, name) {
            var field = Dom.control(r.area.form, name);
            if (field && !field.value) empty = true;
            return field ? encodeURIComponent(field.value) : all;
        });
        if (empty || !isLocal(source)) return Promise.resolve([]);   // nothing is chosen to read the options of
        if (r.offered[source]) return r.offered[source];
        r.offered[source] = Dom.getItems(source).then(function (items) {
            return items.map(function (item) { return { value: text(valueOf(item, column.valueField)), label: text(valueOf(item, column.labelField)) }; });
        }).catch(function () { return []; });
        return r.offered[source];
    }

    function choices(r, column, value) {
        var select = slot(tpl('ir-select'), 'select');
        fill(r, column, select, value);
        return select;
    }

    function fill(r, column, select, value) {
        var asked = select.pemsAsked = {};   // an answer that comes after a newer question is not shown
        select.length = 0;
        select.add(new Option('', ''));
        if (value) select.add(new Option(value, value, true, true));
        optionsOf(r, column).then(function (options) {
            if (select.pemsAsked === asked) options.forEach(function (o) {
                var label = o.label || o.value, there = Array.prototype.find.call(select.options, function (x) { return x.value === o.value; });
                if (there) there.text = label; else select.add(new Option(label, o.value));
            });
        });
    }

    /** The columns whose source names this field offer the items of its new value; what was chosen before belonged to the old one. */
    function follow(r, name) {
        var columns = r.columns.filter(function (c) { return c.kind === 'select' && c.source && c.source.indexOf('{' + name + '}') >= 0; });
        if (!columns.length) return;
        columns.forEach(function (column) {
            r.body.querySelectorAll('[data-pems-item-col="' + column.key + '"]').forEach(function (select) { fill(r, column, select, ''); });
        });
        write(r);
    }

    // ---- the rows

    function cellOf(r, row, column, value) {
        var cell = tpl('ir-cell'), input = slot(cell, 'input'), isSelect = column.kind === 'select';
        if (isSelect) {
            var select = choices(r, column, value);
            input.parentNode.replaceChild(select, input);
            input = select;
        } else input.type = column.kind === 'number' ? 'number' : 'text';
        if (column.kind === 'number') { input.step = 'any'; input.inputMode = 'decimal'; }
        input.setAttribute('data-pems-item-col', text(column.key));
        input.setAttribute('aria-label', text(column.label));
        cell.setAttribute('data-label', text(column.label));   // where the rows stand under each other (a side panel) the head is not shown
        input.value = value;
        input[isSelect ? 'disabled' : 'readOnly'] = r.readOnly;
        if (column.kind === 'lookup') lookupCell(r, row, column, input, cell);
        return cell;
    }

    /** The lines after a row was taken away or moved. */
    function rewritten(r) {
        markRequired(r);
        write(r);
        r.area.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function moveButton(r, tr, name, icon) {
        var button = tpl('ir-move');
        slot(button, 'icon').classList.add(icon);
        button.setAttribute('aria-label', text(r.config[name]));
        button.title = text(r.config[name]);
        button.disabled = r.readOnly;
        button.addEventListener('click', function () {
            var other = name === 'up' ? tr.previousElementSibling : tr.nextElementSibling;
            if (!other) return;
            r.body.insertBefore(name === 'up' ? tr : other, name === 'up' ? other : tr);
            rewritten(r);
            button.focus();
        });
        return button;
    }

    function addRow(r, values) {
        var tr = tpl('ir-row', { remove: text(r.config.remove) }), tools = tr.lastElementChild, remove = slot(tools, 'remove');
        r.columns.forEach(function (column, i) { tr.insertBefore(cellOf(r, tr, column, values ? values[i] : ''), tools); });
        if (r.config.up) [['up', 'bi-arrow-up'], ['down', 'bi-arrow-down']].forEach(function (b) { tools.insertBefore(moveButton(r, tr, b[0], b[1]), remove); });
        remove.disabled = r.readOnly;
        remove.addEventListener('click', function () {
            tr.remove();
            if (!r.body.rows.length) addRow(r);
            rewritten(r);
        });
        r.body.appendChild(tr);
        markRequired(r);
        return tr;
    }

    function attachRows(area) {
        if (area.pemsItemRows) return;
        var config;
        try { config = JSON.parse(area.getAttribute('data-pems-item-rows') || '{}'); } catch (e) { return; }
        if (!Array.isArray(config.columns) || !config.columns.length) return;
        area.pemsItemRows = true;

        var box = tpl('ir-box', { add: text(config.add) }), head = slot(box, 'head'), headTools = head.lastElementChild, add = slot(box, 'add');
        var r = { area: area, config: config, columns: config.columns, body: slot(box, 'body'), required: area.required, readOnly: area.readOnly, offered: {} };
        area.required = false;
        area.hidden = true;
        area.pemsRequire = function (on) { r.required = on; markRequired(r); };   // the rules of the form ask the rows, not the hidden text area
        r.columns.forEach(function (c) { head.insertBefore(tpl('ir-head', { text: text(c.label) }), headTools); });
        add.disabled = r.readOnly;
        area.parentNode.insertBefore(box, area.nextSibling);

        // a saved value is not marked: whether it is catalogued is known only after a search, so the mark shows once it is typed again
        var rows = parse(area.value, r.columns.length);
        if (rows.length) rows.forEach(function (values) { addRow(r, values); }); else addRow(r);

        if (area.form) area.form.addEventListener('change', function (e) { if (e.target.name && e.target !== area) follow(r, e.target.name); });
        r.body.addEventListener('input', function () { write(r); });
        r.body.addEventListener('change', function () { write(r); });
        add.addEventListener('click', function () { rowInputs(addRow(r))[0].focus(); });
    }

    // a form opened later (the shared form dialog) gets its rows too
    window.PemsItemRows = { init: Dom.mount('textarea[data-pems-item-rows]', attachRows) };
})();
