// PEMS.UI Jalali date field. Starts the vendored picker (lib/jalalidatepicker, MIT) on the dates pems-field writes on a Persian page:
//   <input data-jdp data-jdp-only-date data-pems-date-target="#x-iso" value="1403/12/30"> + <input type="hidden" id="x-iso" name="due"
//   value="2025-03-20" data-pems-date-iso>; with a time: data-pems-date-time, "1403/12/30 14:30" and "2025-03-20T14:30".
// The visible text is Jalali, the posted value is the ISO text in the hidden input. This script writes it, whether the day was picked or typed (Persian,
// Arabic or Latin digits, separators / - . or space; an impossible date such as 1404/12/30 marks the field invalid and leaves the hidden value empty),
// and the hidden input says "change" to who follows the field. Conversion uses the browser's own Persian calendar (Intl, ICU), checked against .NET
// PersianCalendar for the years 1300 to 1500 (PEMS.Tests JalaliDateTests); no calendar code of our own. A field put into the page later (a dialog, a
// side panel) starts like the others. Safe fallback: if the library did not load or fails to start, a date becomes the native input again (same name,
// ISO value), so it can always be entered. Texts are inputs: <body data-pems-date-invalid="..."> (the layout). Vanilla, offline, no inline handlers.
// PemsDate.value(el) / PemsDate.setValue(el, iso) read and write the ISO value of any date field for other scripts.
(function () {
    'use strict';

    var fmt = null;
    try {
        fmt = new Intl.DateTimeFormat('en-u-ca-persian-nu-latn', { year: 'numeric', month: 'numeric', day: 'numeric', timeZone: 'UTC' });
    } catch (e) { fmt = null; }

    function parts(ms) {
        var o = {};
        fmt.formatToParts(new Date(ms)).forEach(function (p) { if (p.type !== 'literal') o[p.type] = parseInt(p.value, 10); });
        return o;
    }

    function doy(m, d) { return (m <= 6 ? (m - 1) * 31 : 186 + (m - 7) * 30) + d; }

    function pad(n, w) { var s = String(n); while (s.length < w) s = '0' + s; return s; }

    // Jalali y/m/d -> ISO yyyy-MM-dd, or '' when the date does not exist in the Persian calendar (round trip check)
    function jalaliToIso(y, m, d) {
        if (!fmt || m < 1 || m > 12 || d < 1 || d > 31 || y < 1 || y > 3000) return '';
        var ms = Date.UTC(y + 621, 2, 21) + (doy(m, d) - 1) * 86400000;
        for (var i = 0; i < 6; i++) {
            var p = parts(ms);
            if (p.year === y && p.month === m && p.day === d) {
                var g = new Date(ms);
                return pad(g.getUTCFullYear(), 4) + '-' + pad(g.getUTCMonth() + 1, 2) + '-' + pad(g.getUTCDate(), 2);
            }
            ms += (p.year < y ? 1 : p.year > y ? -1 : doy(m, d) - doy(p.month, p.day)) * 86400000;
        }
        return '';
    }

    function latinDigits(text) {
        return String(text || '').replace(/[۰-۹]/g, function (c) { return String(c.charCodeAt(0) - 0x06F0); })
            .replace(/[٠-٩]/g, function (c) { return String(c.charCodeAt(0) - 0x0660); }).replace(/[‎‏]/g, '').trim();
    }

    // typed text -> [y, m, d] or null; digits of any script, separators / - . and space
    function parseTyped(text) {
        var m = /^(\d{4})[\/\-. ](\d{1,2})[\/\-. ](\d{1,2})$/.exec(latinDigits(text));
        return m ? [parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10)] : null;
    }

    // Typed date and time -> [y, m, d, hh, mm] or null; the time may be left out (00:00) and may have seconds (ignored)
    function parseTypedDateTime(text) {
        var m = /^(\d{4})[\/\-.](\d{1,2})[\/\-.](\d{1,2})(?:[ T]+(\d{1,2}):(\d{2})(?::\d{2})?)?$/.exec(latinDigits(text));
        if (!m) return null;
        var hh = m[4] ? parseInt(m[4], 10) : 0, mm = m[5] ? parseInt(m[5], 10) : 0;
        if (hh > 23 || mm > 59) return null;
        return [parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10), hh, mm];
    }

    // ISO yyyy-MM-dd (optionally THH:mm) -> Jalali text yyyy/MM/dd (HH:mm), or '' when the text is not a date
    function isoToJalaliText(iso) {
        var m = /^(\d{4})-(\d{2})-(\d{2})(?:[T ](\d{2}):(\d{2}))?/.exec(String(iso || ''));
        if (!fmt || !m) return '';
        var p = parts(Date.UTC(parseInt(m[1], 10), parseInt(m[2], 10) - 1, parseInt(m[3], 10)));
        return pad(p.year, 4) + '/' + pad(p.month, 2) + '/' + pad(p.day, 2) + (m[4] ? ' ' + m[4] + ':' + m[5] : '');
    }

    function isTime(visible) { return visible.hasAttribute('data-pems-date-time'); }

    function pairs() { return Array.prototype.slice.call(document.querySelectorAll('input[data-jdp]')); }

    /** The posted value of a visible date; the same field may stand in two forms of a page (a side panel beside a list). */
    function hiddenOf(visible) {
        var sel = visible.getAttribute('data-pems-date-target');
        try { return sel ? (visible.form || document).querySelector(sel) : null; } catch (e) { return null; }
    }

    /** The input of a date a person sees: of a Jalali pair the one before the hidden value, else the control itself. */
    function shown(el) {
        return el.hasAttribute('data-pems-date-iso') ? pairs().filter(function (visible) { return hiddenOf(visible) === el; })[0] || el : el;
    }

    function message() {
        return (document.body && document.body.getAttribute('data-pems-date-invalid')) || '';
    }

    function mark(visible, valid) {
        visible.setCustomValidity(valid ? '' : message());
        visible.classList.toggle('is-invalid', !valid);
    }

    /** Writes the posted value; a list, a rule or a check that follows the field hears of it. */
    function post(hidden, iso) {
        if (hidden.value === iso) return;
        hidden.value = iso;
        hidden.dispatchEvent(new Event('change', { bubbles: true }));
    }

    // typed text -> hidden ISO value, the visible text in its one spelling; returns false when the text is not a valid date
    function syncHidden(visible) {
        var hidden = hiddenOf(visible), text = String(visible.value).trim();
        if (!hidden) return true;
        var t = isTime(visible) ? parseTypedDateTime(text) : parseTyped(text), day = t ? jalaliToIso(t[0], t[1], t[2]) : '';
        var min = visible.getAttribute('data-pems-date-min'), max = visible.getAttribute('data-pems-date-max');
        if ((min && day < min) || (max && day > max)) day = '';
        var iso = day && isTime(visible) ? day + 'T' + pad(t[3], 2) + ':' + pad(t[4], 2) : day;
        if (iso) visible.value = isoToJalaliText(iso);
        post(hidden, iso);
        mark(visible, !!iso || !text);
        return !!iso || !text;
    }

    // the ISO value of a pems-date field (the hidden input of a Jalali pair, else the input itself)
    function dateValue(el) {
        if (!el) return '';
        var hidden = el.hasAttribute('data-jdp') ? hiddenOf(el) : null;
        if (hidden) { syncHidden(el); return hidden.value; }
        return el.value;
    }

    // set a date field, by its visible or its hidden input, from an ISO date or date-time
    function setValue(el, iso) {
        if (!el) return;
        var visible = shown(el), hidden = visible.hasAttribute('data-jdp') ? hiddenOf(visible) : null;
        if (!hidden) { visible.value = iso || ''; return; }
        hidden.value = String(iso || '').slice(0, isTime(visible) ? 16 : 10);
        visible.value = isoToJalaliText(hidden.value);
        mark(visible, true);
    }

    /** Without the picker the browser's own control takes the place of the pair. */
    function fallback(visible) {
        var hidden = hiddenOf(visible);
        if (!hidden) return;
        var iso = hidden.value;
        ['data-jdp', 'data-pems-date-target', 'placeholder', 'dir'].forEach(function (name) { visible.removeAttribute(name); });
        visible.setAttribute('type', isTime(visible) ? 'datetime-local' : 'date');
        visible.setAttribute('name', hidden.getAttribute('name') || '');
        visible.value = iso;
        ['min', 'max'].forEach(function (k) {
            var v = visible.getAttribute('data-pems-date-' + k);
            if (v) visible.setAttribute(k, v);
        });
        hidden.parentNode.removeChild(hidden);
    }

    function wireTyping() {
        ['change', 'jdp:change', 'blur'].forEach(function (name) {
            document.addEventListener(name, function (e) {
                if (e.target && e.target.matches && e.target.matches('input[data-jdp]')) syncHidden(e.target);
            }, true);
        });
        // Enter in the field submits before a blur: sync every field of the form first and stop the submit when one is invalid
        document.addEventListener('submit', function (e) {
            var bad = null;
            pairs().forEach(function (v) { if (v.form === e.target && !syncHidden(v) && !bad) bad = v; });
            if (bad) { e.preventDefault(); bad.reportValidity(); }
        }, true);
    }

    var running = null;   // whether the picker runs on this page; null before the first date

    /** The library watches the whole page, so one start serves every field. A read-only date is not picked. */
    function startPicker() {
        if (!fmt || !window.jalaliDatepicker || typeof window.jalaliDatepicker.startWatch !== 'function') return false;
        try {
            window.jalaliDatepicker.startWatch({
                selector: 'input[data-jdp]:not([readonly])',
                autoReadOnlyInput: false,   // on a phone the library would make the field read only, and the browser would not ask for a required one
                minDate: 'attr',
                maxDate: 'attr',
                persianDigits: false,
                showTodayBtn: true,
                showEmptyBtn: true,
                time: true,   // not for a field with data-jdp-only-date
                zIndex: 2100
            });
        } catch (e) {
            if (window.console) console.error(e);
            return false;
        }
        wireTyping();
        return true;
    }

    function startDate(visible) {
        if (running === null) running = startPicker();
        if (!running) fallback(visible);
        else if (window.matchMedia && window.matchMedia('(pointer: coarse)').matches) visible.setAttribute('inputmode', 'none');   // the picker, no keyboard over it
    }

    /** A click in the picker, which stands at the end of the page, belongs to the date field and is not beside the part the field is in. */
    function inPicker(e) { return e.composedPath().some(function (node) { return node.localName === 'jdp-container'; }); }

    window.PemsDate = {
        inPicker: inPicker,
        jalaliToIso: jalaliToIso, parseTyped: parseTyped, parseTypedDateTime: parseTypedDateTime, isoToJalaliText: isoToJalaliText,
        value: dateValue, setValue: setValue, shown: shown
    };
    window.PemsDom.mount('input[data-jdp]', startDate);
})();
