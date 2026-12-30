// PEMS.UI client error handling. One fetch wrapper, one toast, global capture of script errors. Vanilla, offline, no inline handlers.
//   PemsFetch.request(url, options) -> Promise<Response>   rejects with PemsFetchError on a network failure, a timeout or a non-2xx status
//   PemsFetch.json(url, options)    -> Promise<any>        the same, and parses a JSON body (204 gives null)
//     options: method, headers, body, timeout (ms, default 30000), retry (extra tries for GET and HEAD only, default 2), signal, quiet (true: no toast)
//     adds the antiforgery header on unsafe verbs (the page's __RequestVerificationToken input), aborts in-flight calls when the page is left,
//     reads application/problem+json (RFC 9457) and the X-Trace-Id header (the same reference the server logged), retries only idempotent requests
//     with backoff on a network failure or a 502/503/504, and shows ONE toast per failed call: the localised message plus the reference with a copy button.
//   PemsFetch.answer(url, options)  -> Promise<Response>   for a script with its own place for a failure (a status line, a kept value): the browser's fetch with
//     the token and as a request of a script. A refusal is an answer, whose reason the caller shows; no toast, no second try, no time limit.
// An ended session is told here for all of them, once per request and whatever the options say: the server answers a script with 401 instead of the sign-in
// page, the user reads "sign in again", and the promise rejects, so nothing is said to be saved.
//   PemsFetch.toast(error)          shows the toast for an error the caller caught (does nothing twice for the same error)
//   PemsErrors.show(message, traceId)   the same toast for a message that did not come from a request
// A failure nobody caught (window.onerror, unhandledrejection) shows the generic message; a PemsFetchError that was already shown stays silent.
// Texts are inputs: the layout puts the localised messages on <body data-pems-error-generic / -offline / -timeout / -signin / -forbidden / -notfound /
// -conflict / -invalid / -toomany / -unavailable / -server / -reference / -copy / -copied / -close>.
(function () {
    'use strict';

    var inflight = new Set();
    var areaNode = null;
    var recent = Object.create(null);

    function errorText(name, fallback) {
        var body = document.body;
        return (body && body.getAttribute('data-pems-error-' + name)) || fallback || '';
    }

    function PemsFetchError(message, details) {
        var e = new Error(message);
        e.name = 'PemsFetchError';
        e.status = details.status || 0;
        e.traceId = details.traceId || '';
        e.problem = details.problem || null;
        e.kind = details.kind || 'http';       // http, offline, timeout
        e.reported = false;
        return e;
    }

    function messageFor(err) {
        if (err.kind === 'offline') return errorText('offline', 'No connection.');
        if (err.kind === 'timeout') return errorText('timeout', 'The server took too long to answer.');
        switch (err.status) {
            case 401: return errorText('signin', 'Sign in again to continue.');
            case 403: return errorText('forbidden', 'You are not allowed to do this.');
            case 404: return errorText('notfound', 'The record was not found.');
            case 409: case 412: return errorText('conflict', 'The record was changed by someone else.');
            case 400: case 422: return errorText('invalid', 'The data is not valid.');
            case 429: return errorText('toomany', 'Too many requests, wait a moment.');
            case 503: return errorText('unavailable', 'The service is not available, try again.');
            default:
                return err.status >= 500
                    ? errorText('server', 'The server could not complete the request.')
                    : errorText('generic', 'Something went wrong.');
        }
    }

    function area() {
        if (areaNode && document.body.contains(areaNode)) return areaNode;
        areaNode = window.PemsTemplate.clone('pems-error-toasts');
        document.body.appendChild(areaNode);
        return areaNode;
    }

    function copy(value, button) {
        function showCopied() { button.textContent = errorText('copied', 'Copied'); }
        if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(value).then(showCopied, function () { });
        else {
            var tmp = window.PemsTemplate.clone('pems-copy-buffer'); tmp.value = value; document.body.appendChild(tmp); tmp.select();
            try { document.execCommand('copy'); showCopied(); } catch (e) { /* not copied */ }
            document.body.removeChild(tmp);
        }
    }

    function showToast(message, traceId) {
        if (!document.body) return;
        var key = message + '|' + (traceId || '');
        var now = Date.now();
        if (recent[key] && now - recent[key] < 2000) return;          // the same failure twice in a row is one toast
        recent[key] = now;

        var toast = window.PemsTemplate.fill(window.PemsTemplate.clone('pems-error-toast'), {
            message: message,
            ref: traceId ? {} : null,
            label: errorText('reference', 'Reference') + ': ',
            code: traceId || '',
            copy: errorText('copy', 'Copy'),
            close: { text: '×', attrs: { 'aria-label': errorText('close', 'Close') } }
        });
        var copyBtn = toast.querySelector('[data-slot=copy]');
        if (copyBtn) copyBtn.addEventListener('click', function () { copy(traceId, copyBtn); });
        toast.querySelector('[data-slot=close]').addEventListener('click', function () { toast.remove(); });
        area().appendChild(toast);
        setTimeout(function () { toast.remove(); }, 12000);
    }

    function toast(err) {
        if (!err || err.reported) return;
        err.reported = true;
        showToast(messageFor(err), err.traceId);
    }

    /** The headers of a request: X-Requested-With makes the server refuse a script (401, 403) where it sends a page on to another one. */
    function headersFor(url, options) {
        var headers = Object.assign({ 'X-Requested-With': 'XMLHttpRequest' }, options.headers);
        if (/^(GET|HEAD|OPTIONS)$/i.test(options.method || 'GET') || headers['RequestVerificationToken'] || headers['X-CSRF-TOKEN']) return headers;
        var token = window.PemsDom.token();
        if (token) headers[/^\/api(\/|$)/.test(url) ? 'X-CSRF-TOKEN' : 'RequestVerificationToken'] = token;
        return headers;
    }

    function answer(url, options) {
        var init = Object.assign({ credentials: 'same-origin' }, options, { headers: headersFor(url, options || {}) });
        return fetch(url, init).then(function (res) {
            if (res.status !== 401) return res;
            var ended = PemsFetchError('http 401', { status: 401, traceId: res.headers.get('X-Trace-Id') });
            toast(ended);
            throw ended;
        });
    }

    function sleep(ms) { return new Promise(function (r) { setTimeout(r, ms); }); }

    function fetchOnce(url, options, timeout) {
        var controller = new AbortController();
        var timedOut = false;
        var timer = setTimeout(function () { timedOut = true; controller.abort(); }, timeout);
        if (options.signal) options.signal.addEventListener('abort', function () { controller.abort(); });
        inflight.add(controller);
        return answer(url, Object.assign({}, options, { signal: controller.signal })).catch(function (e) {
            if (e && e.name === 'PemsFetchError') throw e;
            if (timedOut) throw PemsFetchError('timeout', { kind: 'timeout' });
            if (e && e.name === 'AbortError') { var a = PemsFetchError('aborted', { kind: 'aborted' }); a.reported = true; throw a; }
            throw PemsFetchError('offline', { kind: 'offline' });
        }).finally(function () { clearTimeout(timer); inflight.delete(controller); });
    }

    function readProblem(res) {
        var type = res.headers.get('content-type') || '';
        if (type.indexOf('json') === -1) return Promise.resolve(null);
        return res.clone().json().then(function (j) { return j; }, function () { return null; });
    }

    function request(url, options) {
        options = options || {};
        var method = (options.method || 'GET').toUpperCase();
        var timeout = options.timeout || 30000;
        var tries = /^(GET|HEAD)$/.test(method) ? (options.retry == null ? 2 : options.retry) : 0;

        function attempt(n) {
            return fetchOnce(url, options, timeout).then(function (res) {
                if (res.ok) return res;
                var retryable = tries > n && (res.status === 502 || res.status === 503 || res.status === 504);
                if (retryable) return sleep(300 * Math.pow(2, n)).then(function () { return attempt(n + 1); });
                return readProblem(res).then(function (problem) {
                    throw PemsFetchError('http ' + res.status, {
                        status: res.status, traceId: res.headers.get('X-Trace-Id') || (problem && problem.traceId) || '', problem: problem
                    });
                });
            }, function (e) {
                if (e.kind === 'offline' && tries > n) return sleep(300 * Math.pow(2, n)).then(function () { return attempt(n + 1); });
                throw e;
            });
        }
        return attempt(0).catch(function (e) {
            if (e && e.name === 'PemsFetchError' && !options.quiet) toast(e);
            throw e;
        });
    }

    function json(url, options) {
        return request(url, options).then(function (res) {
            return res.status === 204 ? null : res.json();
        });
    }

    // leaving the page cancels what is still running, without a toast
    window.addEventListener('pagehide', function () { inflight.forEach(function (c) { c.abort(); }); });

    // a failure nobody caught
    window.addEventListener('unhandledrejection', function (e) {
        var r = e.reason;
        if (r && r.name === 'PemsFetchError') { toast(r); return; }
        if (r && r.name === 'AbortError') return;
        if (window.console) console.error(r);
        showToast(errorText('generic', 'Something went wrong.'));
    });
    window.addEventListener('error', function (e) {
        if (e.target && e.target !== window) return;                       // a missing image or script is not a script error
        if (/ResizeObserver loop/.test(e.message || '')) return;
        if (window.console) console.error(e.error || e.message);
        showToast(errorText('generic', 'Something went wrong.'));
    });

    window.PemsFetch = { request: request, json: json, answer: answer, toast: toast };
    window.PemsErrors = { show: showToast };
})();
