// The functions of the expression language (pems-expr.js): name -> { min, max, run(a, env) }, with the least and the most number of arguments. run gets the
// values of the arguments; env has ctx, today and now. A lazy function gets the parts themselves and reads only what it needs. Every function gives the answer
// of the server engine (Expression.cs); tools/js-tests/expression-cases.json checks both. Runs in the browser and in Node.
(function (root, factory) {
    if (typeof module === 'object' && module.exports) module.exports = factory(require('./pems-expr-values.js'));
    else root.PemsExprParts.FUNCTIONS = factory(root.PemsExprParts);
})(typeof self !== 'undefined' ? self : this, function (V) {
    'use strict';

    var str = V.str, num = V.num, equal = V.equal, parseDate = V.parseDate, moment = V.moment;
    var WEEK = ['sunday', 'monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday'];
    var ENTITIES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };
    var FUNCTIONS = {};   // the number of arguments of every function is here too: the parser reads min and max

    function define(name, min, max, run) { FUNCTIONS[name] = { min: min, max: max, run: run }; }

    /** A function of a first value that gives nothing for nothing. */
    function ofValue(name, min, max, run) { define(name, min, max, function (a, env) { return a[0] === null ? null : run(a, env); }); }

    /** A function of one text (the first argument) that gives nothing for nothing. */
    function ofText(name, run, max) { ofValue(name, max || 1, max || 1, function (a) { return run(str(a[0], name), a); }); }

    function fail(message) { throw V.error('type', message); }
    function isText(v) { return typeof v === 'string'; }
    function present(list) { return list.filter(function (e) { return e !== null; }); }
    function joinedWords(text) { return text.split(/\s+/).filter(Boolean).join(' '); }

    // ---- choosing

    /** Pairs of a test and a value: the value of the first test that fits, else the last part when it stands alone, else nothing. */
    function chosen(parts, ev, from, fits) {
        for (var i = from; i + 1 < parts.length; i += 2) if (fits(ev(parts[i]))) return ev(parts[i + 1]);
        return i < parts.length ? ev(parts[i]) : null;
    }

    FUNCTIONS['if'] = { min: 3, max: Infinity, lazy: true, run: function (parts, ev) { return chosen(parts, ev, 0, V.truth); } };   // if(a, x, b, y, else)
    FUNCTIONS.pick = {   // pick(value, 'a', x, 'b', y, else)
        min: 3, max: Infinity, lazy: true,
        run: function (parts, ev) {
            var value = ev(parts[0]);
            return chosen(parts, ev, 1, function (option) { return equal(value, option); });
        }
    };
    FUNCTIONS.given = {   // given(a, b, else): the first that is not empty
        min: 2, max: Infinity, lazy: true,
        run: function (parts, ev) {
            for (var i = 0; i + 1 < parts.length; i++) { var v = ev(parts[i]); if (!FUNCTIONS.isEmpty.run([v])) return v; }
            return ev(parts[parts.length - 1]);
        }
    };
    FUNCTIONS.coalesce = {
        min: 1, max: Infinity, lazy: true,
        run: function (parts, ev) {
            for (var i = 0; i < parts.length; i++) { var v = ev(parts[i]); if (v !== null) return v; }
            return null;
        }
    };

    // ---- texts and lists

    define('isEmpty', 1, 1, function (a) { return a[0] === null || (isText(a[0]) && a[0].trim() === '') || (Array.isArray(a[0]) && a[0].length === 0); });
    define('len', 1, 1, function (a) {
        if (a[0] === null) return 0;
        return isText(a[0]) || Array.isArray(a[0]) ? a[0].length : fail('len needs a text or a list, not ' + V.kind(a[0]) + '.');
    });
    define('contains', 2, 2, function (a) {
        if (isText(a[0]) && isText(a[1])) return a[0].indexOf(a[1]) >= 0;
        return Array.isArray(a[0]) && a[0].some(function (e) { return equal(e, a[1]); });
    });
    define('startsWith', 2, 2, function (a) { return isText(a[0]) && isText(a[1]) && a[0].startsWith(a[1]); });
    define('endsWith', 2, 2, function (a) { return isText(a[0]) && isText(a[1]) && a[0].endsWith(a[1]); });
    define('isLetter', 1, 1, function (a) { return isText(a[0]) && /^\p{L}+$/u.test(a[0]); });
    ofText('lower', function (s) { return s.toLowerCase(); });
    ofText('upper', function (s) { return s.toUpperCase(); });
    ofText('trim', function (s) { return s.trim(); });
    ofText('normalize', V.normalizeText);
    define('sameText', 2, 2, function (a) {
        var one = str(a[0], 'sameText').trim().toLowerCase();
        return one !== '' && one === str(a[1], 'sameText').trim().toLowerCase();
    });
    ofText('collapse', joinedWords);
    ofText('digits', function (s) { return s.replace(/[^0-9]/g, ''); });
    ofText('alphanumeric', function (s) { return s.replace(/[^\p{L}\p{Nd}]|[\u{10000}-\u{10ffff}]/gu, ''); });

    /** The items of the first list that are not in the second; null is an empty list. */
    define('except', 2, 2, function (a) {
        function isListOrEmpty(v) { return v === null || Array.isArray(v); }
        if (!isListOrEmpty(a[0]) || !isListOrEmpty(a[1])) fail('except needs two lists, not ' + V.kind(a[0]) + ' and ' + V.kind(a[1]) + '.');
        return (a[0] || []).filter(function (e) { return !(a[1] || []).some(function (k) { return equal(e, k); }); });
    });

    /** Every occurrence, case counts; an empty search text changes nothing. */
    ofText('replace', function (s, a) {
        var find = str(a[1], 'replace');
        return find ? s.split(find).join(str(a[2], 'replace')) : s;
    }, 3);

    function cutFunction(name, cut) {
        ofText(name, function (s, a) { return cut(s, Math.min(Math.max(Math.floor(num(a[1], name)), 0), s.length)); }, 2);
    }
    cutFunction('left', function (s, n) { return s.slice(0, n); });
    cutFunction('right', function (s, n) { return s.slice(s.length - n); });

    ofText('before', function (s, a) {
        var mark = str(a[1], 'before'), at = mark ? s.indexOf(mark) : -1;
        return at < 0 ? s : s.slice(0, at);
    }, 2);
    ofText('after', function (s, a) {
        var mark = str(a[1], 'after'), at = mark ? s.indexOf(mark) : -1;
        return at < 0 ? '' : s.slice(at + mark.length);
    }, 2);

    /** The text without every part from a start mark to its end mark (a part inside a part belongs to it), each replaced by a space. */
    ofText('without', function (s, a) {
        var from = str(a[1], 'without'), to = str(a[2], 'without'), kept = '', depth = 0, at = 0;
        if (!from || !to) return s;
        while (at < s.length) {
            if (s.startsWith(from, at)) { if (depth++ === 0) kept += ' '; at += from.length; }
            else if (depth > 0 && s.startsWith(to, at)) { depth--; at += to.length; }
            else { if (depth === 0) kept += s[at]; at++; }
        }
        return kept;
    }, 3);

    ofValue('padLeft', 2, 3, function (a) {
        var width = num(a[1], 'padLeft'), pad = a.length > 2 ? str(a[2], 'padLeft') : ' ';
        if (width !== Math.floor(width) || width < 0 || width > 200 || pad.length !== 1) fail('padLeft takes a width from 0 to 200 and one character.');
        return str(a[0], 'padLeft').padStart(width, pad);
    });

    /** The words of a rich text: tags inside a word join it, other tags part it. */
    ofText('plainText', function (s) {
        var text = s.replace(/<\/?(?:a|b|i|u|s|em|strong|span|font|sub|sup|small|mark|code)(?:[\s\/][^>]*)?>/gi, '').replace(/<[^>]*>/g, ' ');
        return joinedWords(text.replace(/&nbsp;|&#160;/g, ' ').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'")
            .replace(/&amp;/g, '&'));
    });

    // ---- {{name}} tokens in texts

    var TOKEN = /\{\{\s*([A-Za-z]+)\s*\}\}/g;

    /** The distinct tokens of the texts, in order of first use; a null text has none. */
    define('tokens', 1, Infinity, function (a) {
        var found = [];
        present(a).forEach(function (v) {
            str(v, 'tokens').replace(TOKEN, function (whole, name) { if (found.indexOf(name) < 0) found.push(name); return whole; });
        });
        return found;
    });

    /** A text and then pairs of a name and a value; a token without a value stays. */
    function filler(name, show) {
        ofValue(name, 3, Infinity, function (a) {
            if (a.length % 2 === 0) throw V.error('arity', name + ' needs a text and then pairs of a name and a value.');
            var fills = Object.create(null);
            for (var i = 1; i < a.length; i += 2) if (a[i + 1] !== null) fills[str(a[i], name).toLowerCase()] = str(a[i + 1], name);
            return str(a[0], name).replace(TOKEN, function (whole, token) {
                var fill = fills[token.toLowerCase()];
                return fill === undefined ? whole : show(fill);
            });
        });
    }
    filler('fillTokens', function (fill) { return fill; });
    filler('fillTokensHtml', function (fill) { return fill.replace(/[&<>"']/g, function (c) { return ENTITIES[c]; }); });

    // ---- patterns

    function pattern(name, source, whole) {
        if (source.length === 0 || source.length > 200) fail(name + ' takes a pattern of 1 to 200 characters.');
        return function () {
            try { return new RegExp(whole ? '^(?:' + source + ')$' : source); }
            catch (e) { return fail('The pattern of ' + name + ' is not a valid pattern.'); }
        };
    }
    define('matches', 2, 2, function (a) {
        var re = pattern('matches', str(a[1], 'matches'), true);
        return a[0] === null ? null : re().test(str(a[0], 'matches'));
    });

    /** The first part of the text that fits the pattern; none gives nothing. */
    define('firstMatch', 2, 2, function (a) {
        var re = pattern('firstMatch', str(a[1], 'firstMatch'), false), hit = a[0] === null ? null : re().exec(str(a[0], 'firstMatch'));
        return hit && hit[0] ? hit[0] : null;
    });
    define('isUrl', 1, 1, function (a) {
        if (!isText(a[0]) || a[0] !== a[0].trim() || !/^https?:\/\//i.test(a[0])) return false;
        try { return new URL(a[0]).hostname.length > 0; } catch (e) { return false; }
    });

    // ---- numbers

    define('number', 1, 1, function (a) {
        if (typeof a[0] === 'number') return a[0];
        var text = isText(a[0]) ? V.normalizeText(a[0]) : '';
        return /^-?\d+(\.\d+)?$/.test(text) ? parseFloat(text) : null;
    });
    function shown(v) {
        if (v === null) return '';
        return typeof v === 'object' ? fail('text cannot show ' + V.kind(v) + '.') : String(v);
    }
    define('text', 1, 1, function (a) { return shown(a[0]); });

    /** Ten to the number of digits asked for (none without the argument), 0 to 6. */
    function digitsOf(a, name) {
        var digits = a.length > 1 ? Math.trunc(num(a[1], name)) : 0;
        return digits < 0 || digits > 6 ? fail(name + ' takes 0 to 6 digits.') : digits;
    }
    function round(x, digits) { var f = Math.pow(10, digits); return Math.sign(x) * Math.floor(Math.abs(x) * f + 0.5) / f; }   // a half goes away from zero

    ofValue('round', 1, 2, function (a) { var digits = digitsOf(a, 'round'); return round(num(a[0], 'round'), digits); });

    /** An exact half goes to the even neighbour. */
    ofValue('roundEven', 1, 2, function (a) {
        var f = Math.pow(10, digitsOf(a, 'roundEven')), x = num(a[0], 'roundEven') * f, low = Math.floor(x), rest = x - low;
        return (rest > 0.5 || (rest === 0.5 && low % 2 !== 0) ? low + 1 : low) / f;
    });

    /** A number as a text with commas between the thousands. */
    ofValue('grouped', 1, 2, function (a) {
        var digits = digitsOf(a, 'grouped'), amount = num(a[0], 'grouped');
        if (Math.abs(amount) >= 1e15) fail('grouped takes a number below 1e15.');
        var parts = (round(amount, digits) + 0).toFixed(digits).split('.');
        return parts[0].replace(/\B(?=(\d{3})+$)/g, ',') + (parts.length > 1 ? '.' + parts[1] : '');
    });
    ofValue('abs', 1, 1, function (a) { return Math.abs(num(a[0], 'abs')); });

    /** The least or the greatest of numbers, or of texts and so of dates; nothing is left out. */
    function extreme(name, better) {
        define(name, 1, Infinity, function (a) {
            var given = present(a), texts = given.every(isText);
            if (!given.length) return null;
            if (!texts) given.forEach(function (e) { num(e, name); });
            return given.reduce(function (best, e) { return better(e, best) ? e : best; });
        });
    }
    extreme('min', function (a, b) { return a < b; });
    extreme('max', function (a, b) { return a > b; });
    define('sum', 1, 1, function (a) { return Array.isArray(a[0]) ? present(a[0]).reduce(function (s, e) { return s + num(e, 'sum'); }, 0) : null; });

    // ---- dates (yyyy-MM-dd) and date-times (yyyy-MM-ddTHH:mm:ss)

    function ofDate(name, read) { define(name, 1, 1, function (a) { var d = parseDate(a[0]); return d && read(d); }); }
    ofDate('year', function (d) { return d.getUTCFullYear(); });
    ofDate('month', function (d) { return d.getUTCMonth() + 1; });
    ofDate('day', function (d) { return d.getUTCDate(); });
    /** The day of a date or a date-time as a text; "" for nothing. */
    define('dateOf', 1, 1, function (a) { return shown(a[0]).slice(0, 10); });
    ofDate('jalaliYear', function (d) { return V.jalali(d).year; });
    ofDate('jalaliMonth', function (d) { return V.jalali(d).month; });
    ofDate('jalaliDay', function (d) { return V.jalali(d).day; });
    define('today', 0, 0, function (a, env) { return env.today; });
    define('now', 0, 0, function (a, env) { return env.now || (env.today.length > 10 ? env.today : env.today + 'T00:00:00'); });
    define('addDays', 2, 2, function (a) { var d = parseDate(a[0]); return d && typeof a[1] === 'number' ? V.dayText(d.getTime() + a[1] * V.DAY) : null; });
    /** The state of a due date: Unknown, Overdue, DueSoon (within the days given) or OK. */
    define('dueState', 2, 2, function (a, env) {
        var due = parseDate(a[0]), first = parseDate(env.today);
        if (!due) return 'Unknown';
        if (due < first) return 'Overdue';
        return typeof a[1] === 'number' && due.getTime() <= first.getTime() + a[1] * V.DAY ? 'DueSoon' : 'OK';
    });
    define('diffDays', 2, 2, function (a) { var d = parseDate(a[0]), from = parseDate(a[1]); return d && from ? (d - from) / V.DAY : null; });

    /** Days that are not the day off (friday when no other is given). */
    define('addWorkingDays', 2, 3, function (a) {
        var off = a.length > 2 && a[2] !== null ? str(a[2], 'addWorkingDays') : 'friday', dayOff = WEEK.indexOf(off.toLowerCase());
        if (dayOff < 0) fail("addWorkingDays needs a day of the week as its day off, not '" + off + "'.");
        var d = parseDate(a[0]), days = a[1];
        if (!d || typeof days !== 'number') return null;
        if (days !== Math.floor(days) || days < 0 || days > 3660) fail('addWorkingDays takes a whole number of days from 0 to 3660.');
        for (var added = 0; added < days;) { d = new Date(d.getTime() + V.DAY); if (d.getUTCDay() !== dayOff) added++; }
        return V.dayText(d.getTime());
    });

    /** The hours from the second date-time to the first; a date is its midnight. */
    define('diffHours', 2, 2, function (a) {
        var to = moment(a[0]), from = moment(a[1]);
        return to === null || from === null ? null : (to - from) / 3600000;
    });
    define('addHours', 2, 2, function (a) {
        var at = moment(a[0]);
        return at === null || typeof a[1] !== 'number' ? null : V.timeText(at + Math.round(a[1] * 3600000));
    });

    /** A universal date-time in the local time. */
    define('localTime', 1, 1, function (a) {
        var at = isText(a[0]) && a[0].length > 10 ? moment(a[0]) : null;
        return at === null ? null : V.localText(at);
    });

    // ---- the user

    function owns(name, list) {
        define(name, 1, 1, function (a, env) {
            var owned = env.ctx.user && env.ctx.user[list];
            return isText(a[0]) && Array.isArray(owned) && owned.indexOf(a[0]) >= 0;
        });
    }
    owns('hasRole', 'roles');
    owns('hasPermission', 'permissions');

    return FUNCTIONS;
});
