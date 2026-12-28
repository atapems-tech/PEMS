// PEMS expression language in the browser. The same grammar and meaning as PEMS.Application/Expressions/Expression.cs: tools/js-tests/expression-cases.json is
// run by both, so one expression gives one result on the server and in the browser. No statements, no loops, no assignment, no access to the page or to any
// object outside the context: only the functions of pems-expr-functions.js. Loaded after its parts pems-expr-values, -functions and -parse.
//   var e = PemsExpr.compile("values.amount > 100 and 'Admin' in user.roles", ['values', 'user']);
//   e.evaluate({ values: {...}, user: {...} }, '2026-11-16')   // the second argument is "today" (yyyy-MM-dd), so a result is repeatable
//   e.condition(ctx, today)                                    // true / false (nothing = false), any other result throws
(function (root, factory) {
    if (typeof module === 'object' && module.exports) {
        module.exports = factory(require('./pems-expr-values.js'), require('./pems-expr-functions.js'), require('./pems-expr-parse.js'));
    } else root.PemsExpr = factory(root.PemsExprParts, root.PemsExprParts.FUNCTIONS, root.PemsExprParts.parse);
})(typeof self !== 'undefined' ? self : this, function (V, FUNCTIONS, parse) {
    'use strict';

    var LIMITS = V.LIMITS, truth = V.truth;

    /** The names an expression reads from its context. */
    function collect(n, names) {
        if (n.t === 'id' && names.indexOf(n.name) < 0) names.push(n.name);
        [n.target, n.at, n.e, n.l, n.r, n.test, n.a, n.b].concat(n.args || [], n.items || []).forEach(function (part) { if (part) collect(part, names); });
        return names;
    }

    // ---- the operators, with the values of both sides

    var COMPARE = {
        '<': function (a, b) { return a < b; }, '<=': function (a, b) { return a <= b; },
        '>': function (a, b) { return a > b; }, '>=': function (a, b) { return a >= b; }
    };
    var CALCULATE = {
        '+': function (a, b) { return a + b; }, '-': function (a, b) { return a - b; }, '*': function (a, b) { return a * b; },
        '/': function (a, b) { return a / notZero(b); }, '%': function (a, b) { return a % notZero(b); }
    };

    function notZero(b) { if (b === 0) throw V.error('divide-by-zero', 'Division by zero.'); return b; }
    function both(type, a, b) { return typeof a === type && typeof b === type; }

    function isIn(a, b) { return both('string', a, b) ? b.indexOf(a) >= 0 : Array.isArray(b) && b.some(function (e) { return V.equal(a, e); }); }

    function binary(op, a, b) {
        if (op === '==') return V.equal(a, b);
        if (op === '!=') return !V.equal(a, b);
        if (op === 'in') return isIn(a, b);
        var nothing = a === null || b === null;
        if (COMPARE[op]) {
            if (nothing) return false;
            // texts compare by UTF-16 code units, as an ordinal compare on the server
            if (both('number', a, b) || both('string', a, b)) return COMPARE[op](a, b);
            throw V.error('type', 'Cannot compare ' + V.kind(a) + ' with ' + V.kind(b) + '.');
        }
        if (nothing) return null;
        if (both('number', a, b)) return CALCULATE[op](a, b);
        if (op !== '+' || !both('string', a, b)) {
            throw V.error('type', '"' + op + '" needs two numbers (or two texts for +), not ' + V.kind(a) + ' and ' + V.kind(b) + '.');
        }
        if (a.length + b.length > LIMITS.string) throw V.error('limit-size', 'A text in the expression became too long.');
        return a + b;
    }

    // ---- the parts

    function negate(v) {
        if (v === null || typeof v === 'number') return v === null ? null : -v;
        throw V.error('type', 'A minus needs a number, not ' + V.kind(v) + '.');
    }

    var EVALUATE = {
        lit: function (n) { return n.v; },
        id: function (n, ev, env) { return V.hasOwn(env.ctx, n.name) ? V.norm(env.ctx[n.name]) : null; },
        member: function (n, ev) { return V.get(ev(n.target), n.name); },
        index: function (n, ev) { return V.getAt(ev(n.target), ev(n.at)); },
        array: function (n, ev) {
            if (n.items.length > LIMITS.array) throw V.error('limit-size', 'A list in the expression is too long.');
            return n.items.map(ev);
        },
        un: function (n, ev) { return n.op === 'not' ? !truth(ev(n.e)) : negate(ev(n.e)); },
        ternary: function (n, ev) { return ev(truth(ev(n.test)) ? n.a : n.b); },
        bin: function (n, ev) {
            if (n.op === 'and') return truth(ev(n.l)) && truth(ev(n.r));
            if (n.op === 'or') return truth(ev(n.l)) || truth(ev(n.r));
            return binary(n.op, ev(n.l), ev(n.r));
        },
        call: function (n, ev, env) { var fn = FUNCTIONS[n.name]; return fn.lazy ? fn.run(n.args, ev) : fn.run(n.args.map(ev), env); }
    };

    function evaluate(root, env) {
        var steps = 0;
        function ev(n) {
            if (++steps > LIMITS.steps) throw V.error('limit-steps', 'The expression needed more than ' + LIMITS.steps + ' steps.');
            return EVALUATE[n.t](n, ev, env);
        }
        return ev(root);
    }

    function compile(source, allowedRoots) {
        if (typeof source !== 'string') throw V.error('syntax', 'An expression is a text.');
        if (source.length > LIMITS.length) throw V.error('limit-length', 'The expression is longer than ' + LIMITS.length + ' characters.');
        var root = parse(source), roots = collect(root, []).sort();
        if (allowedRoots) roots.forEach(function (r) {
            if (allowedRoots.indexOf(r) >= 0) return;
            throw V.error('unknown-variable', '"' + r + '" is not a variable here (available: ' + allowedRoots.slice().sort().join(', ') + ').');
        });
        return {
            source: source,
            roots: roots,
            // without a given day now() is the time of the call (local, as the server's), else the start of that day
            evaluate: function (ctx, today) {
                var now = Date.now();
                return evaluate(root, { ctx: ctx || {}, today: today || V.dayText(now), now: today ? null : V.localText(now) });
            },
            condition: function (ctx, today) {
                var v = this.evaluate(ctx, today);
                if (v === null || typeof v === 'boolean') return v === true;
                throw V.error('type', 'A condition must give true or false.');
            }
        };
    }

    return { compile: compile, limits: LIMITS };
});
