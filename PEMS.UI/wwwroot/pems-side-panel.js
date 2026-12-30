// PEMS.UI side panel (<aside data-pems-side-panel="form keys" data-refresh="ids">): the forms it names open in the panel beside the work, not on a page of
// their own.
//  - A click on a link to one of the forms (also in a picture) reads the form's page and puts its form in the panel; a click that asks for a new tab is left
//    alone.
//  - The form is posted in the background. A form in the answer (a refusal with its errors, or the next step) is shown in the panel; any other answer is the
//    page after the save: the parts named in data-refresh are taken from it, the message is said in the panel, and the focus goes back to the link that
//    opened the form. With data-stay a save that leads to another page leaves the user here and the parts are read again.
//  - An action button (a form to /a/) inside such a part runs in place too, and window "pems:changed" reads the parts again (a card was moved); its
//    detail may say what follows (then). The focus stays where it was in a part that is read again, and a list stays scrolled and unfolded as it was.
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

    function wordsOf(text) { return (text || '').split(' ').filter(Boolean); }

    /** What a panel does with the answer to a post: show the form in it, or take the parts of the page after the save. */
    function nextStep(url, hasForm, here) {
        var path = new URL(url, here).pathname;
        return hasForm && formKey(path) ? 'form' : 'page';
    }

    /**
     * The page to read again after a save: the page the user is on, with its open tab, and what the answer adds ("published"); '' when the save leads to
     * another page or another record.
     */
    function pageAfter(answer, here) {
        var h = new URL(here), a = new URL(answer, h);
        if (a.pathname !== h.pathname) return '';
        var other = Array.from(a.searchParams).some(function (p) { return h.searchParams.has(p[0]) && h.searchParams.get(p[0]) !== p[1]; });
        if (other) return '';
        a.searchParams.forEach(function (value, name) { h.searchParams.set(name, value); });
        return h.pathname + h.search;
    }

    function plainClick(e) { return e.button === 0 && !e.metaKey && !e.ctrlKey && !e.shiftKey && !e.altKey; }

    // ---- one panel `p`: its elements, the forms it takes, the address of the form shown (opened) and the number of the last request (asked) for a form and for the parts

    function panelParts(panel) {
        var heading = panel.querySelector('.pems-side__title');
        return {
            panel: panel, heading: heading, restingTitle: heading.textContent, opened: '', asked: { form: 0, parts: 0 }, saving: Promise.resolve(),
            stay: panel.hasAttribute('data-stay'), forms: wordsOf(panel.getAttribute('data-pems-side-panel')), partIds: wordsOf(panel.getAttribute('data-refresh')),
            body: panel.querySelector('[data-pems-side-body]'), empty: panel.querySelector('[data-pems-side-empty]'),
            status: panel.querySelector('[data-pems-side-status]'), close: panel.querySelector('[data-pems-side-close]')
        };
    }

    function panelText(p, name) { return p.panel.getAttribute('data-text-' + name); }
    function sayPanel(p, name, text) { p.status.textContent = text || panelText(p, name) || ''; }

    /** The parts of the page that show what the forms change. */
    function partsOf(p) { return p.partIds.map(function (id) { return document.getElementById(id); }).filter(Boolean); }
    function linksTo(part, href) {
        return Array.prototype.filter.call(part.querySelectorAll('a[href]'), function (a) { return a.getAttribute('href') === href; });
    }

    /** Marks the links that open the form in the panel. */
    function markCurrent(p) {
        document.querySelectorAll('[data-pems-side-current]').forEach(function (a) { a.removeAttribute('data-pems-side-current'); });
        if (p.opened) partsOf(p).forEach(function (part) { linksTo(part, p.opened).forEach(function (a) { a.setAttribute('data-pems-side-current', ''); }); });
    }

    function focusOn(part, href) {
        var link = linksTo(part, href)[0];
        if (link) link.focus();
        return !!link;
    }

    function backTo(p, href) { if (!partsOf(p).some(function (part) { return focusOn(part, href); })) p.heading.focus(); }

    // ---- the form in the panel

    function panelState(p) { var form = p.body.querySelector('form.pems-form'); return form && form.pemsFormState; }
    function isChanged(p) { var state = panelState(p); return !!state && state.changes !== state.saved; }

    /** Asks before a changed form is left; true when it may go. */
    function mayLeave(p) { return isChanged(p) ? window.PemsDialog.confirm(panelText(p, 'discard'), { tone: 'danger' }) : Promise.resolve(true); }

    function clearChanges(p) {
        var state = panelState(p);
        if (state) state.saved = state.changes;   // left on purpose: the leave guard has nothing to say
        p.body.replaceChildren();
    }

    function setOpen(p, on) {
        p.empty.hidden = on;
        p.close.hidden = !on;
        p.panel.classList.toggle('pems-side--open', on);
        markCurrent(p);
    }

    /** The panel without a form. */
    function rest(p) {
        clearChanges(p);
        p.opened = '';
        p.heading.textContent = p.restingTitle;
        setOpen(p, false);
    }

    function showForm(p, doc, form, url) {
        clearChanges(p);
        var title = form.querySelector('.pems-form__title, h1, h2');
        if (title) { p.heading.textContent = title.textContent.trim(); title.hidden = true; }
        if (!form.getAttribute('action')) form.setAttribute('action', url);
        // what the scripts of the fields clone may stand beside the form in its page
        doc.querySelectorAll('template[data-pems-template]').forEach(function (t) {
            var name = t.getAttribute('data-pems-template');
            if (form.contains(t) || document.querySelector('template[data-pems-template="' + name + '"]')) return;
            p.body.appendChild(document.importNode(t, true));
        });
        var mine = document.importNode(form, true);
        p.body.appendChild(mine);
        setOpen(p, true);
        if (window.PemsForm) window.PemsForm.init(p.body);
        if (window.PemsFormDepends) window.PemsFormDepends.scan(p.body);
        var first = mine.querySelector('[aria-invalid="true"], [autofocus]') || mine.querySelector('input:not([type="hidden"]), select, textarea');
        (first || p.heading).focus();
    }

    // ---- requests: the answer is a page; null when it failed or a newer request was made

    function requestPage(p, url, options, what) {
        var line = what || 'form', mine = ++p.asked[line];   // a form that is opened does not stop the parts from being read again
        sayPanel(p, 'loading');
        p.panel.setAttribute('aria-busy', 'true');
        return window.PemsFetch.answer(url, options).then(function (r) {
            return r.text().then(function (html) { return { ok: r.ok, url: r.url, doc: new DOMParser().parseFromString(html, 'text/html') }; });
        }).then(function (answer) {
            p.panel.removeAttribute('aria-busy');
            if (mine !== p.asked[line]) return null;
            p.status.textContent = '';
            return answer;
        }).catch(function (e) {
            p.panel.removeAttribute('aria-busy');
            if (mine === p.asked[line]) sayPanel(p, 'failed');
            return e.status === 401 && !options ? { ok: false } : null;   // signed out while reading: the page itself leads to the sign-in
        });
    }

    function openInPanel(p, href) {
        return p.saving.then(function () { return mayLeave(p); }).then(function (yes) { return yes ? requestPage(p, href) : null; }).then(function (a) {
            if (!a) return;
            var form = a.ok && a.doc.querySelector('form.pems-form');
            if (!form) { location.assign(href); return; }   // signed out, refused or no form: the page itself says why
            p.opened = href;
            showForm(p, a.doc, form, a.url);
        });
    }

    var USED = 'a[href], button:not([disabled]), summary, input:not([type="hidden"]), select, textarea', SCROLLED = 'ol, ul';

    /** Where the focus is in a part: the address of a link, and its place among what can be used there; null when it is elsewhere. */
    function focusIn(part) {
        var active = document.activeElement;
        return part.contains(active) ? { href: active.getAttribute('href'), at: Array.prototype.indexOf.call(part.querySelectorAll(USED), active) } : null;
    }

    /** Puts the focus there again; on what took the place of a thing that is gone. */
    function focusAgain(part, was) {
        if (was.href && focusOn(part, was.href)) return;
        var all = part.querySelectorAll(USED), next = all[Math.min(was.at, all.length - 1)];
        if (next) next.focus();
    }

    function keepScroll(old, now) {
        var lists = now.querySelectorAll(SCROLLED);
        old.querySelectorAll(SCROLLED).forEach(function (list, i) { if (list.scrollLeft && lists[i]) lists[i].scrollLeft = list.scrollLeft; });
    }

    /** What was unfolded stays unfolded. */
    function keepOpen(old, now) {
        var folds = now.querySelectorAll('details');
        old.querySelectorAll('details').forEach(function (fold, i) { if (folds[i]) folds[i].open = fold.open; });
    }

    /** Takes the parts of the page from a newer copy of it; the focus stays on the same thing when it is still there. */
    function refreshParts(p, doc) {
        partsOf(p).forEach(function (old) {
            var now = doc.getElementById(old.id), focused = focusIn(old);
            if (!now) return;
            if (old.pemsGrid) { old.pemsGrid.reload(); return; }   // a grid reads its rows itself
            now = document.importNode(now, true);
            old.after(now);
            keepScroll(old, now);
            keepOpen(old, now);
            old.remove();
            if (window.PemsOverlay) window.PemsOverlay.init(now);   // its menus close on Escape again
            if (focused) focusAgain(now, focused);
        });
        markCurrent(p);
    }

    function reloadPage(p, message, url) {
        return requestPage(p, url || location.href, null, 'parts').then(function (a) {
            if (!a) return;
            if (!a.ok) { location.reload(); return; }
            refreshParts(p, a.doc);
            if (message) sayPanel(p, '', message);
        });
    }

    function saveForm(p, form, submitter) {
        var data = new FormData(form), from = p.opened;
        if (submitter && submitter.name) data.append(submitter.name, submitter.value);
        return requestPage(p, form.getAttribute('action'), { method: 'POST', body: data }).then(function (a) {
            if (!a) return;
            var answer = a.doc.querySelector('form.pems-form'), toast = a.doc.querySelector('.toast .toast-body');
            if (nextStep(a.url, !!answer, location.href) === 'form') { showForm(p, a.doc, answer, a.url); return; }
            if (!a.ok) { sayPanel(p, 'failed'); return; }
            var said = (toast && toast.textContent.trim()) || panelText(p, 'saved'), again = pageAfter(a.url, location.href);
            var elsewhere = new URL(a.url, location.href).pathname !== location.pathname;
            if (elsewhere && p.stay) again = location.href;
            if (again) { rest(p); reloadPage(p, said, again).then(function () { if (!p.opened) backTo(p, from); }); return; }   // not out of a form opened meanwhile
            if (!elsewhere || !p.partIds.some(function (id) { return a.doc.getElementById(id); })) { location.assign(a.url); return; }   // the save leads to another page
            rest(p);
            refreshParts(p, a.doc);
            backTo(p, from);
            sayPanel(p, 'saved', said);
        });
    }

    /** A part of the page may change only while no changed form stands open: the form is of a place the change could move. */
    function mayChange(p) {
        if (isChanged(p)) sayPanel(p, 'unsaved');
        return !isChanged(p);
    }

    /** An action button of a refreshed part: posted as the page would post it, the answer read as JSON. */
    function postAction(p, form) {
        if (!mayChange(p)) return;
        window.PemsFetch.answer(form.getAttribute('action'), { method: 'POST', body: new FormData(form), headers: { 'Accept': 'application/json' } })
            .then(function (r) { return r.json(); })
            .then(function (a) {
                if (!a.ok) { sayPanel(p, 'failed', a.error); return; }
                if (!isChanged(p)) rest(p);
                return reloadPage(p, a.message || panelText(p, 'saved'));
            })
            .catch(function () { sayPanel(p, 'failed'); });
    }

    function attachPanel(panel) {
        if (panel.pemsSidePanel) return;
        panel.pemsSidePanel = true;
        var p = panelParts(panel);

        // capture phase: before the shared form dialog and the page's own links
        document.addEventListener('click', function (e) {
            var a = e.target.closest ? e.target.closest('a[href]') : null;
            if (!a || !plainClick(e) || a.getAttribute('target') === '_blank' || p.forms.indexOf(formKey(a.getAttribute('href'))) < 0) return;
            e.preventDefault();
            e.stopImmediatePropagation();
            openInPanel(p, a.getAttribute('href'));
        }, true);

        document.addEventListener('submit', function (e) {
            var form = e.target, inPanel = p.body.contains(form);
            if (e.defaultPrevented) return;
            var inPart = (form.getAttribute('action') || '').indexOf('/a/') === 0 && partsOf(p).some(function (part) { return part.contains(form); });
            if (!inPanel && !inPart) return;
            e.preventDefault();
            if (!inPanel) { postAction(p, form); return; }
            p.saving = saveForm(p, form, e.submitter).catch(function () { sayPanel(p, 'failed'); });   // another form opens after its answer
        });

        p.close.addEventListener('click', function () {
            var from = p.opened;
            mayLeave(p).then(function (yes) { if (yes) { rest(p); backTo(p, from); } });
        });
        panel.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !p.close.hidden && !e.defaultPrevented) p.close.click(); });
        window.addEventListener('pems:changing', function (e) { if (!mayChange(p)) e.preventDefault(); });
        window.addEventListener('pems:changed', function (e) {
            var detail = e.detail || {};
            if (!isChanged(p)) rest(p);   // the place it was opened for may have moved
            reloadPage(p, detail.message).then(function () { if (detail.then) detail.then(); });
        });
    }

    function startPanels() {
        function scanPanels() { document.querySelectorAll('[data-pems-side-panel]').forEach(attachPanel); }
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', scanPanels); else scanPanels();
    }

    return { formKey: formKey, next: nextStep, pageAfter: pageAfter, focusIn: focusIn, focusAgain: focusAgain, attach: attachPanel, start: startPanels };
});
