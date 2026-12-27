// PEMS.UI uploader (SCRUM-580, #580, SCRUM-1249): <div data-pems-upload data-config="{...}"><input type="file"></div> is written by pems-field for a file field with an uploader (FieldDescriptor.Upload, SCRUM-1222). The input stays the real, posting control; this file adds
// drag and drop onto the box, icon file chips with sizes, built-in preview dialog (images, PDF, text), remove button, and client-side size/type validation.
(function () {
    'use strict';

    var Dom = window.PemsDom, tpl = Dom.tpl, slot = Dom.slot, fmt = Dom.fmt, isFa = Dom.isFa;

    function size(n) { return n >= 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1024)) + ' KB'; }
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

    function openPreview(file) {
        var dlg = tpl('up-preview', { title: file.name + ' (' + size(file.size) + ')' });
        var body = slot(dlg, 'body'), closeBtn = slot(dlg, 'close');
        var url = URL.createObjectURL(file);
        var n = (file.name || '').toLowerCase(), t = (file.type || '').toLowerCase();

        if (t.indexOf('image/') === 0 || /\.(png|jpe?g|gif|webp|bmp|svg)$/.test(n)) {
            var imgWrap = tpl('up-preview-img');
            var img = slot(imgWrap, 'img');
            img.alt = file.name;
            img.src = url;
            body.appendChild(imgWrap);
        } else if (t === 'application/pdf' || /\.pdf$/.test(n)) {
            var frameWrap = tpl('up-preview-frame');
            var frame = slot(frameWrap, 'frame');
            frame.title = file.name;
            frame.src = url;
            body.appendChild(frameWrap);
        } else if (t.indexOf('text/') === 0 || /\.(txt|csv|json|xml|md|log)$/.test(n)) {
            var preWrap = tpl('up-preview-text');
            var pre = slot(preWrap, 'text');
            var reader = new FileReader();
            reader.onload = function () { pre.textContent = String(reader.result || '').slice(0, 80000); };
            reader.readAsText(file);
            body.appendChild(preWrap);
        } else {
            var wrap = tpl('up-preview-fallback', {
                msg: isFa() ? 'پیش‌نمایش مستقیم برای این فرمت پشتیبانی نمی‌شود.' : 'Direct preview is not available for this file type.',
                dl: isFa() ? 'دانلود فایل' : 'Download file'
            });
            var ic = slot(wrap, 'icon');
            if (ic) ic.className = 'bi ' + fileIcon(file.name, file.type);
            var dl = slot(wrap, 'dl');
            if (dl) { dl.href = url; dl.download = file.name; }
            body.appendChild(wrap);
        }

        function cleanup() {
            URL.revokeObjectURL(url);
            if (dlg.parentNode) dlg.parentNode.removeChild(dlg);
        }
        closeBtn.setAttribute('aria-label', isFa() ? 'بستن' : 'Close');
        closeBtn.addEventListener('click', function () { dlg.close(); });
        dlg.addEventListener('click', function (e) { if (e.target === dlg) dlg.close(); });
        dlg.addEventListener('close', cleanup);
        document.body.appendChild(dlg);
        if (typeof dlg.showModal === 'function') dlg.showModal();
        else dlg.setAttribute('open', '');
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

    function init(root) {
        if (root.getAttribute('data-pems-upload-ready') !== null) return;
        root.setAttribute('data-pems-upload-ready', '');
        var cfg = {};
        try { cfg = JSON.parse(root.getAttribute('data-config') || '{}'); } catch (e) { cfg = {}; }
        var input = root.querySelector('input[type="file"]');
        if (!input) return;
        var t = cfg.texts || {};
        var shell = tpl('up-root', { drop: t.drop, choose: t.choose });
        var zone = slot(shell, 'zone'), list = slot(shell, 'list'), pick = slot(shell, 'choose'), msg = slot(shell, 'message');
        root.appendChild(shell);
        root.classList.add('is-enhanced');
        pick.addEventListener('click', function (e) { e.stopPropagation(); input.click(); });
        zone.addEventListener('click', function () { input.click(); });

        function problems(files) {
            var out = [];
            files.forEach(function (f) {
                if (cfg.maxBytes && f.size > cfg.maxBytes) out.push(fmt(t.tooBig, f.name, cfg.maxMb));
                else if (!allowed(f, cfg.accept)) out.push(fmt(t.wrongType, f.name, cfg.accept));
            });
            return out;
        }

        function render() {
            var files = Array.prototype.slice.call(input.files || []);
            list.textContent = '';
            var previewLabel = isFa() ? 'پیش‌نمایش' : 'Preview';
            var removeLabel = t.remove || (isFa() ? 'حذف' : 'Remove');
            files.forEach(function (f, i) {
                var row = tpl('up-file', { name: f.name, size: size(f.size) });
                var ic = slot(row, 'icon');
                if (ic) ic.className = 'bi ' + fileIcon(f.name, f.type) + ' pems-upload__ficon';
                var pv = slot(row, 'preview');
                if (pv) {
                    pv.setAttribute('title', previewLabel);
                    pv.setAttribute('aria-label', previewLabel + ' ' + f.name);
                    pv.addEventListener('click', function () { openPreview(f); });
                }
                var rm = slot(row, 'remove');
                if (rm) {
                    rm.setAttribute('title', removeLabel);
                    rm.setAttribute('aria-label', removeLabel + ' ' + f.name);
                    rm.addEventListener('click', function () { drop(i); });
                }
                list.appendChild(row);
            });
            var bad = problems(files);
            msg.textContent = bad.join(' ');
            input.setCustomValidity(bad.join(' '));
            root.classList.toggle('has-error', bad.length > 0);
            root.classList.toggle('has-files', files.length > 0);
        }

        function replace(files) {
            var dt = new DataTransfer();
            files.forEach(function (f) { dt.items.add(f); });
            input.files = dt.files;
            render();
        }
        function drop(index) { var files = Array.prototype.slice.call(input.files || []); files.splice(index, 1); replace(files); }

        input.addEventListener('change', render);
        ['dragenter', 'dragover'].forEach(function (ev) { zone.addEventListener(ev, function (e) { e.preventDefault(); zone.classList.add('is-over'); }); });
        ['dragleave', 'drop'].forEach(function (ev) { zone.addEventListener(ev, function (e) { e.preventDefault(); zone.classList.remove('is-over'); }); });
        zone.addEventListener('drop', function (e) {
            var dropped = Array.prototype.slice.call((e.dataTransfer && e.dataTransfer.files) || []);
            if (!dropped.length) return;
            replace(cfg.multiple ? Array.prototype.slice.call(input.files || []).concat(dropped) : dropped.slice(0, 1));
            input.dispatchEvent(new Event('input', { bubbles: true }));
        });
        render();
    }

    window.PemsUpload = { init: init, scan: Dom.mount('[data-pems-upload]', init), allowed: allowed, openPreview: openPreview };
})();
