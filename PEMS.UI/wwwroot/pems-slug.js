// PEMS.UI slug field (SCRUM-1251, redesign W1-B, design §3.4d). Every definition and sub-object has a slug made from its English name; the field
// component writes it as a read-only input:
//   <input readonly data-pems-slug='{"from":"nameEn","check":{"url":"/...","scope":{"module":"module"},"taken":"..."}}'>
// While the item is a draft the slug follows the field named in "from" as it is typed (make() below; the C# twin is PEMS.UI SlugRule.Make and
// tools/js-tests/slug-cases.json is run by both). With "check", once the name stops changing (400 ms) the page asks the local data source (SCRUM-1252:
// /d/slug-available?f.kind=eq:field, the url) with the filters f.slug=eq:<slug>, f.self=eq:<the slug the form opened with> and f.<argument>=eq:<value> for each
// "scope" entry (argument name to a field of the form). The first item of the answer is { available, suggestion, problem, message }: a slug that is not
// available is replaced by the free suggestion, and the "taken" text ({0} the taken slug, {1} the free one), or the server's message for another problem
// (a reserved slug), shows under the field. A late answer for an older slug is dropped. A published (frozen) slug field
// has no data-pems-slug, so nothing follows it. The note is the field's slug-note script template (pems-template.js); texts come from the field.
(function (root, factory) {
    if (typeof module === 'object' && module.exports) module.exports = factory();
    else { root.PemsSlug = factory(); root.PemsSlug.start(); }
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    var MAX = 60;
    var LEAD = 'x';
    var DELAY_MS = 400;
    var FORMAT = /^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$/;

    // The rule: A-Z lowercased (ASCII only, so no locale can change it), every run of other characters one '-', no dash at either end,
    // a letter first when it starts with a digit, cut to 60 with no dash left at the cut.
    function make(name) {
        var s = String(name === null || name === undefined ? '' : name)
            .replace(/[A-Z]+/g, function (m) { return m.toLowerCase(); })
            .replace(/[^a-z0-9]+/g, '-')
            .replace(/^-+|-+$/g, '');
        if (/^[0-9]/.test(s)) s = LEAD + s;
        if (s.length > MAX) s = s.slice(0, MAX).replace(/-+$/, '');
        return s;
    }

    function isValid(slug) { return typeof slug === 'string' && slug.length > 0 && slug.length <= MAX && FORMAT.test(slug); }

    function isLocal(href) { return typeof href === 'string' && href.charAt(0) === '/' && href.charAt(1) !== '/' && href.charAt(1) !== '\\'; }

    function text(v) { return v === null || v === undefined ? '' : String(v); }

    // a named control of the form (a radio group or a list of check boxes is not a single value and is left out)
    function control(form, name) {
        var c = form && form.elements && name ? form.elements.namedItem(name) : null;
        return c && c.tagName ? c : null;
    }

    function filter(name, value) { return 'f.' + encodeURIComponent(name) + '=eq:' + encodeURIComponent(value); }

    // the data-source filters of the check: the slug, the item's own slug and the scope fields (an empty value is "not given")
    function address(check, form, slug, own) {
        var parts = [filter('slug', slug)];
        if (own) parts.push(filter('self', own));
        Object.keys(check.scope || {}).forEach(function (argument) {
            var c = control(form, check.scope[argument]);
            var value = c ? text(c.value).trim() : '';
            if (value) parts.push(filter(argument, value));
        });
        return check.url + (check.url.indexOf('?') < 0 ? '?' : '&') + parts.join('&');
    }

    function scopeFields(check) { var s = check.scope || {}; return Object.keys(s).map(function (k) { return s[k]; }); }

    function attach(input) {
        if (input.pemsSlug) return;
        var cfg;
        try { cfg = JSON.parse(input.getAttribute('data-pems-slug') || '{}'); } catch (e) { return; }
        var form = input.form;
        var source = control(form, cfg.from);
        if (source === input) source = null;
        var check = cfg.check && isLocal(cfg.check.url) ? cfg.check : null;
        if (!source && !check) return;
        input.pemsSlug = true;

        var note = null, timer = null, seq = 0;
        var own = text(input.value);   // an edited draft keeps its own slug: it is not a sibling of itself
        if (check) {
            note = window.PemsTemplate.clone('slug-note');
            input.parentNode.insertBefore(note, input.nextSibling);
        }

        function show(message) {
            if (!note) return;
            window.PemsTemplate.fill(note, { text: message });
            note.hidden = !message;
        }

        function set(value) {
            if (input.value === value) return false;
            input.value = value;
            input.dispatchEvent(new Event('input', { bubbles: true }));
            input.dispatchEvent(new Event('change', { bubbles: true }));
            return true;
        }

        function run() {
            var mine = ++seq;
            var slug = text(input.value);
            if (!slug) { show(''); return; }
            fetch(address(check, form, slug, own), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
                .then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.json(); })
                .then(function (d) {
                    if (mine !== seq) return;   // the name changed meanwhile: this answer is old
                    var answer = d && Array.isArray(d.items) ? d.items[0] : null;
                    if (!answer || answer.available !== false) { show(''); return; }
                    var free = isValid(answer.suggestion) && answer.suggestion !== slug ? answer.suggestion : '';
                    var reason = answer.problem && answer.problem !== 'taken' ? text(answer.message) : '';
                    show(reason || (free ? text(check.taken).split('{0}').join(slug).split('{1}').join(free) : text(answer.message)));
                    if (free) set(free);
                })
                .catch(function () { if (mine === seq) show(''); });   // no answer: the server checks again on save
        }

        function schedule() { if (!check) return; clearTimeout(timer); timer = setTimeout(run, DELAY_MS); }

        function follow() {
            if (!set(make(source.value))) return;
            ++seq;          // an answer for the slug before this one is old now
            show('');
            schedule();
        }

        if (source) {
            source.addEventListener('input', follow);
            source.addEventListener('change', follow);
            if (!text(input.value) && text(source.value)) follow();   // a new form opened with a name already in it
        }
        if (check) {
            scopeFields(check).forEach(function (name) {
                var c = control(form, name);
                if (c && c !== input) c.addEventListener('change', schedule);   // another parent: the same slug may be free or taken there
            });
        }
    }

    function scan(root) {
        root = root || document;
        if (root.matches && root.matches('[data-pems-slug]')) attach(root);
        if (root.querySelectorAll) Array.prototype.forEach.call(root.querySelectorAll('[data-pems-slug]'), attach);
    }

    function start() {
        function go() {
            scan();
            // a form opened later (the shared form dialog) gets its slug fields too
            new MutationObserver(function (mutations) {
                mutations.forEach(function (m) { m.addedNodes.forEach(function (n) { if (n.nodeType === 1) scan(n); }); });
            }).observe(document.body, { childList: true, subtree: true });
        }
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', go); else go();
    }

    return { make: make, isValid: isValid, max: MAX, lead: LEAD, init: scan, start: start };
});
