// The helpers every PEMS.UI script shares: templates and their slots, texts, local addresses, requests and start-up.
// The layouts load it before every other PEMS script (window.PemsDom). It knows no component; a helper two scripts need belongs here, never in both.
(function () {
    'use strict';

    var LARGEST_PAGE = 500;   // GridRequest.MaxPageSize
    var MOST_ROWS = 5000;     // who draws all rows at once reads no more and says so

    // ---- templates (pems-template.js) and texts

    /** A fresh copy of a registered script template with its slots filled. */
    function tpl(name, values, doc) { return window.PemsTemplate.fill(window.PemsTemplate.clone(name, doc), values || {}); }

    /** The node of a slot: the element itself or one inside it. */
    function slot(el, name) {
        var selector = '[data-slot="' + name + '"]';
        return el.matches(selector) ? el : el.querySelector(selector);
    }

    /** A number in the digits of the page. */
    function number(n) { return n.toLocaleString(isFa() ? 'fa-IR' : 'en'); }

    /** A text with its digits in those of the page. */
    function digits(v) { return isFa() ? text(v).replace(/\d/g, function (d) { return '۰۱۲۳۴۵۶۷۸۹'[d]; }) : text(v); }

    var persianDay = null;
    try {
        persianDay = new Intl.DateTimeFormat('fa-IR-u-ca-persian', { timeZone: 'UTC', year: 'numeric', month: '2-digit', day: '2-digit' });
    } catch (e) { /* a browser without the Persian calendar shows the date as it is stored */ }

    /** A day (yyyy-MM-dd...) in the calendar and digits of the page. */
    function day(v) {
        var iso = text(v).slice(0, 10);
        if (!isFa() || !persianDay || !/^\d{4}-\d{2}-\d{2}$/.test(iso)) return iso;
        try { return persianDay.format(new Date(iso + 'T12:00:00Z')); } catch (e) { return iso; }
    }

    /** A day and its time (yyyy-MM-ddTHH:mm...) in the calendar and digits of the page. */
    function moment(v) { return (day(v) + ' ' + digits(text(v).slice(11, 16))).trim(); }

    function text(v) { return v === null || v === undefined ? '' : String(v); }

    /** The text with {0}, {1}... replaced by the values after it; a number (not a text of digits) in the digits of the page. */
    function fmt(template) {
        var out = String(template || '');
        for (var i = 1; i < arguments.length; i++) out = out.split('{' + (i - 1) + '}').join(typeof arguments[i] === 'number' ? number(arguments[i]) : String(arguments[i]));
        return out;
    }

    /** One spelling of a text, to compare what people type: Arabic letter forms, joiners, spaces and case make no difference. */
    function normalize(v) {
        return text(v).replace(/[يى]/g, 'ی').replace(/ك/g, 'ک').replace(/[\u200b-\u200d\u0640]/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
    }

    /** The icon before the word of a grey badge, so its meaning is not only a colour; a number or a long text has none (BadgeIcon.cs is the server's). */
    function markBadge(badge) {
        var word = badge ? (badge.textContent || '').trim() : '';
        if (word && word.length <= 28 && !/^[\d.,%+\-/]+$/.test(word)) badge.insertBefore(tpl('badge-icon'), badge.firstChild);
    }

    /** The words an icon-only link says to a screen reader stand for its text. */
    function linkLabel(a) {
        return a ? (a.textContent || '').trim() || a.getAttribute('aria-label') || a.getAttribute('title') || '' : '';
    }

    // ---- the page: its language and direction

    function isFa() { return (document.documentElement.lang || '').toLowerCase().indexOf('fa') === 0; }
    function isRtl(el) { return getComputedStyle(el).direction === 'rtl'; }

    // ---- rows and addresses

    /** A value of a row by its name; another case of the letters counts too. */
    function valueOf(row, name) {
        if (!row || !name) return '';
        if (Object.prototype.hasOwnProperty.call(row, name)) return row[name];
        var lower = name.toLowerCase();
        var found = Object.keys(row).filter(function (k) { return k.toLowerCase() === lower; })[0];
        return found === undefined ? '' : row[found];
    }

    /** True for an address of this site: the rule of LocalAddress.cs. */
    function isLocal(href) {
        return typeof href === 'string' && /^\/(?!\/)[^\\\u0000-\u001f\u007f-\u009f]*$/.test(href);
    }

    function withQuery(url, query) { return url + (url.indexOf('?') < 0 ? '?' : '&') + query; }

    // ---- requests: JSON in, JSON out, as the signed-in user

    /** The antiforgery token of the page; '' when it has none. */
    function token() {
        var el = document.querySelector('input[name="__RequestVerificationToken"]');
        return el ? el.value : '';
    }

    /** GET; the answer read as JSON, any refusal is a rejection. */
    function getJson(url, options) {
        return window.PemsFetch.answer(url, Object.assign({ headers: { 'Accept': 'application/json' } }, options))
            .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); });
    }

    /** One page of a list: { items, total }. */
    function getPage(url, query) { return getJson(withQuery(url, new URLSearchParams(query).toString())); }

    /** The rows of all pages of a list, up to MOST_ROWS: { items, total }. It stops when isCurrent, if given, says no. */
    function getAll(url, query, isCurrent) {
        var rows = [];
        function next(page) {
            return getPage(url, Object.assign({ page: String(page), pageSize: String(LARGEST_PAGE) }, query)).then(function (data) {
                var items = data.items || [], more = items.length && (!isCurrent || isCurrent());
                rows = rows.concat(items);
                return more && rows.length < Math.min(data.total, MOST_ROWS) ? next(page + 1) : { items: rows, total: data.total };
            });
        }
        return next(1);
    }

    /** The rows of a data source ({ items: [...] }); none when the answer has no list. */
    function getItems(url) {
        return getJson(url).then(function (data) { return data && Array.isArray(data.items) ? data.items : []; });
    }

    /** POST of a JSON body; gives the response, any refusal is a rejection. */
    function postJson(url, body) {
        return window.PemsFetch.answer(url, {
            method: 'POST', headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' }, body: JSON.stringify(body)
        }).then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r; });
    }

    // ---- forms

    /** The controls of a form with this name: one, or all of a radio group or a list of check boxes. Never read form.elements[name]: a field may be called
        "item" or "length", which are members of the collection itself. */
    function controls(form, name) {
        var c = form && form.elements && name ? form.elements.namedItem(name) : null;
        return !c ? [] : c.tagName ? [c] : Array.prototype.slice.call(c);
    }

    /** The one control of this name (a radio group or a list of check boxes is not a single value and is left out). */
    function control(form, name) {
        var all = controls(form, name);
        return all.length === 1 ? all[0] : null;
    }

    // ---- the focus in a part that is written again

    var USED = 'a[href], button:not([disabled]), summary, input:not([type="hidden"]), select, textarea';

    function linksTo(part, href) {
        return Array.prototype.filter.call(part.querySelectorAll('a[href]'), function (a) { return a.getAttribute('href') === href; });
    }

    /** Where the focus is in a part: the address of a link, and its place among what can be used there; null when it is elsewhere. */
    function focusIn(part) {
        var active = document.activeElement;
        return part.contains(active) ? { href: active.getAttribute('href'), at: Array.prototype.indexOf.call(part.querySelectorAll(USED), active) } : null;
    }

    /** Puts the focus there again; on what took the place of a thing that is gone. */
    function focusAgain(part, was, options) {
        var all = part.querySelectorAll(USED), next = (was.href && linksTo(part, was.href)[0]) || all[Math.min(was.at, all.length - 1)];
        if (next) next.focus(options);
    }

    // ---- the clipboard

    /** Copies the text that an element shows; gives yes or no. Where the browser gives no clipboard (a page without https) the text is selected and copied
        from there; on a no it stays selected, to be copied by hand. */
    function copy(el) {
        var board = navigator.clipboard, written = board && board.writeText ? board.writeText(el.textContent.trim()) : Promise.reject(new Error('no clipboard'));
        return written.then(function () { return true; }, function () {
            window.getSelection().selectAllChildren(el);
            return document.execCommand('copy');
        });
    }

    // ---- start-up

    function ready(run) {
        if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { run(); });
        else run();
    }

    var mounts = [];   // one observer serves every component of the page

    function observe() {
        new MutationObserver(function (records) {
            records.forEach(function (record) {
                record.addedNodes.forEach(function (node) {
                    if (node.nodeType !== 1) return;
                    mounts.forEach(function (m) { if (!m.skip || !node.closest(m.skip)) m.scan(node); });
                });
            });
        }).observe(document.body, { childList: true, subtree: true });
    }

    /**
     * Runs init on every element of the selector: those on the page now and those added later (a dialog, a refreshed part). init guards itself against
     * a second run. Nodes inside `skip` are left alone. Gives scan(scope), for a script that wants to run it at once.
     */
    function mount(selector, init, skip) {
        function scan(scope) {
            var root = scope || document;
            if (root.matches && root.matches(selector)) init(root);
            root.querySelectorAll(selector).forEach(function (el) { init(el); });
        }
        ready(function () {
            scan();
            if (!mounts.length) observe();
            mounts.push({ scan: scan, skip: skip });
        });
        return scan;
    }

    window.PemsDom = {
        tpl: tpl, slot: slot, text: text, number: number, digits: digits, day: day, moment: moment, fmt: fmt, copy: copy, normalize: normalize, linkLabel: linkLabel, markBadge: markBadge, isFa: isFa,
        isRtl: isRtl, valueOf: valueOf, isLocal: isLocal, withQuery: withQuery, token: token, getJson: getJson, getItems: getItems, getPage: getPage,
        getAll: getAll, postJson: postJson, control: control, controls: controls, linksTo: linksTo, focusIn: focusIn,
        focusAgain: focusAgain, ready: ready, mount: mount
    };
})();
