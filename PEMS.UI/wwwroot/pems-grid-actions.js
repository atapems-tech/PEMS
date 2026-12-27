// The row actions of a data grid (pems-grid.js): an "actions" column of links (get) and posts (the id goes to the action, the answer is JSON, the grid reads
// its rows again), and what opening a row does.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, isFa = Dom.isFa;
    var Grid = window.PemsGridParts = window.PemsGridParts || {};

    // the icon of an action that names none, by its key (the words every list uses); a key that is not here shows its text
    var KEY_ICONS = {
        edit: 'bi-pencil', change: 'bi-pencil-square', follow: 'bi-bookmark', view: 'bi-eye', details: 'bi-eye', open: 'bi-box-arrow-up-right',
        show: 'bi-eye', delete: 'bi-trash', remove: 'bi-trash', discard: 'bi-trash', dismiss: 'bi-x-lg', read: 'bi-check2', download: 'bi-download',
        preview: 'bi-eye', history: 'bi-clock-history', pdf: 'bi-file-earmark-pdf', approve: 'bi-check-lg', check: 'bi-check2-square', reject: 'bi-x-lg',
        activate: 'bi-toggle-on', deactivate: 'bi-toggle-off', toggle: 'bi-toggle-on', archive: 'bi-archive', reply: 'bi-reply', send: 'bi-send',
        submit: 'bi-send-check', refer: 'bi-share', 'refer-compose': 'bi-forward', sign: 'bi-pen', response: 'bi-calendar-event',
        return: 'bi-arrow-return-left', revise: 'bi-arrow-repeat', issue: 'bi-patch-check', close: 'bi-check2-circle',
        'add-recipient': 'bi-person-plus', tag: 'bi-tag', remind: 'bi-bell', 'idc-approve': 'bi-check-circle', 'idc-comment': 'bi-chat-dots',
        'idc-reject': 'bi-x-circle', 'client-reply': 'bi-envelope-check', 'client-response': 'bi-envelope-check',
        'new-revision': 'bi-file-earmark-plus', revision: 'bi-file-earmark-plus', freeze: 'bi-snow', unfreeze: 'bi-sun', hold: 'bi-pause-circle',
        release: 'bi-play-circle', 'release-hold': 'bi-play-circle', analyze: 'bi-stars', ai: 'bi-stars', reanalyze: 'bi-arrow-clockwise',
        'ai-data': 'bi-cpu', intelligence: 'bi-lightbulb', comment: 'bi-chat', 'add-comment': 'bi-chat-left-text', add: 'bi-plus-lg',
        create: 'bi-plus-lg', assign: 'bi-person-plus', print: 'bi-printer', upload: 'bi-upload', link: 'bi-link-45deg', copy: 'bi-files'
    };
    // the actions that show the row itself: opening the row follows the first of them
    var ROW_KEYS = ['view', 'details', 'open', 'show'];

    /** True when a condition over the row holds; one that cannot be read hides nothing. */
    function holds(condition, item) {
        if (!condition || !window.PemsExpr) return true;
        try { return window.PemsExpr.compile(condition, ['row']).condition({ row: item }); } catch (e) { return true; }
    }

    function iconOf(a) { return a.icon || KEY_ICONS[a.key] || null; }

    function allActions(g) { return g.cfg.columns.reduce(function (all, c) { return all.concat(c.actions || []); }, []); }

    /** The action of the row action column with this key. */
    function rowAction(g, key) { return allActions(g).filter(function (a) { return a.key === key; })[0] || null; }

    /** Text with {raw.field} replaced by plain values of the row; an object or a missing value is empty. */
    function fillRaw(text, value) { return text.replace(/\{raw\.([A-Za-z_][A-Za-z0-9_]*)\}/g, function (m, field, at) { return value(field, at); }); }
    function plain(v) { return v !== null && typeof v === 'object' ? '' : Dom.text(v); }

    /** The address of an action. {raw.field} as the whole address must be a path of this site; inside it, it is an encoded value. */
    function actionUrl(g, a, item) {
        return fillRaw(a.url.split('{id}').join(encodeURIComponent(Grid.idOf(g, item))), function (field, at) {
            if (at) return encodeURIComponent(plain(item[field]));
            return Dom.isLocal(item[field]) ? item[field] : '';
        });
    }

    /** What an action posts: the id, and its own values ({id} and {raw.field} are values of the row; a value named id takes its place). */
    function posted(g, a, item) {
        var id = Grid.idOf(g, item), values = a.values || {};
        var fields = 'id' in values ? [] : ['id=' + encodeURIComponent(id)];
        return fields.concat(Object.keys(values).map(function (name) {
            var value = fillRaw(String(values[name]).split('{id}').join(id), function (field) { return plain(item[field]); });
            return encodeURIComponent(name) + '=' + encodeURIComponent(value);
        })).join('&');
    }

    /** Asks the question of an action first. A user may turn the question of the one action the settings name off; every other one stays. */
    function asked(g, a, run) {
        var off = g.S && g.S.confirmAction && a.key === g.S.confirmAction && g.prefs.confirm === false;
        if (!a.confirm || off) { run(); return; }
        window.PemsDialog.confirm(a.confirm).then(function (yes) { if (yes) run(); });
    }

    function runRowAction(g, a, item) {
        function say(text) { g.el.status.textContent = text; }
        asked(g, a, function () {
            Grid.post(actionUrl(g, a, item), posted(g, a, item))
                .then(function (r) {
                    return r.json().catch(function () { return {}; }).then(function (body) {
                        body = body || {};
                        if (!r.ok) { say(body.error || g.T.error); return; }
                        if (body.redirect) { window.location.assign(body.redirect); return; }
                        Grid.reload(g);
                        if (body.message) say(body.message);
                    });
                })
                .catch(function () { say(g.T.error); });
        });
    }

    // ---- opening a row

    /** The page a row opens, as in the old lists: its view, details, open or show link. */
    function rowTarget(g, item) {
        var found = item && allActions(g).filter(function (a) { return a.method !== 'post' && ROW_KEYS.indexOf(a.key) >= 0 && holds(a.showWhen, item); })[0];
        return found ? actionUrl(g, found, item) : null;
    }

    /** Opening a row runs the user's "mark as read" quietly; the row loses its emphasis. */
    function markRead(g, item) {
        var a = g.S && g.S.markReadAction && g.prefs.markRead ? rowAction(g, g.S.markReadAction) : null, emphasis = g.cfg.emphasisField;
        if (!a || a.method !== 'post' || (emphasis && !item[emphasis]) || !holds(a.showWhen, item)) return;
        Grid.post(actionUrl(g, a, item), posted(g, a, item), { keepalive: true })   // the page may already be leaving
            .then(function (r) { if (r.ok && emphasis) { item[emphasis] = false; Grid.draw(g); } })
            .catch(function () { /* the row stays as it was */ });
    }

    /** A row opens in the reading pane when the user chose it, else its page. */
    function openRow(g, item, at) {
        if (!item) return;
        var inPane = Grid.paneOn(g, item), target = inPane ? null : rowTarget(g, item);
        if (!inPane && !target) return;
        markRead(g, item);
        if (!inPane) { window.location.href = target; return; }
        Grid.showPane(g, item);
        if (at >= 0 && at !== g.cursor) { g.cursor = at; Grid.draw(g); }
    }

    // ---- the cell of the actions

    // the look of an action by its place: the first of a one-row strip is a button, in a menu it is a line, in a row an icon (a text without one)
    var LOOKS = {
        primary: function (a) { return { icon: ' me-1', text: true, classes: [a.tone === 'danger' ? 'btn-danger' : 'btn-primary'] }; },
        menu: function (a) { return { icon: ' me-2', text: true, classes: ['pems-grid__menu-action'].concat(a.tone === 'danger' ? 'text-danger' : []) }; },
        icon: function (a) {
            if (!iconOf(a)) return { text: true, classes: ['btn-outline-' + (a.tone || 'secondary')] };
            return { icon: '', classes: ['pems-grid__icon-btn', 'text-' + (a.tone && a.tone !== 'secondary' ? a.tone : 'body-secondary')] };
        }
    };

    function name(el, text) { el.setAttribute('title', text); el.setAttribute('aria-label', text); }

    function dress(node, a, look) {
        var icon = iconOf(a);
        if (icon) node.appendChild(Grid.icon(icon + look.icon));
        if (look.text) node.appendChild(document.createTextNode(a.label)); else name(node, a.label);
        node.classList.add.apply(node.classList, look.classes);
    }

    function wire(g, node, a, item) {
        if (a.method === 'post') { node.addEventListener('click', function () { runRowAction(g, a, item); }); return; }
        var url = actionUrl(g, a, item);
        node.setAttribute('href', url);
        if (a.key !== 'preview' || url.indexOf('/Files/Preview/') !== 0) return;
        node.addEventListener('click', function (e) {
            e.preventDefault();
            window.PemsDialog.openPage(url, Dom.text(item.file || item.fileName) || a.label, node);
        });
    }

    function append(g, box, a, item, place) {
        var post = a.method === 'post', el = tpl(post ? 'dg-row-button' : 'dg-row-link'), node = slot(el, post ? 'button' : 'link');
        dress(node, a, LOOKS[place](a));
        wire(g, node, a, item);
        box.appendChild(el);
        return el;
    }

    function groupOf(a) {
        if (a.group) return a.group;
        var k = String(a.key || '').toLowerCase();
        if (k === 'edit') return isFa() ? 'ویرایش' : 'Edit';
        if (/revision|freeze|hold|delete/.test(k)) return isFa() ? 'کنترل سند' : 'Document control';
        if (/analyz|ai/.test(k)) return isFa() ? 'هوش مصنوعی' : 'AI';
        if (/upload|comment|file/.test(k)) return isFa() ? 'فایل‌ها و نظرات' : 'Files & comments';
        if (/contract|link/.test(k)) return isFa() ? 'پیوندها' : 'Links';
        return null;
    }

    /** The menu with the actions that have no place of their own; grouped: under the headings of their groups. */
    function moreMenu(g, actions, item, grouped) {
        var more = tpl('dg-row-more', { toggle: { attrs: { title: g.T.more, 'aria-label': g.T.more } } }), menu = slot(more, 'menu'), last = null;
        actions.forEach(function (a) {
            var group = grouped ? groupOf(a) : null;
            if (group && group !== last) { menu.appendChild(tpl('dg-menu-group', { text: group })); last = group; }
            append(g, menu, a, item, 'menu');
        });
        more.addEventListener('toggle', function () {   // near the lower edge of the list the menu opens upwards
            if (!more.open) return;
            var r = more.getBoundingClientRect(), list = g.el.scroller.getBoundingClientRect();
            more.classList.toggle('is-dropup', list.bottom - r.bottom < 180 && r.top - list.top > 140);
        });
        return more;
    }

    /** A one-row strip: a button and a menu, or, as a floating dock, a button and icons. */
    function stripActions(g, box, actions, item) {
        var dock = g.root.getAttribute('data-pems-variant') === 'floating-dock';
        if (!actions.length) return;
        var first = append(g, box, actions[0], item, 'primary');
        if (dock) {
            first.classList.add('pems-grid__dock-primary');
            actions.slice(1).forEach(function (a) { append(g, box, a, item, 'icon'); });
        } else if (actions.length > 1) {
            var more = moreMenu(g, actions.slice(1), item, true), toggle = slot(more, 'toggle');
            toggle.classList.remove('pems-grid__icon-btn');
            toggle.classList.add('btn', 'btn-sm', 'btn-outline-secondary', 'pems-grid__more-btn');
            toggle.appendChild(document.createTextNode(' ' + (g.T.more || 'Actions')));
            box.appendChild(more);
        }
    }

    function rowActions(g, box, c, actions, item) {
        var inline = Math.max(1, c.inlineActions);
        if (c.revealOnHover) box.classList.add('pems-grid__actions--hover');
        if (g.pane && Grid.previewOf(g, item)) box.appendChild(Grid.paneButton(g, item));
        actions.slice(0, inline).forEach(function (a) { append(g, box, a, item, 'icon'); });
        if (actions.length > inline) box.appendChild(moreMenu(g, actions.slice(inline), item, false));
    }

    function actionsCell(g, c, item) {
        var cell = tpl('dg-cell-actions');
        if (!item) return cell;
        var box = slot(cell, 'actions'), actions = c.actions.filter(function (a) { return holds(a.showWhen, item); });
        if (g.singleRow) stripActions(g, box, actions, item); else rowActions(g, box, c, actions, item);
        return cell;
    }

    Object.assign(Grid, {
        holds: holds, iconOf: iconOf, rowAction: rowAction, actionUrl: actionUrl, asked: asked, runRowAction: runRowAction, rowTarget: rowTarget,
        markRead: markRead, openRow: openRow, actionsCell: actionsCell, name: name
    });
})();
