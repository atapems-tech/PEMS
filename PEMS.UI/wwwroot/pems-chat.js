// PEMS.UI chat panel (component "chat-panel"). <div data-pems-chat data-config="{...}"> is written by the component; this script reads the history of the user
// from a data source (GET cfg.history -> { items, total }, newest first), posts a question to a stored action (POST cfg.ask { <askField>: text }, JSON,
// antiforgery token) and shows the history again, because the action stores the answer. Clear posts to cfg.clear. Enter sends, Shift+Enter is a new line. Messages are text, never markup.
// All markup is a registered script template (chat-*). Logical properties only: RTL and LTR.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, text = Dom.text;

    // ---- one panel `c`: its elements, settings and state

    function buildChat(root) {
        var cfg = JSON.parse(root.getAttribute('data-config')), T = cfg.texts, shell = tpl('chat-root', { label: T.label, send: T.send, clear: T.clear });
        var c = {
            root: root, cfg: cfg, T: T, busy: false, generation: 0, log: slot(shell, 'log'), form: slot(shell, 'form'), input: slot(shell, 'text'),
            send: slot(shell, 'send'), clear: slot(shell, 'clear'), status: slot(shell, 'status')
        };
        root.appendChild(shell);
        c.log.style.maxBlockSize = cfg.height + 'px';
        c.input.setAttribute('placeholder', T.placeholder);
        c.input.setAttribute('maxlength', String(cfg.maxLength));
        if (!cfg.clear) c.clear.hidden = true;
        return c;
    }

    function sayChat(c, message, bad) {
        c.status.textContent = message || '';
        c.status.classList.toggle('is-error', !!bad);
    }

    function setBusy(c, on) {
        c.busy = c.send.disabled = c.clear.disabled = c.input.readOnly = on;
        c.root.classList.toggle('is-busy', on);
    }

    function bubble(who, message, user, time) {
        var m = tpl('chat-msg', { who: who, text: message, time: time || '' });
        m.classList.add(user ? 'is-user' : 'is-assistant');
        if (!time) slot(m, 'time').hidden = true;
        return m;
    }

    /** The rows come newest first; the log reads from the oldest to the newest. */
    function showMessages(c, items, total) {
        var F = c.cfg.fields, user = text(c.cfg.userRole).toLowerCase(), rows = items.slice().reverse();
        c.log.textContent = '';
        sayChat(c, !rows.length ? c.T.empty : total > rows.length ? Dom.fmt(c.T.limited, rows.length, total) : '');
        if (!rows.length) return;
        rows.forEach(function (item) {
            var own = text(item[F.role] || '').toLowerCase() === user;
            c.log.appendChild(bubble(own ? c.T.you : c.T.assistant, text(item[F.content]), own, text(item[F.time]).replace('T', ' ').slice(0, 16)));
        });
        c.log.scrollTop = c.log.scrollHeight;
    }

    function loadMessages(c) {
        var mine = ++c.generation;
        sayChat(c, c.T.loading);
        return Dom.getPage(c.cfg.history, { page: '1', pageSize: '500', sort: '-id' })
            .then(function (data) { if (mine === c.generation) showMessages(c, data.items || [], data.total); })
            .catch(function () { if (mine === c.generation) sayChat(c, c.T.error, true); });
    }

    /** Shows the question and a waiting answer at once; the stored history takes their place when the action has answered. */
    function sendQuestion(c) {
        var question = c.input.value.trim(), body = {};
        if (!question) c.input.focus();
        if (c.busy || !question) return;
        var mine = bubble(c.T.you, question, true), wait = bubble(c.T.assistant, c.T.thinking, false);
        wait.classList.add('is-pending');
        wait.setAttribute('aria-busy', 'true');
        setBusy(c, true);
        sayChat(c, '');
        c.log.appendChild(mine);
        c.log.appendChild(wait);
        c.log.scrollTop = c.log.scrollHeight;
        body[c.cfg.askField] = question;
        Dom.postJson(c.cfg.ask, body).then(function () { c.input.value = ''; return loadMessages(c); })
            .catch(function () { wait.remove(); mine.remove(); sayChat(c, c.T.error, true); })
            .then(function () { setBusy(c, false); c.input.focus(); });
    }

    function clearChat(c) {
        if (c.busy || !c.cfg.clear) return;
        setBusy(c, true);
        Dom.postJson(c.cfg.clear, {}).then(function () { return loadMessages(c); })
            .catch(function () { sayChat(c, c.T.error, true); })
            .then(function () { setBusy(c, false); });
    }

    function initChat(root) {
        if (root.hasAttribute('data-pems-chat-ready')) return;
        root.setAttribute('data-pems-chat-ready', '');
        var c = buildChat(root);
        c.form.addEventListener('submit', function (e) { e.preventDefault(); sendQuestion(c); });
        c.input.addEventListener('keydown', function (e) {
            if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
            e.preventDefault();
            c.form.requestSubmit();
        });
        c.clear.addEventListener('click', function () { clearChat(c); });
        loadMessages(c);
        root.pemsChat = { reload: function () { return loadMessages(c); } };
    }

    window.PemsChat = { init: initChat, scan: Dom.mount('[data-pems-chat]', initChat) };
})();
