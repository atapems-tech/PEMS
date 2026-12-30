// PEMS.UI dependent select: <select data-pems-depends-on="parentField" data-pems-depends-source="data-source-key"
// data-pems-depends-arg="argName"> is written by the form field component.
// The select is rendered with the full list (what the server validates against). When the parent field has a value the choices are the rows of GET
// /d/{source}?f.{arg}={value} ({ items: [{ value, label }] });
// without a value the full list is back. The chosen value stays when it is still a choice; the stored one the form opens with stays in any case, until the
// parent field changes. No markup is written here other than <option> elements.
(function () {
    'use strict';

    var Dom = window.PemsDom;

    function rowsUrl(source, arg, value) {
        return '/d/' + encodeURIComponent(source) + '?pageSize=500&f.' + encodeURIComponent(arg) + '=' + encodeURIComponent(value);
    }

    /** Puts the choices in the list; the page hears of it only when the chosen value is another one afterwards. */
    function setOptions(select, items, keep) {
        var blank = select.querySelector('option[value=""]');
        select.textContent = '';
        if (blank) select.appendChild(blank);
        items.forEach(function (it) {
            var o = document.createElement('option');
            o.value = it.value; o.textContent = it.label;
            select.appendChild(o);
        });
        if (keep && Array.prototype.some.call(select.options, function (o) { return o.value === keep; })) select.value = keep;
        else select.value = '';
        if (select.value !== keep) select.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function attachDependent(select) {
        if (select.dataset.pemsDependsInit) return;
        select.dataset.pemsDependsInit = '1';
        var form = select.form || document;
        var parent = form.querySelector('[name="' + select.getAttribute('data-pems-depends-on') + '"]');
        var source = select.getAttribute('data-pems-depends-source');
        var arg = select.getAttribute('data-pems-depends-arg');
        if (!parent || !source || !arg) return;
        var full = Array.prototype.filter.call(select.options, function (o) { return o.value !== ''; })
            .map(function (o) { return { value: o.value, label: o.textContent }; });
        var token = 0;
        function refreshOptions(initial) {
            var chosen = select.value;
            var value = parent.value;
            var mine = ++token;
            var stored = initial && chosen ? full.filter(function (o) { return o.value === chosen; }) : [];
            function withStored(items) {
                return items.some(function (o) { return String(o.value) === chosen; }) ? items : items.concat(stored);
            }
            if (!value) { setOptions(select, full, chosen); return; }
            Dom.getJson(rowsUrl(source, arg, value))
                .then(function (data) { if (mine === token) setOptions(select, withStored((data && data.items) || []), chosen); })
                .catch(function () { if (mine === token) setOptions(select, full, chosen); });
        }
        parent.addEventListener('change', function () { refreshOptions(false); });
        refreshOptions(true);
    }

    function scanDependents(scope) { (scope || document).querySelectorAll('select[data-pems-depends-on]').forEach(attachDependent); }
    window.PemsFormDepends = { scan: scanDependents };
    Dom.ready(scanDependents);
})();
