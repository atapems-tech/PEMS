// The cells of a data grid (pems-grid.js), one maker per column type. A type without a maker of its own shows its value as a text.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, isFa = Dom.isFa;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    var TONES = /^(success|danger|warning|info|primary|accent|neutral)$/;
    var DAY_MS = 86400000;
    var PERSIAN_DATE = null;
    try {
        PERSIAN_DATE = new Intl.DateTimeFormat('fa-IR-u-ca-persian', { timeZone: 'UTC', year: 'numeric', month: '2-digit', day: '2-digit' });
    } catch (e) { /* a browser without the Persian calendar shows the date as it is stored */ }

    function own(map, key) { return map && Object.prototype.hasOwnProperty.call(map, key) ? map[key] : null; }
    function has(v) { return v !== null && v !== undefined && v !== ''; }
    function valueLabel(c, v) { var label = own(c.labels, String(v)); return label === null ? String(v) : label; }

    /** An icon by its Bootstrap class; the label makes it a picture with a meaning, without one it is decoration. */
    function icon(classes, label) {
        var attrs = label === undefined ? { 'aria-hidden': 'true' } : { role: 'img', 'aria-label': label, title: label };
        return tpl('dg-row-icon', { icon: { attrs: Object.assign({ class: 'bi ' + classes }, attrs) } });
    }

    function numberText(n) { return n.toLocaleString(isFa() ? 'fa-IR' : 'en'); }

    function dateText(v) {
        var iso = String(v).slice(0, 10);
        if (!isFa() || !PERSIAN_DATE || !/^\d{4}-\d{2}-\d{2}$/.test(iso)) return iso;
        try { return PERSIAN_DATE.format(new Date(iso + 'T12:00:00Z')); } catch (e) { return iso; }
    }

    /** A day and its time (yyyy-MM-ddTHH:mm...) in the calendar and digits of the page. */
    function momentText(v) {
        var time = String(v).slice(11, 16);
        return dateText(v) + ' ' + (isFa() ? time.replace(/\d/g, function (d) { return Grid.number(Number(d)); }) : time);
    }

    // ---- icon: one for true (icon), one for false (iconOff); with an action the icon is a button that runs it

    function iconCell(g, c, item, v) {
        var cell = tpl('dg-cell', { text: '' }), name = item ? (v ? c.icon : c.iconOff) : null;
        cell.classList.add('is-align-center');
        if (!name) return cell;
        var classes = name + (v ? ' pems-grid__icon-on' : ' pems-grid__icon-off');
        var action = c.action ? Grid.rowAction(g, c.action) : null;
        if (!action || !Grid.holds(action.showWhen, item)) { cell.appendChild(icon(classes, c.header || '')); return cell; }
        var label = c.header || action.label || '';
        var button = tpl('dg-cell-icon-btn', {
            btn: { attrs: { 'aria-label': label, title: label, 'aria-pressed': v ? 'true' : 'false' } },
            icon: { attrs: { class: 'bi ' + classes, 'aria-hidden': 'true' } }
        });
        button.addEventListener('click', function (e) {
            e.stopPropagation();
            if (action.method === 'post' && Grid.actionUrl(g, action, item)) Grid.runRowAction(g, action, item);
        });
        cell.appendChild(button);
        return cell;
    }

    // ---- badge: its label, colour and icon come from the definition, by the value or by the row property toneField

    /** The tone the definition gives a badge: its own value, or the value of the row property toneField; nothing said = no colour. */
    function cellTone(c, item, v) { return own(c.tones, String(c.toneField ? item[c.toneField] : v)) || ''; }

    function badgeCell(g, c, item, v) {
        var name = own(c.icons, String(c.toneField ? item[c.toneField] : v)), text = valueLabel(c, v), tone = cellTone(c, item, v);
        var cell = name
            ? tpl('dg-cell-badge-icon', { text: text, icon: { attrs: { class: 'bi ' + name + ' pems-grid__badge-icon' } } })
            : tpl('dg-cell-badge', { text: text });
        if (!name) Dom.markBadge(cell.querySelector('.badge'));
        if (TONES.test(tone)) cell.querySelector('.badge').classList.replace('pems-badge--neutral', 'pems-badge--' + tone);   // unknown word: grey
        return cell;
    }

    // ---- due date: how late it is or how many days are left when that is near, else the date

    function daysUntil(v) {
        var due = Date.parse(String(v).slice(0, 10) + 'T00:00:00Z'), now = new Date();
        return isNaN(due) ? 0 : Math.round((due - Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())) / DAY_MS);
    }

    function dueText(T, days, soon) {
        var n = Math.abs(days), text = '';
        if (days < 0) text = n === 1 ? T.dayOverdue : T.daysOverdue;
        else if (days === 0) text = T.dueToday;
        else if (soon) text = n === 1 ? T.dayLeft : T.daysLeft;
        return text.replace('{0}', isFa() ? numberText(n) : n);
    }

    function dueCell(g, c, item, v) {
        var days = daysUntil(v), date = dateText(v);
        var overdue = days < 0 || !!(c.overdueField && item[c.overdueField]), soon = !overdue && days <= 2;
        var sign = overdue ? 'bi bi-exclamation-triangle ' : soon ? 'bi bi-clock ' : '';
        var cell = tpl('dg-cell-due', { text: dueText(g.T, days, soon) || date, icon: { attrs: { class: sign + 'pems-grid__due-icon' } } });
        if (overdue) cell.classList.add('pems-grid__due--overdue');
        else if (soon) cell.classList.add('pems-grid__due--soon');
        cell.setAttribute('title', date);
        return cell;
    }

    // ---- every other type: a text, with a link, an avatar, an icon or a second line when the column asks for it

    function plainText(c, v) {
        if (v === null || v === undefined) return '';
        if (c.type === 'bool') return v ? '✓' : '';
        if (c.type === 'date' || c.type === 'due-date') return dateText(v);
        if (c.type === 'datetime') return momentText(v).trim();
        if (c.type === 'number' && typeof v === 'number') return c.hideZero && v === 0 ? '—' : numberText(v);
        return valueLabel(c, v);
    }

    function avatarCell(text) {
        var name = text.trim(), words = name.split(/\s+/), hash = 0;
        for (var i = 0; i < name.length; i++) hash = ((hash << 5) - hash + name.charCodeAt(i)) | 0;   // the same person has the same colour everywhere
        var initials = words.length > 1 ? words[0][0] + words[words.length - 1][0] : name.slice(0, 2);
        var look = { class: 'pems-grid__avatar pems-grid__avatar--' + Math.abs(hash) % 7 };
        return tpl('dg-cell-avatar', { av: { text: initials.toUpperCase(), attrs: look }, text: text });
    }

    /** A value with an address: {value}, {id} and {raw.field} (another value of the row) are replaced, as in a row action. */
    function linkCell(g, c, item, v, text, at) {
        var url = c.href && item && text ? Grid.actionUrl(g, { url: c.href.split('{value}').join(encodeURIComponent(String(v))) }, item) : '';
        if (!url) return null;
        var cell = tpl('dg-cell-link', { text: { text: text, attrs: { href: url } } });
        if (Grid.paneOn(g, item)) slot(cell, 'text').addEventListener('click', function (e) {
            if (e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0) return;
            e.preventDefault();
            Grid.openRow(g, item, at);
        });
        return cell;
    }

    // codes, file names and dates read left to right in a Persian page too
    function isCode(c, text) {
        return c.type === 'datetime' || c.type === 'date' || /^\.[a-z0-9]{2,5}$/i.test(text)
            || (/^[A-Za-z0-9\/][A-Za-z0-9._\/\-() ?=&]+$/.test(text) && /[-_/.]/.test(text));
    }

    function textCell(g, c, item, v, at) {
        var text = item ? plainText(c, v) : '';
        var cell = linkCell(g, c, item, v, text, at);
        if (!cell && c.showAvatar && text) cell = avatarCell(text);
        if (!cell) {
            var counted = c.type === 'number' && c.icon && typeof v === 'number' && v > 0;
            cell = tpl('dg-cell', { text: (counted ? ' ' : '') + text });
            if (counted) cell.insertBefore(icon(c.icon + ' pems-grid__num-icon'), cell.firstChild);
        }
        if (text && isCode(c, text)) {
            if (!c.pinned) cell.setAttribute('dir', 'ltr');
            cell.classList.add('is-code-bidi');
        }
        if (text) cell.setAttribute('title', text);
        if (item && c.subtitleKey && has(item[c.subtitleKey])) cell.appendChild(tpl('dg-subtitle', { text: String(item[c.subtitleKey]) }));
        return cell;
    }

    /** The cell of a column in a row; item is null while its page is on the way. */
    function cellFor(g, c, item, at) {
        var v = item ? item[c.key] : null, cell;
        if (c.type === 'actions') cell = Grid.actionsCell(g, c, item);
        else if (c.type === 'icon') cell = iconCell(g, c, item, v);
        else {
            var make = has(v) && { badge: badgeCell, 'due-date': dueCell }[c.type] || textCell;
            cell = make(g, c, item, v, at);
            if (g.singleRow && c.header) cell.setAttribute('data-label', c.header);
        }
        if (c.type !== 'icon') cell.classList.add('is-align-' + (c.type === 'actions' ? 'start' : Grid.alignOf(c)));
        Grid.pinCell(g, cell, c);
        return cell;
    }

    Object.assign(Grid, { has: has, icon: icon, number: numberText, dueText: dueText, toneOf: cellTone, plainText: plainText, cellFor: cellFor });
})();
