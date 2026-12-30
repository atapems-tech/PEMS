// PEMS.UI field suggestion and check: a field that asks a data source about its text. The field component writes
// <input data-pems-watch='{"suggest":{source,fill,labelField,ambiguous},"check":{source,columns,toneField,tones,found,empty},"failed"}'>; this script, once the user
// stops typing (450 ms), reads the data sources (local /d/ addresses; {value} is the field's text, {name} another field of the form) and shows the answer
// in a box under the field. A late answer for older text is dropped, and no answer at all is said (failed).
//  - suggest: one item fills the fields named in fill (field name to a value of the item); several are shown as candidates under the ambiguous note, a pick
//    fills. A newer text without its one item takes back what an older one filled. With the field itself in fill, only the item whose text stands there
//    fills on its own; every other one is a candidate, and a pick writes that text too.
//  - check: read only; the items are lines of the named columns in the tone of their toneField value, under the found text ({0} the count, "20+" when there are
//    more than the answer holds) or the empty text.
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

    function filledSource(source, input, value) {
        return source.replace(PLACEHOLDER, function (m, name) {
            if (name === 'value') return encodeURIComponent(text(value).trim());
            var c = Dom.control(input.form, name);
            return encodeURIComponent(c ? text(c.value).trim() : '');
        });
    }

    function namesIn(source) {
        var names = [];
        source.replace(PLACEHOLDER, function (m, name) { if (name !== 'value' && names.indexOf(name) < 0) names.push(name); return m; });
        return names;
    }

    // ---- one field `w`: its suggestion, its check, and the box under it

    function put(c, value) {
        if (window.PemsDate) window.PemsDate.setValue(c, value); else c.value = value;   // a Jalali date shows it too
        c.dispatchEvent(new Event('input', { bubbles: true }));
        c.dispatchEvent(new Event('change', { bubbles: true }));
    }

    /** Gives the fields back what they had before the suggestion of an older text; a value the user chose since stays. */
    function takeBack(w) {
        w.filled.forEach(function (f) { if (f.control.value === f.value) put(f.control, f.before); });
        w.filled = [];
    }

    /** Puts the values of an item into the other fields of the form; their own scripts hear of it. */
    function fillTargets(w, item) {
        var targets = w.suggest.fill || {}, older = w.filled;
        w.filled = [];
        Object.keys(targets).forEach(function (target) {
            var c = Dom.control(w.input.form, target);
            if (!c || c === w.input) return;
            var same = older.filter(function (f) { return f.control === c && f.value === c.value; })[0], before = same ? same.before : c.value;
            put(c, text(valueOf(item, targets[target])));
            w.filled.push({ control: c, before: before, value: c.value });
        });
    }

    function showSuggestion(w, found) {
        var own = (w.suggest.fill || {})[w.input.name], typed = typedText(w).trim().toLowerCase();
        var sure = own ? found.filter(function (item) { return text(valueOf(item, own)).toLowerCase() === typed; }) : found;
        if (sure.length === 1) { fillTargets(w, sure[0]); return; }
        takeBack(w);
        if (!found.length) return;
        var part = tpl('fw-suggest', { note: Dom.fmt(w.suggest.ambiguous, found.length) }), list = Dom.slot(part, 'list');
        var label = w.suggest.labelField || Object.values(w.suggest.fill || {})[0];
        found.slice(0, 10).forEach(function (item) {
            var pick = tpl('fw-pick', { text: text(valueOf(item, label)) });
            pick.addEventListener('click', function () {
                fillTargets(w, item);
                w.filled = [];   // chosen by the user: it stays
                if (own) put(w.input, text(valueOf(item, own)));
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

    function showCheck(w, found, total) {
        var part = tpl('fw-check'), check = w.check;
        if (found.length) {
            var lines = tpl('fw-lines');
            var count = total > found.length ? Dom.fmt('{0}+', found.length) : found.length;
            if (check.found) part.appendChild(tpl('fw-note', { text: Dom.fmt(check.found, count) }));
            found.slice(0, 20).forEach(function (item) { lines.appendChild(lineOf(check, item)); });
            part.appendChild(lines);
        } else if (check.empty) part.appendChild(tpl('fw-note', { text: { text: text(check.empty), addClass: 'text-success' } }));
        if (part.firstChild) w.box.appendChild(part);
    }

    /** What the user typed; with firstLine only the first line of a text area. */
    function typedText(w) { var v = text(w.input.value); return w.firstLine ? v.split(/\r?\n/)[0] : v; }

    function runWatch(w) {
        var mine = w.seq, value = typedText(w);
        function askPart(part) { return part ? Dom.getJson(filledSource(part.source, w.input, value)).catch(function () { return null; }) : null; }
        if (!value.trim()) { takeBack(w); w.box.textContent = ''; w.box.hidden = true; return; }
        Promise.all([askPart(w.suggest), askPart(w.check)]).then(function (answers) {
            if (mine !== w.seq) return;   // the text changed meanwhile: this answer is old
            w.box.textContent = '';
            if (w.suggest) showSuggestion(w, answers[0] ? answers[0].items || [] : []);
            if (answers[1]) showCheck(w, answers[1].items || [], answers[1].total);
            if (w.suggest && !answers[0] || w.check && !answers[1]) w.box.appendChild(tpl('fw-note', { text: w.failed }));
            w.box.hidden = !w.box.firstChild;
        });
    }

    function scheduleWatch(w) { w.seq++; clearTimeout(w.timer); w.timer = setTimeout(function () { runWatch(w); }, DELAY_MS); }

    function watchField(input) {
        if (input.pemsWatch) return;
        var cfg;
        try { cfg = JSON.parse(input.getAttribute('data-pems-watch') || '{}'); } catch (e) { return; }
        function usable(part) { return part && isSource(part.source) ? part : null; }
        var w = { input: input, suggest: usable(cfg.suggest), check: usable(cfg.check), failed: text(cfg.failed), filled: [], timer: null, seq: 0 };
        if (!w.suggest && !w.check) return;
        input.pemsWatch = true;
        w.firstLine = !!(w.suggest && w.suggest.firstLine);
        w.box = tpl('fw-box');
        input.parentNode.insertBefore(w.box, input.nextSibling);

        var lastLine = typedText(w);
        function onChanged() {
            if (w.firstLine && typedText(w) === lastLine) return;   // a change below the first line asks nothing
            lastLine = typedText(w);
            scheduleWatch(w);
        }
        input.addEventListener('input', onChanged);
        input.addEventListener('change', onChanged);
        if (!w.check) return;
        namesIn(w.check.source).forEach(function (name) {
            var c = Dom.control(input.form, name);
            if (c && c !== input) c.addEventListener('change', function () { scheduleWatch(w); });
        });
        if (text(input.value).trim()) scheduleWatch(w);   // an edit form shows the check of the value it opens with
    }

    // a form opened later (the shared form dialog) gets its suggestions and checks too
    window.PemsFieldWatch = { init: Dom.mount('[data-pems-watch]', watchField) };
})();
