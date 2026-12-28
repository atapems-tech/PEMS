// The grammar of the expression language (pems-expr.js): a text becomes a tree of parts { t: 'lit' | 'id' | 'member' | 'index' | 'array' | 'un' | 'bin' |
// 'ternary' | 'call', ... }. Runs in the browser and in Node.
(function (root, factory) {
    if (typeof module === 'object' && module.exports) module.exports = factory(require('./pems-expr-values.js'), require('./pems-expr-functions.js'));
    else root.PemsExprParts.parse = factory(root.PemsExprParts, root.PemsExprParts.FUNCTIONS);
})(typeof self !== 'undefined' ? self : this, function (V, FUNCTIONS) {
    'use strict';

    var LIMITS = V.LIMITS;
    var PUNCT = ['==', '!=', '<=', '>=', '&&', '||', '(', ')', '[', ']', ',', '.', '?', ':', '+', '-', '*', '/', '%', '!', '<', '>'];
    // a name is made of letters of one UTF-16 unit, as on the server
    var NAME = /^(?:(?![\u{10000}-\u{10ffff}\p{Nd}])[\p{L}\p{Nd}_])(?:(?![\u{10000}-\u{10ffff}])[\p{L}\p{Nd}_])*/u;
    var WORDS = { 'true': true, 'false': false, 'null': null };
    var OPERATORS = ['and', 'or', 'not', 'in'];

    // the operators with a left and a right side, the loosest first; null is the place of "not"
    var LEVELS = [{ '||': 'or', or: 'or' }, { '&&': 'and', and: 'and' }, null,
        { '==': '==', '!=': '!=', '<': '<', '<=': '<=', '>': '>', '>=': '>=', 'in': 'in' }, { '+': '+', '-': '-' }, { '*': '*', '/': '/', '%': '%' }];

    // ---- a text into tokens: { kind: number | string | ident | punct | end, text, pos }

    function readString(s, from) {
        var out = '', i = from + 1;
        while (s[i] !== s[from]) {
            if (i >= s.length) throw V.error('syntax', 'A text is not closed.', from);
            if (s[i] === '\\' && i + 1 < s.length) { i++; out += s[i] === 'n' ? '\n' : s[i] === 't' ? '\t' : s[i]; } else out += s[i];
            i++;
            if (out.length > LIMITS.string) throw V.error('limit-size', 'A text in the expression is too long.', from);
        }
        return { kind: 'string', text: out, pos: from, end: i + 1 };
    }

    function readToken(s, i) {
        if (s[i] === '\'' || s[i] === '"') return readString(s, i);
        var rest = s.slice(i), word = /^[0-9]+(?:\.[0-9]+)?/.exec(rest), kind = 'number';
        if (!word) { word = NAME.exec(rest); kind = 'ident'; }
        var text = word ? word[0] : PUNCT.filter(function (p) { return rest.startsWith(p); })[0];
        if (!text) throw V.error('syntax', 'Unexpected character "' + s[i] + '".', i);
        return { kind: word ? kind : 'punct', text: text, pos: i, end: i + text.length };
    }

    function tokenize(s) {
        var tokens = [], i = 0;
        while (i < s.length) {
            if (/\s/.test(s[i])) { i++; continue; }
            var token = readToken(s, i);
            tokens.push(token);
            i = token.end;
        }
        tokens.push({ kind: 'end', text: '', pos: s.length });
        return tokens;
    }

    // ---- tokens into parts: every method reads its part and moves on

    function Parser(source) { this.tokens = tokenize(source); this.p = 0; this.nodes = 0; this.depth = 0; }

    Parser.prototype = {
        peek: function () { return this.tokens[this.p]; },
        isPunct: function (text) { return this.peek().kind === 'punct' && this.peek().text === text; },
        accept: function (text) { if (!this.isPunct(text)) return false; this.p++; return true; },
        expect: function (text) { if (!this.accept(text)) this.fail('Expected "' + text + '".'); },
        fail: function (message, code, at) { throw V.error(code || 'syntax', message, (at || this.peek()).pos); },

        part: function (n) {
            if (++this.nodes > LIMITS.nodes) throw V.error('limit-nodes', 'The expression has more than ' + LIMITS.nodes + ' parts.');
            return n;
        },
        nested: function (method) {
            if (++this.depth > LIMITS.depth) throw V.error('limit-depth', 'The expression is nested deeper than ' + LIMITS.depth + ' levels.');
            var n = this[method]();
            this.depth--;
            return n;
        },

        whole: function () {
            var n = this.ternary();
            if (this.peek().kind !== 'end') this.fail('Unexpected "' + this.peek().text + '".');
            return n;
        },
        ternary: function () {
            var test = this.binary(0);
            if (!this.accept('?')) return test;
            var a = this.nested('ternary');
            if (!this.accept(':')) this.fail('Expected ":" in the condition.');
            return this.part({ t: 'ternary', test: test, a: a, b: this.nested('ternary') });
        },
        /** The operator of a level at this place, if there is one. */
        operator: function (level) {
            var t = this.peek();
            return (t.kind === 'punct' || t.kind === 'ident') && V.hasOwn(LEVELS[level], t.text) ? LEVELS[level][t.text] : null;
        },
        binary: function (level) {
            if (level === LEVELS.length) return this.unary();
            if (!LEVELS[level]) return this.not();
            var left = this.binary(level + 1), op;
            while ((op = this.operator(level))) { this.p++; left = this.part({ t: 'bin', op: op, l: left, r: this.binary(level + 1) }); }
            return left;
        },
        /** "not" and "!" before a comparison negate all of it. */
        not: function () {
            var t = this.peek();
            if (!this.isPunct('!') && !(t.kind === 'ident' && t.text === 'not')) return this.binary(LEVELS.indexOf(null) + 1);
            this.p++;
            return this.part({ t: 'un', op: 'not', e: this.nested('not') });
        },
        unary: function () {
            var op = this.accept('-') ? 'neg' : this.accept('!') ? 'not' : null;
            return op ? this.part({ t: 'un', op: op, e: this.nested('unary') }) : this.postfix();
        },
        postfix: function () {
            var n = this.primary();
            for (;;) {
                if (this.accept('.')) {
                    if (this.peek().kind !== 'ident') this.fail('Expected a name after ".".');
                    n = this.part({ t: 'member', target: n, name: this.peek().text });
                    this.p++;
                } else if (this.accept('[')) {
                    var at = this.nested('ternary');
                    this.expect(']');
                    n = this.part({ t: 'index', target: n, at: at });
                } else return n;
            }
        },
        list: function (close) {
            var items = [];
            if (this.accept(close)) return items;
            do items.push(this.nested('ternary')); while (this.accept(','));
            this.expect(close);
            return items;
        },
        primary: function () {
            var t = this.peek();
            if (t.kind === 'end') this.fail('The expression ends too early.');
            this.p++;
            if (t.kind === 'number') return this.part({ t: 'lit', v: parseFloat(t.text) });
            if (t.kind === 'string') return this.part({ t: 'lit', v: t.text });
            if (t.kind === 'ident') return this.word(t);
            if (t.text === '[') return this.part({ t: 'array', items: this.list(']') });
            if (t.text !== '(') this.fail('Unexpected "' + t.text + '".', null, t);
            var inner = this.nested('ternary');
            this.expect(')');
            return inner;
        },
        word: function (t) {
            if (V.hasOwn(WORDS, t.text)) return this.part({ t: 'lit', v: WORDS[t.text] });
            if (OPERATORS.indexOf(t.text) >= 0) this.fail('Unexpected "' + t.text + '".', null, t);
            return this.accept('(') ? this.call(t, this.list(')')) : this.part({ t: 'id', name: t.text });
        },
        /** The call of a function: its name and its number of arguments are checked here, then the part is made. */
        call: function (t, args) {
            var fn = V.hasOwn(FUNCTIONS, t.text) ? FUNCTIONS[t.text] : null;
            if (!fn) this.fail('"' + t.text + '" is not a function.', 'unknown-function', t);
            if (args.length < fn.min || args.length > fn.max) this.fail(t.text + ' takes a different number of arguments.', 'arity', t);
            // a permission is written out, so that the names an expression uses can be checked before it runs
            if (t.text === 'hasPermission' && !(args[0].t === 'lit' && typeof args[0].v === 'string' && args[0].v)) {
                this.fail("hasPermission takes one permission name as a text ('Module.Permission').", null, t);
            }
            return this.part({ t: 'call', name: t.text, args: args });
        }
    };

    return function (source) { return new Parser(source).whole(); };
});
