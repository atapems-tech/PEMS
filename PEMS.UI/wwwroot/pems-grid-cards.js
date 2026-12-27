// The variant "cards" of a data grid (pems-grid.js): the rows as cards in groups. The first data column names the group, the second is the title, the third the
// description, the others are lines of the card; the row actions are its buttons.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, text = Dom.text;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    function cellText(item, column) { return column ? text(item[column.key]) : ''; }

    // an empty title or description takes no room
    function hideEmpty(el, name, value) { if (!value) slot(el, name).hidden = true; }

    function line(column, item) {
        var shown = text(item[column.key]), row = tpl('dg-card-meta-item', { label: column.header ? column.header + ': ' : '', val: shown });
        if (/^\.[a-z0-9]{2,5}/i.test(shown)) {   // a file ending reads left to right
            slot(row, 'val').setAttribute('dir', 'ltr');
            slot(row, 'val').classList.add('pems-grid__card-code');
        }
        return row;
    }

    function cardButton(g, a, item) {
        var el = tpl('dg-row-link'), link = slot(el, 'link');
        link.className = 'btn btn-sm btn-outline-primary pems-grid__card-btn';
        link.appendChild(Grid.icon((a.icon || 'bi-box-arrow-in-right') + ' me-1'));
        link.appendChild(document.createTextNode(a.label || g.T.open || 'Open'));
        link.setAttribute('href', Grid.actionUrl(g, a, item));
        return el;
    }

    function cardOf(g, item, columns, actions) {
        var icon = typeof item.icon === 'string' && item.icon ? item.icon : 'bi-cloud-arrow-up', about = cellText(item, columns[2]);
        var card = tpl('dg-card', {
            title: cellText(item, columns[1] || columns[0]), desc: about,
            icon: { attrs: { class: icon.indexOf('bi ') === 0 ? icon : 'bi ' + icon } }
        });
        hideEmpty(card, 'desc', about);
        columns.slice(3).forEach(function (c) { if (Grid.has(item[c.key])) slot(card, 'meta').appendChild(line(c, item)); });
        actions.forEach(function (a) { if (Grid.holds(a.showWhen, item)) slot(card, 'foot').appendChild(cardButton(g, a, item)); });
        return card;
    }

    function drawCards(g, count) {
        var all = Grid.visibleCols(g), columns = all.filter(function (c) { return c.type !== 'actions'; });
        var actionColumn = all.filter(function (c) { return c.type === 'actions'; })[0], actions = actionColumn ? actionColumn.actions : [];
        var box = g.el.rowsBox, groups = new Map();
        g.el.spacer.style.blockSize = 'auto';
        box.style.transform = '';
        box.textContent = '';
        for (var i = 0; i < count; i++) {
            var item = Grid.rowAt(g, i);
            if (!item) continue;
            var name = cellText(item, columns[0]);
            if (!groups.has(name)) {
                var group = tpl('dg-card-group', { title: name });
                hideEmpty(group, 'title', name);
                box.appendChild(group);
                groups.set(name, slot(group, 'grid'));
            }
            groups.get(name).appendChild(cardOf(g, item, columns, actions));
        }
    }

    Object.assign(Grid, { drawCards: drawCards });
})();
