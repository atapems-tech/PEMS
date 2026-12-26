// PEMS.UI side panel (SCRUM-1419, <aside data-pems-side-panel="form keys" data-refresh="ids">): the forms it names open in the panel beside the work, not on a page of their own.
//  - A click on a link to one of the forms (also in a picture) reads the form's page and puts its form in the panel; a click that asks for a new tab is left alone.
//  - The form is posted in the background. A form in the answer (a refusal with its errors, or the next step) is shown in the panel; any other answer is the page after the save: the parts named in
//    data-refresh are taken from it, the message is said in the panel, and the focus goes back to the link that opened the form.
//  - An action button (a form to /a/) inside such a part runs in place too, and window "pems:changed" reads the parts again (a card was moved).
// Without script, and for every other link, nothing changes. Texts are inputs on the panel.
(function (root, factory) {
    var api = factory();
    if (typeof module === 'object' && module.exports) module.exports = api;
    else { root.PemsSidePanel = api; api.start(); }
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    var FORM = /^\/f\/([^\/?#]+)/;

    /** The key of the form an address opens; '' for any other address. */
    function formKey(href) {
        var m = FORM.exec(href || '');
        return m ? decodeURIComponent(m[1]) : '';
    }

    function words(text) { return (text || '').split(' ').filter(Boolean); }

    /** What a panel does with the answer to a post: show the form in it, or take the parts of the page after the save. */
    function next(url, hasForm) {
        var path = new URL(url, 'http://localhost/').pathname;
        return hasForm && formKey(path) ? 'form' : 'page';
    }

    /** The page to read again after a save: the page the user is on, with its open tab, and what the answer adds ("published"); '' when the save leads to another page or another record. */
    function pageAfter(answer, here) {
        var a = new URL(answer, 'http://localhost/');
        var h = new URL(here, 'http://localhost/');
        if (a.pathname !== h.pathname) return '';
        var other = Array.from(a.searchParams).some(function (p) { return h.searchParams.has(p[0]) && h.searchParams.get(p[0]) !== p[1]; });
        if (other) return '';
        a.searchParams.forEach(function (value, name) { h.searchParams.set(name, value); });
        return h.pathname + h.search;
    }

    function plainClick(e) { return e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey; }

    function attach(panel) {
        if (panel.pemsSidePanel) return;
        panel.pemsSidePanel = true;
        var forms = words(panel.getAttribute('data-pems-side-panel'));
        var parts = words(panel.getAttribute('data-refresh'));
        var body = panel.querySelector('[data-pems-side-body]');
        var empty = panel.querySelector('[data-pems-side-empty]');
        var status = panel.querySelector('[data-pems-side-status]');
        var close = panel.querySelector('[data-pems-side-close]');
        var heading = panel.querySelector('.pems-side__title');
        var restingTitle = heading.textContent;
        var opened = '';     // the address of the form shown
        var asked = 0;       // only the last request counts

        function say(name, text) { status.textContent = text || panel.getAttribute('data-text-' + name) || ''; }

        function shown() { return body.querySelector('form.pems-form'); }

        function changed() {
            var form = shown();
            var state = form && form.pemsFormState;
            return !!state && state.changes !== state.saved;
        }

        /** Asks before a changed form is left; true when it may go. */
        function mayLeave() {
            if (!changed()) return Promise.resolve(true);
            return window.PemsDialog.confirm(panel.getAttribute('data-text-discard'), { tone: 'danger' });
        }

        function mark() {
            document.querySelectorAll('[data-pems-side-current]').forEach(function (a) { a.removeAttribute('data-pems-side-current'); });
            if (!opened) return;
            parts.forEach(function (id) {
                var part = document.getElementById(id);
                if (part) part.querySelectorAll('a[href]').forEach(function (a) { if (a.getAttribute('href') === opened) a.setAttribute('data-pems-side-current', ''); });
            });
        }

        function clear() {
            var form = shown();
            if (form && form.pemsFormState) form.pemsFormState.saved = form.pemsFormState.changes;   // left on purpose: the leave guard has nothing to say
            body.replaceChildren();
        }

        function rest() {
            clear();
            opened = '';
            heading.textContent = restingTitle;
            empty.hidden = false;
            close.hidden = true;
            panel.classList.remove('pems-side--open');
            mark();
        }

        function show(doc, form, url) {
            clear();
            var title = form.querySelector('.pems-form__title, h1, h2');
            if (title) { heading.textContent = title.textContent.trim(); title.hidden = true; }
            if (!form.getAttribute('action')) form.setAttribute('action', url);
            // what the scripts of the fields clone may stand beside the form in its page
            doc.querySelectorAll('template[data-pems-template]').forEach(function (t) {
                var name = t.getAttribute('data-pems-template');
                if (!form.contains(t) && !document.querySelector('template[data-pems-template="' + name + '"]')) body.appendChild(document.importNode(t, true));
            });
            var mine = document.importNode(form, true);
            body.appendChild(mine);
            empty.hidden = true;
            close.hidden = false;
            panel.classList.add('pems-side--open');
            if (window.PemsForm) window.PemsForm.init(body);
            if (window.PemsFormDepends) window.PemsFormDepends.scan(body);
            var first = mine.querySelector('[aria-invalid="true"], [autofocus]') || mine.querySelector('input:not([type="hidden"]), select, textarea');
            if (first) first.focus(); else heading.focus();
            mark();
        }

        function request(url, options) {
            var mine = ++asked;
            say('loading');
            panel.setAttribute('aria-busy', 'true');
            return fetch(url, Object.assign({ credentials: 'same-origin' }, options)).then(function (r) {
                return r.text().then(function (html) { return { ok: r.ok, url: r.url, doc: new DOMParser().parseFromString(html, 'text/html') }; });
            }).then(function (answer) {
                panel.removeAttribute('aria-busy');
                if (mine !== asked) return null;
                status.textContent = '';
                return answer;
            }).catch(function () {
                panel.removeAttribute('aria-busy');
                if (mine === asked) say('failed');
                return null;
            });
        }

        function open(href) {
            return mayLeave().then(function (yes) {
                if (!yes) return;
                return request(href).then(function (a) {
                    if (!a) return;
                    var form = a.ok && a.doc.querySelector('form.pems-form');
                    if (!form) { location.assign(href); return; }   // signed out, refused or no form: the page itself says why
                    opened = href;
                    show(a.doc, form, a.url);
                });
            });
        }

        /** Takes the parts of the page from a newer copy of it; the focus stays on the same thing when it is still there. */
        function refresh(doc) {
            parts.forEach(function (id) {
                var old = document.getElementById(id);
                var now = doc.getElementById(id);
                if (!old || !now) return;
                var at = old.contains(document.activeElement) ? document.activeElement : null;
                var href = at && at.getAttribute('href');
                now = document.importNode(now, true);
                old.replaceWith(now);
                if (href) focusOn(now, href);
            });
            mark();
        }

        function focusOn(part, href) {
            var same = Array.prototype.find.call(part.querySelectorAll('a[href]'), function (a) { return a.getAttribute('href') === href; });
            if (same) same.focus();
            return !!same;
        }

        function backTo(href) {
            var found = parts.some(function (id) { var part = document.getElementById(id); return !!part && focusOn(part, href); });
            if (!found) heading.focus();
        }

        function messageOf(doc) {
            var toast = doc.querySelector('.toast .toast-body');
            return toast ? toast.textContent.trim() : '';
        }

        function reload(message, url) {
            return request(url || location.href).then(function (a) {
                if (!a) return;
                if (!a.ok) { location.reload(); return; }
                refresh(a.doc);
                if (message) say('', message);
            });
        }

        function save(form, submitter) {
            var data = new FormData(form);
            if (submitter && submitter.name) data.append(submitter.name, submitter.value);
            var from = opened;
            return request(form.getAttribute('action'), { method: 'POST', body: data }).then(function (a) {
                if (!a) return;
                var answer = a.doc.querySelector('form.pems-form');
                if (next(a.url, !!answer) === 'form') { show(a.doc, answer, a.url); return; }
                if (!a.ok) { say('failed'); return; }
                var said = messageOf(a.doc) || panel.getAttribute('data-text-saved');
                var again = pageAfter(a.url, location.href);
                if (again) { rest(); return reload(said, again).then(function () { backTo(from); }); }
                if (!parts.some(function (id) { return a.doc.getElementById(id); })) { location.assign(a.url); return; }   // the save leads to another page
                rest();
                refresh(a.doc);
                backTo(from);
                say('saved', said);
            });
        }

        /** An action button of a refreshed part: posted as the page would post it, the answer read as JSON. */
        function run(form) {
            var data = new FormData(form);
            fetch(form.getAttribute('action'), { method: 'POST', body: data, credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
                .then(function (r) { return r.json(); })
                .then(function (a) {
                    if (!a.ok) { say('failed', a.error); return; }
                    if (!changed()) rest();
                    return reload(a.message || panel.getAttribute('data-text-saved'));
                })
                .catch(function () { say('failed'); });
        }

        // capture phase: before the shared form dialog and the page's own links
        document.addEventListener('click', function (e) {
            var a = e.target.closest ? e.target.closest('a[href]') : null;
            if (!a || !plainClick(e) || a.getAttribute('target') === '_blank') return;
            if (forms.indexOf(formKey(a.getAttribute('href'))) < 0) return;
            e.preventDefault();
            e.stopImmediatePropagation();
            open(a.getAttribute('href'));
        }, true);

        document.addEventListener('submit', function (e) {
            if (e.defaultPrevented) return;
            var form = e.target;
            if (body.contains(form)) { e.preventDefault(); save(form, e.submitter); return; }
            var inPart = parts.some(function (id) { var part = document.getElementById(id); return !!part && part.contains(form); });
            if (inPart && (form.getAttribute('action') || '').indexOf('/a/') === 0) { e.preventDefault(); run(form); }
        });

        close.addEventListener('click', function () {
            var from = opened;
            mayLeave().then(function (yes) { if (yes) { rest(); backTo(from); } });
        });
        panel.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !close.hidden && !e.defaultPrevented) close.click(); });
        window.addEventListener('pems:changed', function (e) { reload(e.detail && e.detail.message); });
    }

    function start() {
        function scan() { document.querySelectorAll('[data-pems-side-panel]').forEach(attach); }
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scan); else scan();
    }

    return { formKey: formKey, next: next, pageAfter: pageAfter, attach: attach, start: start };
});
