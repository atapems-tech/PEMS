// The values of the expression language (pems-expr.js): limits, errors, kinds, texts and dates. A value is null, a boolean, a number, a string, an array or a
// plain object. Runs in the browser (window.PemsExprParts) and in Node.
(function (root, factory) {
    if (typeof module === 'object' && module.exports) module.exports = factory();
    else root.PemsExprParts = factory();
})(typeof self !== 'undefined' ? self : this, function () {
    'use strict';

    var LIMITS = { length: 2000, nodes: 500, depth: 32, steps: 10000, string: 10000, array: 1000 };
    var DAY = 86400000;
    var LETTERS = { 'ي': 'ی', 'ى': 'ی', 'ك': 'ک', '\u0640': '', '\u200c': '', '\u200b': '', '\u200d': '' };   // tatweel and the joiners say nothing

    function error(code, message, position) {
        var e = new Error(message);
        e.name = 'ExpressionError';
        e.code = code;
        e.position = position === undefined ? -1 : position;
        return e;
    }

    function hasOwn(o, k) { return Object.prototype.hasOwnProperty.call(o, k); }
    function norm(v) { return v === undefined ? null : v; }
    function isMap(v) { return v !== null && typeof v === 'object' && !Array.isArray(v); }

    /** What a value is, for the messages. */
    function kind(v) {
        if (v === null || v === undefined) return 'nothing';
        if (Array.isArray(v)) return 'a list';
        return { boolean: 'a boolean', number: 'a number', string: 'a text' }[typeof v] || 'an object';
    }

    function truth(v) {
        if (v === null || v === undefined) return false;
        if (typeof v === 'boolean') return v;
        throw error('type', 'A condition must be true or false, not ' + kind(v) + '.');
    }

    /** The same kind and the same value; lists and objects are never equal. */
    function equal(a, b) { return norm(a) === norm(b) && (norm(a) === null || typeof a !== 'object'); }

    function get(target, name) {
        if (Array.isArray(target) || typeof target === 'string') return name === 'length' ? target.length : null;
        return isMap(target) && hasOwn(target, name) ? norm(target[name]) : null;
    }

    function getAt(target, at) {
        if (Array.isArray(target)) return Number.isInteger(at) && at >= 0 && at < target.length ? norm(target[at]) : null;
        return isMap(target) && typeof at === 'string' && hasOwn(target, at) ? norm(target[at]) : null;
    }

    function str(v, fn) {
        if (v === null) return '';
        if (typeof v === 'string') return v;
        throw error('type', fn + ' needs a text, not ' + kind(v) + '.');
    }

    function num(v, fn) {
        if (typeof v === 'number') return v;
        throw error('type', fn + ' needs a number, not ' + kind(v) + '.');
    }

    /** A text for comparing: one form of the Persian and Arabic letters and digits, single spaces, lower case. */
    function normalizeText(s) {
        return s.replace(/[يىك\u0640\u200c\u200b\u200d]/g, function (ch) { return LETTERS[ch]; })
            .replace(/[۰-۹٠-٩]/g, function (ch) { return String(ch.charCodeAt(0) & 15); })
            .replace(/\s+/g, ' ').trim().toLowerCase();
    }

    /** The day a text starts with (yyyy-MM-dd) as a UTC date; null when it is none. */
    function parseDate(v) {
        var m = typeof v === 'string' ? /^(\d{4})-(\d{2})-(\d{2})/.exec(v) : null;
        if (!m) return null;
        var y = +m[1], mo = +m[2], d = +m[3], dt = new Date(Date.UTC(y, mo - 1, d));
        return y >= 1 && dt.getUTCFullYear() === y && dt.getUTCMonth() === mo - 1 && dt.getUTCDate() === d ? dt : null;
    }

    /** A date-time (yyyy-MM-dd, with or without a time) in milliseconds; null when it is none. */
    function moment(v) {
        var day = parseDate(v), at = day && /^.{10}(?:[T ](\d{2}):(\d{2})(?::(\d{2}))?)?/.exec(v);
        return day && day.getTime() + (+(at[1] || 0) * 3600 + +(at[2] || 0) * 60 + +(at[3] || 0)) * 1000;
    }

    function dayText(ms) { return new Date(ms).toISOString().slice(0, 10); }
    function timeText(ms) { return new Date(ms).toISOString().slice(0, 19); }

    /** A moment of the world in the local time of this machine, as a text without a zone. */
    function localText(ms) { return timeText(ms - new Date(ms).getTimezoneOffset() * 60000); }

    var persian = new Intl.DateTimeFormat('en-u-ca-persian-nu-latn', { year: 'numeric', month: 'numeric', day: 'numeric', timeZone: 'UTC' });
    function jalali(dt) {
        var o = {};
        persian.formatToParts(dt).forEach(function (x) { if (x.type === 'year' || x.type === 'month' || x.type === 'day') o[x.type] = +x.value; });
        return o;
    }

    return {
        LIMITS: LIMITS, DAY: DAY, error: error, hasOwn: hasOwn, norm: norm, kind: kind, truth: truth, equal: equal, get: get, getAt: getAt, str: str, num: num,
        normalizeText: normalizeText, parseDate: parseDate, moment: moment, dayText: dayText, timeText: timeText, localText: localText, jalali: jalali
    };
});
