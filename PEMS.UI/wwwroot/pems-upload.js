// PEMS.UI uploader: <div data-pems-upload data-config="{...}"><input type="file"></div> is written by pems-field for a file field with an uploader
// (FieldDescriptor.Upload). The input stays the real, posting control; this file adds drag and drop onto the box, a row per file with its icon and size, a
// preview (images, PDF, text), a remove button, and checks the size and the type before the post. With "piecesTo" the file goes there in pieces when the
// form is sent, and the form posts without it.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, fmt = Dom.fmt;

    function fileSize(n) { return n >= 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1024)) + ' KB'; }
    function fileIcon(name, type) {
        var n = (name || '').toLowerCase(), t = (type || '').toLowerCase();
        if (t.indexOf('image/') === 0 || /\.(png|jpe?g|gif|webp|bmp|svg)$/.test(n)) return 'bi-file-earmark-image';
        if (t === 'application/pdf' || /\.pdf$/.test(n)) return 'bi-file-earmark-pdf';
        if (/\.(xlsx?|csv)$/.test(n)) return 'bi-file-earmark-excel';
        if (/\.(docx?|rtf)$/.test(n)) return 'bi-file-earmark-word';
        if (/\.(pptx?)$/.test(n)) return 'bi-file-earmark-ppt';
        if (/\.(zip|rar|7z|tar|gz)$/.test(n)) return 'bi-file-earmark-zip';
        return 'bi-file-earmark-text';
    }

    // ---- the preview of a file that is chosen but not sent yet

    /** What the browser can show of a file: 'image', 'pdf', 'text' or ''. */
    function previewKind(file) {
        var name = (file.name || '').toLowerCase(), type = (file.type || '').toLowerCase();
        if (type.indexOf('image/') === 0 || /\.(png|jpe?g|gif|webp|bmp|svg)$/.test(name)) return 'image';
        if (type === 'application/pdf' || /\.pdf$/.test(name)) return 'pdf';
        return type.indexOf('text/') === 0 || /\.(txt|csv|json|xml|md|log)$/.test(name) ? 'text' : '';
    }

    var PREVIEW = {
        image: function (file, url) {
            var part = tpl('up-preview-img'), img = slot(part, 'img');
            img.alt = file.name;
            img.src = url;
            return part;
        },
        pdf: function (file, url) {
            var part = tpl('up-preview-frame'), frame = slot(part, 'frame');
            frame.title = file.name;
            frame.src = url;
            return part;
        },
        text: function (file) {
            var part = tpl('up-preview-text'), reader = new FileReader();
            reader.onload = function () { slot(part, 'text').textContent = String(reader.result || '').slice(0, 80000); };
            reader.readAsText(file);
            return part;
        },
        '': function (file, url, texts) {
            var part = tpl('up-preview-fallback', {
                msg: texts.noPreview,
                dl: texts.download
            });
            var link = slot(part, 'dl');
            slot(part, 'icon').className = 'bi ' + fileIcon(file.name, file.type);
            link.href = url;
            link.download = file.name;
            return part;
        }
    };

    function openPreview(file, texts) {
        var dialog = tpl('up-preview', { title: file.name + ' (' + fileSize(file.size) + ')' });
        var closer = slot(dialog, 'close'), url = URL.createObjectURL(file);
        slot(dialog, 'body').appendChild(PREVIEW[previewKind(file)](file, url, texts));
        closer.setAttribute('aria-label', texts.close);
        closer.addEventListener('click', function () { dialog.close(); });
        dialog.addEventListener('click', function (e) { if (e.target === dialog) dialog.close(); });
        dialog.addEventListener('close', function () { URL.revokeObjectURL(url); dialog.remove(); });
        document.body.appendChild(dialog);
        dialog.showModal();
    }

    // accept = ".xlsx,.xlsm,image/*,application/pdf": an extension, a type or a type family
    function allowed(file, accept) {
        if (!accept) return true;
        var name = file.name.toLowerCase(), type = (file.type || '').toLowerCase();
        return accept.split(',').some(function (raw) {
            var a = raw.trim().toLowerCase();
            if (!a) return false;
            if (a.charAt(0) === '.') return name.length > a.length && name.slice(-a.length) === a;
            if (a.slice(-2) === '/*') return type.indexOf(a.slice(0, -1)) === 0;
            return type === a;
        });
    }

    // ---- one uploader `u`: its input, settings, texts and elements

    function filesOf(u) { return Array.prototype.slice.call(u.input.files); }

    function problemOf(u, file) {
        if (u.cfg.maxBytes && file.size > u.cfg.maxBytes) return fmt(u.texts.tooBig, file.name, u.cfg.maxMb);
        return allowed(file, u.cfg.accept) ? '' : fmt(u.texts.wrongType, file.name, u.cfg.accept);
    }

    function fileRow(u, file, index) {
        var row = tpl('up-file', { name: file.name, size: fileSize(file.size) });
        function fileButton(name, label, run) {
            var b = slot(row, name);
            b.setAttribute('title', label);
            b.setAttribute('aria-label', label + ' ' + file.name);
            b.addEventListener('click', run);
        }
        slot(row, 'icon').className = 'bi ' + fileIcon(file.name, file.type) + ' pems-upload__ficon';
        fileButton('preview', u.texts.preview, function () { openPreview(file, u.texts); });
        fileButton('remove', u.texts.remove, function () {
            replace(u, filesOf(u).filter(function (f, i) { return i !== index; }));
        });
        return row;
    }

    function renderChosen(u) {
        var files = filesOf(u), bad = files.map(function (f) { return problemOf(u, f); }).filter(Boolean).join(' ');
        u.list.textContent = '';
        files.forEach(function (f, i) { u.list.appendChild(fileRow(u, f, i)); });
        u.message.textContent = bad;
        u.input.setCustomValidity(bad);
        u.root.classList.toggle('has-error', !!bad);
        u.root.classList.toggle('has-files', files.length > 0);
    }

    /** The files of an input change only as a whole; the events a choice by hand gives tell the form and the preview beside it. */
    function replace(u, files) {
        var transfer = new DataTransfer();
        files.forEach(function (f) { transfer.items.add(f); });
        u.input.files = transfer.files;
        ['input', 'change'].forEach(function (name) { u.input.dispatchEvent(new Event(name, { bubbles: true })); });
    }

    // ---- a file that is larger than a request may be

    var PIECE = 4 * 1048576, TRIES = 5, WAIT_MS = 2000;

    /** One piece; a connection that is gone for a moment is tried again, each piece knows its place. */
    function sendPiece(u, file, at, tries) {
        var url = u.cfg.piecesTo + '?at=' + at + '&whole=' + file.size;
        return window.PemsFetch.request(url, { method: 'POST', body: file.slice(at, at + PIECE), headers: { 'Content-Type': 'application/octet-stream' }, timeout: 120000 })
            .catch(function (e) {
                if (tries <= 1 || e.status === 409) throw e;
                return new Promise(function (go) { setTimeout(go, WAIT_MS); }).then(function () { return sendPiece(u, file, at, tries - 1); });
            });
    }

    function sendPieces(u, file, at) {
        u.sent.value = at / file.size;
        return at >= file.size ? Promise.resolve() : sendPiece(u, file, at, TRIES).then(function () { return sendPieces(u, file, at + PIECE); });
    }

    function sendFirst(u, e) {
        var file = filesOf(u)[0];
        if (!file || u.input.disabled) return;
        e.preventDefault();
        e.stopImmediatePropagation();
        if (!u.sent.hidden) return;   // on its way
        u.sent.hidden = false;
        u.sent.setAttribute('aria-label', file.name);
        u.message.textContent = '';
        sendPieces(u, file, 0).then(function () {
            u.input.disabled = true;
            u.input.form.requestSubmit();
        }, function (err) {
            err.reported = true;
            u.sent.hidden = true;
            u.message.textContent = u.texts.notSent;
        });
    }

    function initUpload(root) {
        var input = root.querySelector('input[type="file"]'), cfg = {};
        if (!input || root.hasAttribute('data-pems-upload-ready')) return;
        root.setAttribute('data-pems-upload-ready', '');
        try { cfg = JSON.parse(root.getAttribute('data-config') || '{}'); } catch (e) { /* no settings: no limits */ }
        var texts = cfg.texts || {}, shell = tpl('up-root', { drop: texts.drop, choose: texts.choose }), zone = slot(shell, 'zone');
        var u = { root: root, input: input, cfg: cfg, texts: texts, list: slot(shell, 'list'), message: slot(shell, 'message'), sent: slot(shell, 'sent') };
        root.appendChild(shell);
        root.classList.add('is-enhanced');
        slot(shell, 'choose').addEventListener('click', function (e) { e.stopPropagation(); input.click(); });
        zone.addEventListener('click', function () { input.click(); });
        input.addEventListener('change', function () { renderChosen(u); });
        ['dragenter', 'dragover', 'dragleave', 'drop'].forEach(function (type, i) {
            zone.addEventListener(type, function (e) { e.preventDefault(); zone.classList.toggle('is-over', i < 2); });
        });
        if (cfg.piecesTo) input.form.addEventListener('submit', function (e) { sendFirst(u, e); }, true);
        zone.addEventListener('drop', function (e) {
            var dropped = Array.prototype.slice.call((e.dataTransfer && e.dataTransfer.files) || []);
            if (!dropped.length) return;
            replace(u, cfg.multiple ? filesOf(u).concat(dropped) : dropped.slice(0, 1));
        });
        renderChosen(u);
    }

    window.PemsUpload = { init: initUpload, scan: Dom.mount('[data-pems-upload]', initUpload), allowed: allowed, openPreview: openPreview };
})();
