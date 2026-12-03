// PEMS.UI item rows (SCRUM-996, the baseline MR item rows as a generic input of a textarea field). The field component writes
// <textarea data-pems-item-rows='{"columns":[{key,label,kind,source,valueField,labelField,fill}],"add","remove","notCatalogued"}'>; this script shows
// the lines of the textarea as a table of rows (one input per column, Add item, Remove) and writes them back on every change: one line per row, the
// values joined by " | " in the order of the columns, so the post and the action are unchanged and the textarea is the fallback without script.
//  - text and number columns are plain inputs.
//  - a lookup column suggests the items of a local data source (source with {q} for the typed text; { items }) by valueField and labelField. A value that is
//    not one of those items is kept and marked with the notCatalogued text ({0} is the value); choosing an item fills the empty columns named in fill.
// Markup is built with DOM calls only; texts come from the definition.
(function () {
    'use strict';

    var DEBOUNCE_MS = 250;
    var seq = 0;

    function isLocal(href) { return typeof href === 'string' && href.charAt(0) === '/' && href.charAt(1) !== '/' && href.charAt(1) !== '\\'; }

    function valueOf(item, name) {
        if (!item || !name) return '';
        if (Object.prototype.hasOwnProperty.call(item, name)) return item[name];
        var lower = name.toLowerCase();
        for (var k in item) if (Object.prototype.hasOwnProperty.call(item, k) && k.toLowerCase() === lower) return item[k];
        return '';
    }

    function text(v) { return v === null || v === undefined ? '' : String(v); }

    // a value may not break the line format: no line break, no column separator
    function clean(v) { return text(v).replace(/[\r\n|]+/g, ' ').trim(); }

    function el(tag, css, content) {
        var e = document.createElement(tag);
        if (css) e.className = css;
        if (content !== undefined) e.textContent = content;
        return e;
    }

    function parse(value, count) {
        return text(value).split(/\r?\n/).filter(function (line) { return line.trim() !== ''; }).map(function (line) {
            var parts = line.split('|').map(function (p) { return p.trim(); });
            if (parts.length > count) parts = parts.slice(0, count - 1).concat([parts.slice(count - 1).join(' ')]);
            while (parts.length < count) parts.push('');
            return parts;
        });
    }

    function attach(area) {
        if (area.pemsItemRows) return;
        var config;
        try { config = JSON.parse(area.getAttribute('data-pems-item-rows') || '{}'); } catch (e) { return; }
        var columns = Array.isArray(config.columns) ? config.columns : [];
        if (!columns.length) return;
        area.pemsItemRows = true;

        var required = area.required;
        var readOnly = area.readOnly;
        area.required = false;   // the rows carry the requirement; the server checks the field as before
        area.hidden = true;

        var box = el('div', 'pems-item-rows');
        var table = el('table', 'table table-sm pems-item-rows__table');
        var head = el('thead');
        var headRow = el('tr');
        columns.forEach(function (c) { var th = el('th', null, text(c.label)); th.scope = 'col'; headRow.appendChild(th); });
        headRow.appendChild(el('th', 'pems-item-rows__tools'));
        head.appendChild(headRow);
        var body = el('tbody');
        table.appendChild(head);
        table.appendChild(body);
        box.appendChild(table);
        var add = el('button', 'btn btn-sm btn-outline-secondary pems-item-rows__add', text(config.add));
        add.type = 'button';
        add.disabled = readOnly;
        box.appendChild(add);
        area.parentNode.insertBefore(box, area.nextSibling);

        function write() {
            var lines = Array.prototype.map.call(body.rows, function (tr) {
                return Array.prototype.map.call(tr.querySelectorAll('[data-pems-item-col]'), function (input) { return clean(input.value); });
            }).filter(function (values) { return values.some(function (v) { return v !== ''; }); })
              .map(function (values) { return values.join(' | '); });
            area.value = lines.join('\n');
        }

        function markRequired() {
            Array.prototype.forEach.call(body.rows, function (tr, i) {
                var first = tr.querySelector('[data-pems-item-col]');
                if (first) first.required = required && i === 0;
            });
        }

        function lookup(input, column, flag, row) {
            var known = {};
            var listId = (area.id || area.name) + '-items-' + (++seq);
            var list = el('datalist');
            list.id = listId;
            input.setAttribute('list', listId);
            input.autocomplete = 'off';
            var timer = null, mine = 0;

            function check() {
                var v = input.value.trim();
                var item = known[v];
                flag.hidden = !v || !!item;
                if (v && !item) flag.textContent = text(config.notCatalogued).split('{0}').join(v);
                if (!item || !column.fill) return;
                Object.keys(column.fill).forEach(function (target) {
                    var other = row.querySelector('[data-pems-item-col="' + target + '"]');
                    if (other && !other.value) other.value = text(valueOf(item, column.fill[target]));
                });
                write();
            }

            input.addEventListener('input', function () {
                clearTimeout(timer);
                var q = input.value.trim();
                if (!q || !isLocal(column.source)) return;
                timer = setTimeout(function () {
                    var current = ++mine;
                    fetch(column.source.split('{q}').join(encodeURIComponent(q)), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
                        .then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.json(); })
                        .then(function (data) {
                            if (current !== mine) return;
                            list.textContent = '';
                            (data && Array.isArray(data.items) ? data.items : []).forEach(function (item) {
                                var value = text(valueOf(item, column.valueField));
                                if (!value) return;
                                known[value] = item;
                                var option = el('option');
                                option.value = value;
                                var label = text(valueOf(item, column.labelField));
                                if (label && label !== value) option.label = label;
                                list.appendChild(option);
                            });
                        })
                        .catch(function () { /* the typed value is kept as not catalogued */ });
                }, DEBOUNCE_MS);
            });
            input.addEventListener('change', check);
            return list;
        }

        function addRow(values) {
            var tr = el('tr');
            columns.forEach(function (column, i) {
                var td = el('td');
                var input = el('input', 'form-control form-control-sm');
                input.type = column.kind === 'number' ? 'number' : 'text';
                if (column.kind === 'number') { input.step = 'any'; input.inputMode = 'decimal'; }
                input.setAttribute('data-pems-item-col', text(column.key));
                input.setAttribute('aria-label', text(column.label));
                input.value = values ? values[i] : '';
                input.readOnly = readOnly;
                td.appendChild(input);
                if (column.kind === 'lookup') {
                    var flag = el('small', 'pems-item-rows__flag');
                    flag.hidden = true;
                    td.appendChild(lookup(input, column, flag, tr));
                    td.appendChild(flag);
                }
                tr.appendChild(td);
            });
            var tools = el('td', 'pems-item-rows__tools');
            var remove = el('button', 'btn btn-sm btn-outline-danger', text(config.remove));
            remove.type = 'button';
            remove.disabled = readOnly;
            remove.addEventListener('click', function () {
                tr.parentNode.removeChild(tr);
                if (!body.rows.length) addRow();
                markRequired();
                write();
                area.dispatchEvent(new Event('change', { bubbles: true }));
            });
            tools.appendChild(remove);
            tr.appendChild(tools);
            body.appendChild(tr);
            markRequired();
            return tr;
        }

        var rows = parse(area.value, columns.length);
        // a saved value is not marked: whether it is catalogued is known only after a search, so the mark shows once it is typed again
        if (rows.length) rows.forEach(function (values) { addRow(values); }); else addRow();

        body.addEventListener('input', write);
        body.addEventListener('change', write);
        add.addEventListener('click', function () {
            var tr = addRow();
            var first = tr.querySelector('[data-pems-item-col]');
            if (first) first.focus();
        });
    }

    function scan(root) {
        root = root || document;
        if (root.matches && root.matches('textarea[data-pems-item-rows]')) attach(root);
        if (root.querySelectorAll) Array.prototype.forEach.call(root.querySelectorAll('textarea[data-pems-item-rows]'), attach);
    }

    function start() {
        scan();
        // a form opened later (the shared form dialog) gets its rows too
        new MutationObserver(function (mutations) {
            mutations.forEach(function (m) { m.addedNodes.forEach(function (n) { if (n.nodeType === 1) scan(n); }); });
        }).observe(document.body, { childList: true, subtree: true });
    }

    window.PemsItemRows = { init: scan };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
