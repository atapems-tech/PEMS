// The one dialog script of PEMS.UI: native dialogs with their tabs and menus, the question before an action, and a page of this site in a dialog.
//
// Overlays, tabs and small page actions (window.PemsOverlay.init(scope) for parts added later):
//   [data-pems-open="#id"]      opens that <dialog>; [data-pems-row-key] is copied to dialog.dataset.rowKey, to every
//                               [data-pems-row-key-target] input value and sent in the "pems:dialog-open" event (detail.rowKey)
//   [data-pems-close]           closes the dialog it is in; a click on the backdrop and Escape close it (native <dialog>)
//   [data-pems-tabs]            tablist/tabpanel with arrow keys, Home and End;  [data-goto-tab="key"] opens that tab
//   [data-pems-menu]            <details> menu: closes on Escape and on an outside click
//   [data-pems-copy="text"]     copies text to the clipboard;  [data-pems-dismiss] removes its alert
//
// Questions (the texts are on <body data-pems-confirm-title / -ok / -cancel / -discard>):
//   data-pems-confirm="text"          on a button, link, input or form: asks first; OK continues the click or the submit, Cancel does nothing
//   data-pems-require="field"         on a button: that field of its form must be filled first (else it is marked is-invalid and focused)
//   data-pems-confirm-count="#id"     replaces {n} in the text by the text of that element (a live counter)
//   data-pems-confirm-tone="danger"   colour of the OK button (default primary);  data-pems-confirm-title="text" its own heading
//   PemsDialog.confirm with (text, { tone, title }) -> Promise<boolean>;  PemsDialog.alert with (text, { title }) -> Promise<void>
//
// Pages in a dialog:
//   a form that says "openIn": "dialog" (its key is in <body data-pems-dialog-forms>) and a link with data-pems-modal="1" open here, every other link on
//   its own page.  PemsDialog.openPage(href, title, opener, onDone) opens one from a script;  PemsDialog.plain(frame) hides the shell of a framed page.
(function () {
    'use strict';

    var Dom = window.PemsDom;

    function closest(e, selector) { return e.target.closest ? e.target.closest(selector) : null; }

    // ---- overlays

    function takeRowKey(dialog, key) {
        dialog.dataset.rowKey = key;
        dialog.querySelectorAll('[data-pems-row-key-target]').forEach(function (t) { t.value = key; });
    }

    function openDialog(dialog, opener) {
        var key = opener.getAttribute('data-pems-row-key');
        if (key !== null) takeRowKey(dialog, key);
        if (typeof dialog.showModal === 'function' && !dialog.open) dialog.showModal();
        dialog.dispatchEvent(new CustomEvent('pems:dialog-open', { bubbles: true, detail: { rowKey: key } }));
    }

    function firstTime(el) {
        if (el.dataset.pemsInit) return false;
        el.dataset.pemsInit = '1';
        return true;
    }

    // a click on the backdrop is a click on the dialog element itself, outside its panel
    function closesOnBackdrop(dialog, close) { dialog.addEventListener('click', function (e) { if (e.target === dialog) close(); }); }

    function initDialog(dialog) { if (firstTime(dialog)) closesOnBackdrop(dialog, function () { dialog.close(); }); }

    function selectTab(tabs, tab) {
        tabs.forEach(function (t) {
            var on = t === tab;
            t.setAttribute('aria-selected', on ? 'true' : 'false');
            t.tabIndex = on ? 0 : -1;
            var panel = document.getElementById(t.getAttribute('aria-controls'));
            if (panel) panel.hidden = !on;
        });
    }

    // a tab hidden after load (an empty dataset) or by a filter takes no arrow, Home or End
    function isShown(tab) { return !tab.hidden && !tab.closest('[hidden]') && getComputedStyle(tab).display !== 'none'; }

    /** The tab a key goes to from this one; undefined for any other key. */
    function tabAfter(key, visible, tab, rtl) {
        var i = Math.max(0, visible.indexOf(tab)), n = visible.length, forward = rtl ? -1 : 1;
        if (key === 'ArrowRight') return visible[(i + forward + n) % n];
        if (key === 'ArrowLeft') return visible[(i - forward + n) % n];
        return { Home: visible[0], End: visible[n - 1] }[key];
    }

    function initTabs(root) {
        if (!firstTime(root)) return;
        var tabs = Array.prototype.slice.call(root.querySelectorAll('[role="tab"]'));
        tabs.forEach(function (tab) {
            tab.addEventListener('click', function () { selectTab(tabs, tab); });
            tab.addEventListener('keydown', function (e) {
                var visible = tabs.filter(isShown);
                var next = visible.length ? tabAfter(e.key, visible, tab, Dom.isRtl(root)) : null;
                if (!next) return;
                e.preventDefault();
                selectTab(tabs, next);
                next.focus();
            });
        });
    }

    function initMenu(menu) {
        if (!firstTime(menu)) return;
        menu.addEventListener('keydown', function (e) {
            if (e.key !== 'Escape' || !menu.open) return;
            menu.open = false;
            var summary = menu.querySelector('summary');
            if (summary) summary.focus();
        });
    }

    function initDialogs(scope) {
        var root = scope || document;
        root.querySelectorAll('dialog[data-pems-dialog]').forEach(initDialog);
        root.querySelectorAll('[data-pems-tabs]').forEach(initTabs);
        root.querySelectorAll('[data-pems-menu]').forEach(initMenu);
    }

    // what a click on an element with this attribute does; the first that fits wins
    var CLICKS = {
        'data-pems-open': function (opener, selector) {
            var dialog = document.querySelector(selector);
            if (dialog) { initDialog(dialog); openDialog(dialog, opener); }
        },
        'data-pems-close': function (closer) { var d = closer.closest('dialog'); if (d) d.close(); },
        'data-pems-copy': function (copy, text) { if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text); },
        'data-pems-dismiss': function (dismiss) { var a = dismiss.closest('.pems-alert'); if (a) a.remove(); }
    };

    document.addEventListener('click', function (e) {
        var done = Object.keys(CLICKS).some(function (name) {
            var el = e.target.closest('[' + name + ']');
            if (el) CLICKS[name](el, el.getAttribute(name));
            return !!el;
        });
        if (done) return;
        document.querySelectorAll('details[data-pems-menu][open]').forEach(function (m) { if (!m.contains(e.target)) m.open = false; });
    });

    // a Bootstrap modal has no native open hook, so the row key of its opener is copied on Bootstrap's own event
    document.addEventListener('show.bs.modal', function (e) {
        var key = e.relatedTarget ? e.relatedTarget.getAttribute('data-pems-row-key') : null;
        if (key !== null) takeRowKey(e.target, key);
    });

    // ---- questions

    var question = null;          // the one <dialog>, made from the page's template on first use
    var agreed = new WeakSet();   // what the user said yes to: its next click or submit goes through

    function bodyText(name) { return document.body.getAttribute('data-pems-confirm-' + name) || ''; }

    function questionDialog() {
        if (question) return question;
        question = window.PemsTemplate.clone('pems-confirm-dialog');
        closesOnBackdrop(question, function () { question.close('cancel'); });
        ['cancel', 'ok'].forEach(function (answer) {
            question.querySelector('[data-pems-confirm-' + answer + ']').addEventListener('click', function () { question.close(answer); });
        });
        document.body.appendChild(question);
        return question;
    }

    // One question at a time; resolves true on OK, false on Cancel, Escape or a click on the backdrop.
    function askUser(message, options, alertOnly) {
        options = options || {};
        return new Promise(function (resolve) {
            var d = questionDialog();
            var ok = d.querySelector('[data-pems-confirm-ok]'), cancel = d.querySelector('[data-pems-confirm-cancel]');
            d.querySelector('.pems-modal__title').textContent = options.title || bodyText('title');
            d.querySelector('.pems-confirm__message').textContent = message || '';
            ok.textContent = bodyText('ok');
            ok.className = 'pems-btn pems-btn--' + (options.tone || 'primary') + ' pems-btn--medium';
            cancel.textContent = bodyText('cancel');
            cancel.hidden = !!alertOnly;
            d.addEventListener('close', function () { resolve(d.returnValue === 'ok'); }, { once: true });
            d.returnValue = '';
            if (typeof d.showModal === 'function') d.showModal(); else d.setAttribute('open', '');
            (alertOnly ? ok : cancel).focus();
        });
    }

    /** Asks the question an element carries; run goes on when the answer is yes. */
    function askFor(node, run) {
        var counter = node.getAttribute('data-pems-confirm-count');
        var source = counter ? document.querySelector(counter) : null;
        var message = node.getAttribute('data-pems-confirm');
        askUser(source ? message.replace('{n}', source.textContent) : message, {
            tone: node.getAttribute('data-pems-confirm-tone'), title: node.getAttribute('data-pems-confirm-title')
        }, false).then(function (yes) {
            if (!yes) return;
            agreed.add(node);
            run();
        });
    }

    // the required field of a button is checked before anything is asked or sent
    function requirementMet(node) {
        var name = node.getAttribute('data-pems-require');
        var field = name && node.form ? node.form.elements[name] : null;
        if (!field || (field.value || '').trim()) return true;
        field.classList.add('is-invalid');
        field.setAttribute('aria-invalid', 'true');
        if (typeof field.focus === 'function') field.focus();
        return false;
    }

    function stopEvent(e) { e.preventDefault(); e.stopImmediatePropagation(); }

    // capture phase: before the page's own handlers, so nothing starts (loading overlay, dirty guard) until the user agrees
    document.addEventListener('click', function (e) {
        var node = closest(e, '[data-pems-confirm],[data-pems-require]');
        if (!node || node.tagName === 'FORM' || agreed.delete(node)) return;
        if (node.disabled || node.getAttribute('aria-disabled') === 'true') return;
        if (!requirementMet(node)) { stopEvent(e); return; }
        if (!node.getAttribute('data-pems-confirm')) return;
        stopEvent(e);
        askFor(node, function () { node.click(); });
    }, true);

    document.addEventListener('submit', function (e) {
        var form = e.target, submitter = e.submitter || null;
        if (!form || form.tagName !== 'FORM' || !form.getAttribute('data-pems-confirm') || agreed.delete(form)) return;
        stopEvent(e);
        askFor(form, function () { if (typeof form.requestSubmit === 'function') form.requestSubmit(submitter); else form.submit(); });
    }, true);

    // ---- a page of this site in a frame

    var FORM_TITLES = ['main > h1', 'main > h2', 'main > .pems-form__title', '.pems-form-page > h1', '.pems-form-page > h2',
        '#pemsMainContent > h1', '#pemsMainContent > h2', '.pems-form__title'].join(', ');

    function hideAll(doc, selector) { doc.querySelectorAll(selector).forEach(function (el) { el.style.display = 'none'; }); }

    /** The dialog is as high as its form needs, within the window. */
    function fitCard(card, content) {
        if (!card) return;
        function fitFrame() {
            var height = (content ? content.scrollHeight : 0) + 68;
            if (height > 180) card.style.blockSize = Math.min(Math.max(height, 240), Math.floor(window.innerHeight * 0.88)) + 'px';
        }
        setTimeout(fitFrame, 80);    // twice: fields that become editors or pickers grow a moment later
        setTimeout(fitFrame, 320);
    }

    /** A framed page without its own header, side bar and footer; the dialog shows the title of a form itself. */
    function hideShell(frame, isForm) {
        try {
            var doc = frame.contentDocument;
            if (!doc) return;
            var main = doc.querySelector('main');
            hideAll(doc, 'header, .pems-topbar, .pems-sidebar, footer');
            if (isForm) hideAll(doc, FORM_TITLES);
            if (main) Object.assign(main.style, { margin: '0', padding: '1rem 1.25rem', maxWidth: '100%' });
            if (doc.body) doc.body.style.paddingTop = '0';
            if (isForm) fitCard(frame.closest('.pems-grid__modal-card'), main || doc.body);
        } catch (e) { /* a page of another site: shown as it is */ }
    }

    // closing the dialog asks first when the form in it has unsaved changes
    function mayDiscard(frame) {
        var dirty = false;
        try { dirty = !!frame.contentWindow.PemsForm.isDirty(); } catch (e) { /* no form in the frame */ }
        return dirty ? askUser(bodyText('discard'), { tone: 'danger' }, false) : Promise.resolve(true);
    }

    // a form that answers with another page (a new record, an import review) takes the whole window there;
    // an answer on the page that opened the dialog only closes it
    function followRedirect(frame) {
        try {
            var target = frame.contentWindow.location;
            if (target.origin !== window.location.origin || target.pathname === window.location.pathname) return false;
            window.location.assign(target.pathname + target.search + target.hash);
            return true;
        } catch (e) { return false; }
    }

    function isFormAddress(href) { return !!href && href.indexOf('/f/') === 0; }

    /** The dialog, named by its heading so that assistive technology says what it opens. */
    function pageDialog(title) {
        var modal = Dom.tpl('dg-modal', { title: title || '' });
        if (title) modal.setAttribute('aria-label', title);
        return modal;
    }

    function openPage(href, title, opener, onDone) {
        var isForm = isFormAddress(href), asking = false;
        var modal = pageDialog(title), frame = Dom.slot(modal, 'frame'), closeBtn = Dom.slot(modal, 'close');
        function closeModal() {
            document.removeEventListener('keydown', onModalKey);
            modal.remove();
            if (opener && opener.focus) opener.focus();
            if (onDone) onDone();
        }
        function dismiss() {
            if (asking) return;
            asking = true;
            mayDiscard(frame).then(function (yes) { asking = false; if (yes) closeModal(); });
        }
        function onModalKey(e) { if (e.key === 'Escape' && !e.defaultPrevented && !document.querySelector('dialog[open]')) dismiss(); }
        document.addEventListener('keydown', onModalKey);
        closeBtn.addEventListener('click', dismiss);
        closesOnBackdrop(modal, dismiss);
        frame.addEventListener('load', function () {
            var at = '';
            try { at = frame.contentWindow.location.pathname; } catch (e) { return; }
            if (!isForm || !at || isFormAddress(at)) hideShell(frame, isForm);
            else if (!followRedirect(frame)) closeModal();
        });
        frame.setAttribute('src', href);
        document.body.appendChild(modal);
        closeBtn.focus();
    }

    /** True when the form of an address says it opens in a dialog. A form with modes may say it for one of them ("key/create", "key/edit"). */
    function opensInDialog(href) {
        var m = /^\/f\/([^\/?#]+)(\/[^?#]+)?(\?[^#]*)?/.exec(href || '');
        if (!m) return false;
        var forms = (document.body.getAttribute('data-pems-dialog-forms') || '').split(' ');
        try {
            var key = decodeURIComponent(m[1]);
            var mode = /[?&]formMode=(create|edit)(&|$)/.exec(m[3] || '');   // formMode names the mode, else a record id means edit
            return forms.indexOf(key) >= 0 || forms.indexOf(key + '/' + (mode ? mode[1] : m[2] ? 'edit' : 'create')) >= 0;
        } catch (e) { return false; }   // an address that is not well formed
    }

    function gotoTab(e) {
        var button = closest(e, '[data-goto-tab]');
        var tab = button && document.querySelector('.pems-tabs__tab[data-tab-key="' + button.getAttribute('data-goto-tab') + '"]');
        if (!tab) return false;
        e.preventDefault();
        tab.hidden = false;
        tab.click();
        tab.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        return true;
    }

    function openLink(e) {
        var a = closest(e, 'a[href^="/f/"], a[data-pems-modal="1"]');
        if (!a || a.target === '_blank' || a.hasAttribute('data-pems-modal-wired')) return false;
        var href = a.getAttribute('href');
        if (a.getAttribute('data-pems-modal') !== '1' && !opensInDialog(href)) return false;
        e.preventDefault();
        openPage(href, Dom.linkLabel(a), a, isFormAddress(href) ? function () { window.location.reload(); } : null);
        return true;
    }

    // a link to a page inside a framed page leaves the dialog
    function leaveFrame(e) {
        var link = window.self !== window.top && closest(e, 'a[href^="/p/"]');
        if (!link || link.hasAttribute('data-pems-modal')) return;
        e.preventDefault();
        window.top.location.assign(link.getAttribute('href'));
    }

    Dom.ready(function () {
        initDialogs();
        document.addEventListener('click', function (e) {
            if (gotoTab(e)) return;
            if (e.metaKey || e.ctrlKey || e.shiftKey) return;   // the browser opens these in a new tab or window
            if (!openLink(e)) leaveFrame(e);
        });
    });

    window.PemsOverlay = { init: initDialogs };
    window.PemsDialog = {
        confirm: function (message, options) { return askUser(message, options, false); },
        alert: function (message, options) { return askUser(message, options, true).then(function () { }); },
        openPage: openPage,
        plain: hideShell
    };
})();
