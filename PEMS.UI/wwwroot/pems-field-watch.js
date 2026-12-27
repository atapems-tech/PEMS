// PEMS.UI field suggestion and check: a field that asks a data source about its text. The field component writes
// <input data-pems-watch='{"suggest":{source,fill,labelField,ambiguous},"check":{source,columns,toneField,tones,found,empty}}'>; this script, once the user
// stops typing (450 ms), reads the data sources (local /d/ addresses; {value} is the field's text, {name} another field of the form) and shows the answer
// in a box under the field. A late answer for older text is dropped.
//  - suggest: one item fills the fields named in fill (field name to a value of the item); several are shown as candidates under the ambiguous note, a pick
//    fills.
//  - check: read only; the items are lines of the named columns in the tone of their toneField value, under the found text ({0} the count), or the empty text.
//    It also runs again when a field named in its source changes, and at once for a field that already has a value.
//  - suggest.firstLine (a text area): only the first line is the typed text, and only a change of that line asks again.
// The markup is the field's fw-* script templates, rendered only next to a field that has a suggestion or a check; texts come from the definition.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, text = Dom.text, valueOf = Dom.valueOf;

    var DELAY_MS = 450;
    var TONES = /^(success|danger|warning|info)$/;
    var PLACEHOLDER = /\{([A-Za-z][A-Za-z0-9]*)\}/g;

    // the suggestions and checks of a field read stored data sources only
    function isSource(href) { return typeof href === 'string' && href.indexOf('/d/') === 0; }

    // a named control of the form (a radio group or a list of check boxes is not a single value and is left out)
    function control(form, name) {
        var c = form && form.elements ? form.elements.namedItem(name) : null;
        return c && c.tagName ? c : null;
    }

    function address(source, input, value) {
        return source.replace(PLACEHOLDER, function (m, name) {
            if (name === 'value') return encodeURIComponent(text(value).trim());
            var c = control(input.form, name);
            return encodeURIComponent(c ? text(c.value).trim() : '');
        });
    }

    function namesIn(source) {
        var names = [];
        source.replace(PLACEHOLDER, function (m, name) { if (name !== 'value' && names.indexOf(name) < 0) names.push(name); return m; });
        return names;
    }

    function items(url) { return Dom.getJson(url).then(function (d) { return d && Array.isArray(d.items) ? d.items : []; }); }

    // ---- one field `w`: its suggestion, its check, and the box under it

    /** Puts the values of an item into the other fields of the form; their own scripts hear of it. */
    function fill(w, item) {
        var targets = w.suggest.fill || {};
        Object.keys(targets).forEach(function (target) {
            var c = control(w.input.form, target);
            if (!c || c === w.input) return;
            c.value = text(valueOf(item, targets[target]));
            c.dispatchEvent(new Event('input', { bubbles: true }));
            c.dispatchEvent(new Event('change', { bubbles: true }));
        });
    }

    function showSuggestion(w, found) {
        if (found.length === 1) fill(w, found[0]);
        if (found.length < 2) return;
        var part = tpl('fw-suggest', { note: Dom.fmt(w.suggest.ambiguous, found.length) }), list = Dom.slot(part, 'list');
        var label = w.suggest.labelField || Object.values(w.suggest.fill || {})[0];
        found.slice(0, 10).forEach(function (item) {
            var pick = tpl('fw-pick', { text: text(valueOf(item, label)) });
            pick.addEventListener('click', function () {
                fill(w, item);
                part.remove();
                w.box.hidden = !w.box.firstChild;
            });
            list.appendChild(pick);
        });
        w.box.appendChild(part);
    }

    function lineOf(check, item) {
        var columns = check.columns && check.columns.length ? check.columns : Object.keys(item).slice(0, 3);
        var line = tpl('fw-line', { text: columns.map(function (k) { return text(valueOf(item, k)); }).filter(Boolean).join(' · ') });
        var tone = check.toneField && check.tones ? check.tones[text(valueOf(item, check.toneField))] : '';
        if (TONES.test(tone || '')) line.classList.add('text-' + tone);
        return line;
    }

    function showCheck(w, found) {
        var part = tpl('fw-check'), check = w.check;
        if (found.length) {
            var lines = tpl('fw-lines');
            if (check.found) part.appendChild(tpl('fw-note', { text: Dom.fmt(check.found, found.length) }));
            found.slice(0, 20).forEach(function (item) { lines.appendChild(lineOf(check, item)); });
            part.appendChild(lines);
        } else if (check.empty) part.appendChild(tpl('fw-note', { text: { text: text(check.empty), addClass: 'text-success' } }));
        if (part.firstChild) w.box.appendChild(part);
    }

    /** What the user typed; with firstLine only the first line of a text area. */
    function typed(w) { var v = text(w.input.value); return w.firstLine ? v.split(/\r?\n/)[0] : v; }

    function run(w) {
        var mine = ++w.seq, value = typed(w);
        function ask(part) { return part ? items(address(part.source, w.input, value)).catch(function () { return null; }) : null; }
        if (!value.trim()) { w.box.textContent = ''; w.box.hidden = true; return; }
        Promise.all([ask(w.suggest), ask(w.check)]).then(function (answers) {
            if (mine !== w.seq) return;   // the text changed meanwhile: this answer is old
            w.box.textContent = '';
            if (answers[0]) showSuggestion(w, answers[0]);
            if (answers[1]) showCheck(w, answers[1]);
            w.box.hidden = !w.box.firstChild;
        });
    }

    function schedule(w) { clearTimeout(w.timer); w.timer = setTimeout(function () { run(w); }, DELAY_MS); }

    function attach(input) {
        if (input.pemsWatch) return;
        var cfg;
        try { cfg = JSON.parse(input.getAttribute('data-pems-watch') || '{}'); } catch (e) { return; }
        function usable(part) { return part && isSource(part.source) ? part : null; }
        var w = { input: input, suggest: usable(cfg.suggest), check: usable(cfg.check), timer: null, seq: 0 };
        if (!w.suggest && !w.check) return;
        input.pemsWatch = true;
        w.firstLine = !!(w.suggest && w.suggest.firstLine);
        w.box = tpl('fw-box');
        input.parentNode.insertBefore(w.box, input.nextSibling);

        var lastLine = typed(w);
        function changed() {
            if (w.firstLine && typed(w) === lastLine) return;   // a change below the first line asks nothing
            lastLine = typed(w);
            schedule(w);
        }
        input.addEventListener('input', changed);
        input.addEventListener('change', changed);
        if (!w.check) return;
        namesIn(w.check.source).forEach(function (name) {
            var c = control(input.form, name);
            if (c && c !== input) c.addEventListener('change', function () { schedule(w); });
        });
        if (text(input.value).trim()) schedule(w);   // an edit form shows the check of the value it opens with
    }

    // a form opened later (the shared form dialog) gets its suggestions and checks too
    window.PemsFieldWatch = { init: Dom.mount('[data-pems-watch]', attach) };
})();
