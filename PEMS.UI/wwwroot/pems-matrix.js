// PEMS.UI editable matrix (SCRUM-627): <div data-pems-matrix="/a/{action}"> is written by the matrix component. A changed cell (input or select with data-row and data-column) posts
// { row, column, value, id } as JSON to the stored action (antiforgery header); on failure the value is restored and the status line says so. No markup is written here.
// A checkbox matrix field with tools (SCRUM-932) gets its row and column toggles and its row filter here as well.
(function () {
    'use strict';

    function token() { var el = document.querySelector('input[name="__RequestVerificationToken"]'); return el ? el.value : ''; }

    // SCRUM-932: the tools of a checkbox matrix field (<table data-pems-matrix data-pems-matrix-tools>): a toggle per row and per column that ticks or clears it
    // (a column only for the rows shown), and a text filter over the row labels. The toggles have no name, so only the cells are posted; a changed cell fires
    // "change" so the form knows it has unsaved changes. Rows and columns are found by position, so the cells need no extra attributes.
    function tools(table) {
        var group = table.closest('fieldset') || table.parentNode;
        var filter = group.querySelector('[data-pems-matrix-filter]');
        var rows = Array.prototype.slice.call(table.tBodies.length ? table.tBodies[0].rows : []);
        function cells(tr) { return Array.prototype.slice.call(tr.querySelectorAll('td input[type="checkbox"]')).filter(function (c) { return !c.disabled; }); }
        function shown() { return rows.filter(function (tr) { return !tr.hidden; }); }
        function column(index) { return shown().map(function (tr) { var td = tr.children[index]; return td && td.querySelector('input[type="checkbox"]'); }).filter(function (c) { return c && !c.disabled; }); }
        function show(toggle, list) {
            var on = list.filter(function (c) { return c.checked; }).length;
            toggle.checked = list.length > 0 && on === list.length;
            toggle.indeterminate = on > 0 && on < list.length;
        }
        function sync() {
            rows.forEach(function (tr) { var t = tr.querySelector('[data-pems-matrix-row]'); if (t) show(t, cells(tr)); });
            table.querySelectorAll('[data-pems-matrix-col]').forEach(function (t) { var th = t.closest('th'); show(t, column(Array.prototype.indexOf.call(th.parentNode.children, th))); });
        }
        function set(list, value) {
            list.forEach(function (c) { if (c.checked !== value) { c.checked = value; c.dispatchEvent(new Event('change', { bubbles: true })); } });
        }
        table.addEventListener('change', function (e) {
            var t = e.target;
            if (t.hasAttribute('data-pems-matrix-row')) set(cells(t.closest('tr')), t.checked);
            else if (t.hasAttribute('data-pems-matrix-col')) { var th = t.closest('th'); set(column(Array.prototype.indexOf.call(th.parentNode.children, th)), t.checked); }
            sync();
        });
        if (filter) filter.addEventListener('input', function () {
            var q = filter.value.trim().toLocaleLowerCase();
            rows.forEach(function (tr) { var head = tr.querySelector('th'); tr.hidden = q.length > 0 && (head ? head.textContent : '').toLocaleLowerCase().indexOf(q) < 0; });
            sync();
        });
        sync();
    }

    function attach(root) {
        if (root.dataset.pemsMatrixInit) return;
        root.dataset.pemsMatrixInit = '1';
        if (root.hasAttribute('data-pems-matrix-tools')) tools(root);
        var url = root.getAttribute('data-pems-matrix');
        if (!url) return;
        var status = root.querySelector('.pems-matrix__status');
        function say(kind) { if (status) status.textContent = status.getAttribute('data-' + kind) || ''; }
        root.addEventListener('focusin', function (e) { var t = e.target; if (t.hasAttribute && t.hasAttribute('data-row')) t.setAttribute('data-before', t.value); });
        root.addEventListener('change', function (e) {
            var t = e.target;
            if (!t.hasAttribute || !t.hasAttribute('data-row')) return;
            var before = t.getAttribute('data-before') || '';
            say('saving');
            fetch(url, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json', 'RequestVerificationToken': token() },
                body: JSON.stringify({ row: t.getAttribute('data-row'), column: t.getAttribute('data-column'), value: t.value, id: t.getAttribute('data-id') || '' }) })
                .then(function (r) { if (!r.ok) throw new Error(String(r.status)); t.setAttribute('data-before', t.value); say('saved'); })
                .catch(function () { t.value = before; say('error'); });
        });
    }
    function scan(scope) { (scope || document).querySelectorAll('[data-pems-matrix]').forEach(attach); }
    window.PemsMatrix = { scan: scan };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { scan(); }); else scan();
})();
