// PEMS.UI form side panel (SCRUM-995, TB-10: the baseline register-incoming side panel as a generic input of every form). The form component writes
// <div data-pems-form-panels> with one tab pane per panel: data-pems-panel="files|rows", data-pems-panel-field names the field that feeds it.
//  - files: the files chosen in that file field are previewed in the browser (object URLs; a pdf in a frame, an image as an image, any other file by
//    its name and size). Nothing is uploaded until the form is posted.
//  - rows: when the field's value changes, the local data source data-pems-panel-source ({value} takes the value, encoded) is read ({ items }) and each
//    item is listed by data-pems-panel-label and data-pems-panel-sub, as a link to data-pems-panel-href ({name} takes a value of the item) when given.
// SCRUM-1022: the markup is the form's panel-* script templates (pems-template.js), rendered only inside a form that has panels.
// The empty text of a pane shows while it has nothing to show. Listeners are delegated, so a form opened in the shared dialog works the same way.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, text = Dom.text, valueOf = Dom.valueOf, isLocal = Dom.isLocal;

    var urls = new WeakMap();   // pane -> object URLs it made (revoked when the files change)
    var seq = new WeakMap();    // pane -> number of the last read (an older answer is dropped)

    function sizeText(n) {
        if (n < 1024) return n + ' B';
        if (n < 1024 * 1024) return Math.round(n / 1024) + ' KB';
        return (n / 1024 / 1024).toFixed(1) + ' MB';
    }

    function fileKind(file) {
        var type = (file.type || '').toLowerCase();
        if (type === 'application/pdf' || /\.pdf$/i.test(file.name)) return 'pdf';
        if (/^image\/(png|jpe?g|gif|webp)$/.test(type)) return 'image';
        return 'other';
    }

    function showNodes(pane, nodes) {
        var list = pane.querySelector('[data-pems-panel-list]');
        var empty = pane.querySelector('[data-pems-panel-empty]');
        if (!list) return;
        list.textContent = '';
        nodes.forEach(function (n) { list.appendChild(n); });
        if (empty) empty.hidden = nodes.length > 0;
    }

    function fieldOf(form, name) {
        return form.querySelector('[name="' + (window.CSS && CSS.escape ? CSS.escape(name) : name) + '"]');
    }

    function renderFiles(form, pane) {
        (urls.get(pane) || []).forEach(function (u) { URL.revokeObjectURL(u); });
        var made = [];
        var input = fieldOf(form, pane.getAttribute('data-pems-panel-field'));
        var files = input && input.files ? Array.prototype.slice.call(input.files) : [];
        var nodes = files.map(function (file) {
            var box = tpl('panel-file', { name: file.name, size: sizeText(file.size) });
            var kind = fileKind(file);
            if (kind !== 'other') {
                var url = URL.createObjectURL(file);
                made.push(url);
                var view = tpl(kind === 'pdf' ? 'panel-pdf' : 'panel-image');
                view.src = url;
                if (kind === 'pdf') view.title = file.name; else view.alt = file.name;
                box.insertBefore(view, box.firstChild);
            }
            return box;
        });
        urls.set(pane, made);
        showNodes(pane, nodes);
    }

    function renderRows(form, pane) {
        var field = fieldOf(form, pane.getAttribute('data-pems-panel-field'));
        var source = pane.getAttribute('data-pems-panel-source');
        var value = field ? field.value : '';
        var mine = (seq.get(pane) || 0) + 1;
        seq.set(pane, mine);
        if (!value || !isLocal(source)) { showNodes(pane, []); return; }
        var url = source.split('{value}').join(encodeURIComponent(value));
        pane.setAttribute('aria-busy', 'true');
        Dom.getJson(url)
            .then(function (data) {
                if (seq.get(pane) !== mine) return;
                var labelName = pane.getAttribute('data-pems-panel-label');
                var subName = pane.getAttribute('data-pems-panel-sub');
                var hrefTemplate = pane.getAttribute('data-pems-panel-href');
                var items = data && Array.isArray(data.items) ? data.items : [];
                var nodes = items.map(function (item) {
                    var label = text(valueOf(item, labelName));
                    var href = (hrefTemplate || '').replace(/\{([A-Za-z][A-Za-z0-9]*)\}/g, function (_, name) {
                        return encodeURIComponent(text(valueOf(item, name)));
                    });
                    var sub = subName ? text(valueOf(item, subName)) : '';
                    var row = tpl('panel-row', { label: label, sub: sub || null });
                    if (isLocal(href)) {
                        var link = tpl('panel-link');
                        link.textContent = label;
                        link.href = href;
                        var plain = row.querySelector('[data-slot="label"]');
                        row.replaceChild(link, plain);
                    }
                    return row;
                });
                if (nodes.length) {
                    var ul = tpl('panel-rows');
                    nodes.forEach(function (n) { ul.appendChild(n); });
                    showNodes(pane, [ul]);
                } else showNodes(pane, []);
            })
            .catch(function () { if (seq.get(pane) === mine) showNodes(pane, []); })
            .then(function () { if (seq.get(pane) === mine) pane.removeAttribute('aria-busy'); });
    }

    function renderPanel(form, pane) {
        if (pane.getAttribute('data-pems-panel') === 'files') renderFiles(form, pane); else renderRows(form, pane);
    }

    function panesOf(form, name) {
        return Array.prototype.filter.call(form.querySelectorAll('[data-pems-form-panels] [data-pems-panel]'), function (pane) {
            return name === undefined || pane.getAttribute('data-pems-panel-field') === name;
        });
    }

    function initPanels(root) {
        root = root || document;
        var forms = root.querySelectorAll ? Array.prototype.slice.call(root.querySelectorAll('form')) : [];
        if (root.matches && root.matches('form')) forms.push(root);
        forms.forEach(function (form) { panesOf(form).forEach(function (pane) { renderPanel(form, pane); }); });
    }

    function start() {
        initPanels();
        // a form opened later (the shared form dialog) fills its panes too (SCRUM-996)
        new MutationObserver(function (mutations) {
            mutations.forEach(function (m) {
                m.addedNodes.forEach(function (n) {
                    if (n.nodeType === 1 && (n.matches('form') || n.querySelector('[data-pems-form-panels]'))) initPanels(n.closest('form') || n);
                });
            });
        }).observe(document.body, { childList: true, subtree: true });
    }

    document.addEventListener('change', function (e) {
        var target = e.target;
        var form = target && target.form;
        if (!form || !target.name) return;
        panesOf(form, target.name).forEach(function (pane) { renderPanel(form, pane); });
    });

    window.PemsFormPanels = { init: initPanels };
    Dom.ready(start);
})();
