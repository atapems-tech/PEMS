// PEMS.UI slug field (SCRUM-1251, redesign W1-B, design §3.4d). Every definition and sub-object has a slug made from its English name; the field
// component writes it as a read-only input:
//   <input readonly data-pems-slug='{"from":"nameEn","check":{"url":"/...","scope":{"module":"module"},"taken":"..."}}'>
// While the item is a draft the slug follows the field named in "from" as it is typed (make() below; the server twin is Slug.FromName and
// tools/js-tests/slug-cases.json is run by both). With "check", once the name stops changing (400 ms) the page asks the local data source (SCRUM-1252:
// /d/slug-available?f.kind=eq:field, the url) with the filters f.slug=eq:<slug>, f.self=eq:<the slug the form opened with> and f.<argument>=eq:<value> for each
// "scope" entry (argument name to a field of the form). The first item of the answer is { available, suggestion, problem, message }: a slug that is not
// available is replaced by the free suggestion, and the "taken" text ({0} the taken slug, {1} the free one), or the server's message for another problem
// (a reserved slug), shows under the field. A late answer for an older slug is dropped. A published (frozen) slug field
// has no data-pems-slug, so nothing follows it. The note is the field's slug-note script template (pems-template.js); texts come from the field.
(function (root, factory) {
    if (typeof module === 'object' && module.exports) module.exports = factory();   // Node tests: the rule only
    else root.PemsSlug = factory(root.PemsDom);
})(typeof self !== 'undefined' ? self : this, function (Dom) {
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

    function equalsFilter(name, value) { return 'f.' + encodeURIComponent(name) + '=eq:' + encodeURIComponent(value); }

    // the data-source filters of the check: the slug, the item's own slug and the scope fields (an empty value is "not given")
    function checkAddress(check, form, slug, own) {
        var parts = [equalsFilter('slug', slug)];
        if (own) parts.push(equalsFilter('self', own));
        Object.keys(check.scope || {}).forEach(function (argument) {
            var c = Dom.control(form, check.scope[argument]);
            var value = c ? Dom.text(c.value).trim() : '';
            if (value) parts.push(equalsFilter(argument, value));
        });
        return check.url + (check.url.indexOf('?') < 0 ? '?' : '&') + parts.join('&');
    }

    function scopeFields(check) { var s = check.scope || {}; return Object.keys(s).map(function (k) { return s[k]; }); }

    function setSlug(input, value) {
        if (input.value === value) return false;
        input.value = value;
        input.dispatchEvent(new Event('input', { bubbles: true }));
        input.dispatchEvent(new Event('change', { bubbles: true }));
        return true;
    }

    /** The check of a slug on the server, with its note under the field: `later` asks after a pause, `forget` drops an answer on its way. */
    function checker(input, check) {
        var form = input.form, timer = null, seq = 0;
        var own = Dom.text(input.value);   // an edited draft keeps its own slug: it is not a sibling of itself
        var note = Dom.tpl('slug-note');
        input.parentNode.insertBefore(note, input.nextSibling);

        function showNote(message) {
            window.PemsTemplate.fill(note, { text: message });
            note.hidden = !message;
        }

        function run() {
            var mine = ++seq;
            var slug = Dom.text(input.value);
            if (!slug) { showNote(''); return; }
            Dom.getJson(checkAddress(check, form, slug, own))
                .then(function (d) {
                    if (mine !== seq) return;   // the name changed meanwhile: this answer is old
                    var answer = d && Array.isArray(d.items) ? d.items[0] : null;
                    if (!answer || answer.available !== false) { showNote(''); return; }
                    var free = isValid(answer.suggestion) && answer.suggestion !== slug ? answer.suggestion : '';
                    var reason = answer.problem && answer.problem !== 'taken' ? Dom.text(answer.message) : '';
                    showNote(reason || (free ? Dom.fmt(check.taken, slug, free) : Dom.text(answer.message)));
                    if (free) setSlug(input, free);
                })
                .catch(function () { if (mine === seq) showNote(''); });   // no answer: the server checks again on save
        }

        return {
            later: function () { clearTimeout(timer); timer = setTimeout(run, DELAY_MS); },
            forget: function () { ++seq; showNote(''); }
        };
    }

    function attachSlug(input) {
        if (input.pemsSlug) return;
        var cfg;
        try { cfg = JSON.parse(input.getAttribute('data-pems-slug') || '{}'); } catch (e) { return; }
        var source = Dom.control(input.form, cfg.from);
        if (source === input) source = null;
        var check = cfg.check && Dom.isLocal(cfg.check.url) ? cfg.check : null;
        if (!source && !check) return;
        input.pemsSlug = true;
        var checked = check && checker(input, check);

        function followSource() {
            if (!setSlug(input, make(source.value)) || !checked) return;
            checked.forget();          // an answer for the slug before this one is old now
            checked.later();
        }

        if (source) {
            source.addEventListener('input', followSource);
            source.addEventListener('change', followSource);
            if (!Dom.text(input.value) && Dom.text(source.value)) followSource();   // a new form opened with a name already in it
        }
        if (check) {
            scopeFields(check).forEach(function (name) {
                var c = Dom.control(input.form, name);
                if (c && c !== input) c.addEventListener('change', checked.later);   // another parent: the same slug may be free or taken there
            });
        }
    }

    return {
        make: make, isValid: isValid, max: MAX, lead: LEAD,
        init: Dom && Dom.mount('[data-pems-slug]', attachSlug)   // a form opened later (the shared form dialog) gets its slug fields too
    };
});
