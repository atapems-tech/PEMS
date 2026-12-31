// A small page for the script tests that need elements: the markup of the real script templates, selectors of the kinds the scripts use, events and the focus.
'use strict';
const fs = require('fs');
const path = require('path');
const root = path.join(__dirname, '..', '..');
const read = (...parts) => fs.readFileSync(path.join(root, ...parts), 'utf8');
const ALONE = /^(input|br|img|hr|link|meta)$/;

/** Selectors: lists, descendants, ":scope >" and ">", tag, #id, .class, [name], [name="value"], :not(...). */
const parts = (one) => one.trim().match(/>|(?:\[[^\]]*\]|:not\([^)]*\)|[^\s>[])+/g);
function fits(el, simple, scope) {
    if (simple === ':scope') return el === scope;
    return simple.match(/:not\([^)]*\)|\[[^\]]*\]|[.#]?[\w-]+|\*/g).every((bit) => {
        if (bit.startsWith(':not(')) return !fits(el, bit.slice(5, -1), scope);
        const named = /^\[([\w-]+)(?:="([^"]*)")?\]$/.exec(bit);
        if (named) return el.hasAttribute(named[1]) && (named[2] === undefined || el.getAttribute(named[1]) === named[2]);
        return bit[0] === '.' ? el.classList.contains(bit.slice(1)) : bit[0] === '#' ? el.id === bit.slice(1) : bit === '*' || el.tagName === bit.toUpperCase();
    });
}
function matches(el, selector, scope) {
    return selector.split(',').some((one) => {
        const steps = parts(one);
        return (function up(node, at) {
            if (!node || !fits(node, steps[at], scope)) return false;
            if (at === 0) return true;
            if (steps[at - 1] === '>') return up(node.parentElement, at - 2);
            for (let p = node.parentElement; p; p = p.parentElement) if (up(p, at - 1)) return true;
            return false;
        })(el, steps.length - 1);
    });
}

class Element {
    constructor(doc, tag) {
        Object.assign(this, { ownerDocument: doc, tagName: tag.toUpperCase(), nodeType: 1, parentElement: null, nodes: [], attributes: {}, runs: {}, dataset: {}, value: '' });
        this.style = { setProperty() {} };
        const el = this, list = () => (el.className || '').split(/\s+/).filter(Boolean);
        this.classList = {
            contains: (c) => list().includes(c), add: (c) => el.classList.toggle(c, true), remove: (c) => el.classList.toggle(c, false),
            toggle: (c, on = !list().includes(c)) => { el.className = list().filter((x) => x !== c).concat(on ? c : []).join(' '); }
        };
    }
    get children() { return this.nodes.filter((n) => n.nodeType === 1); }
    get parentNode() { return this.parentElement; }
    get firstChild() { return this.nodes[0] || null; }
    get textContent() { return this.nodes.map((n) => (n.nodeType === 1 ? n.textContent : n)).join(''); }
    set textContent(t) { this.children.forEach((c) => c.remove()); this.nodes = t === '' ? [] : [String(t)]; }
    getAttribute(k) { return k in this.attributes ? this.attributes[k] : null; }
    setAttribute(k, v) { this.attributes[k] = String(v); }
    removeAttribute(k) { delete this.attributes[k]; }
    hasAttribute(k) { return k in this.attributes; }
    all() { return this.children.flatMap((c) => [c, ...c.all()]); }
    contains(x) { return x === this || this.all().includes(x); }
    matches(s) { return matches(this, s, this); }
    closest(s) { for (let e = this; e; e = e.parentElement) if (e.matches(s)) return e; return null; }
    querySelectorAll(s) { return this.all().filter((e) => matches(e, s, this)); }
    querySelector(s) { return this.querySelectorAll(s)[0] || null; }
    insertBefore(node, next) {
        if (node.parentElement) node.parentElement.nodes.splice(node.parentElement.nodes.indexOf(node), 1);
        this.nodes.splice(next ? this.nodes.indexOf(next) : this.nodes.length, 0, node);
        node.parentElement = this;
        return node;
    }
    appendChild(node) { return this.insertBefore(node, null); }
    remove() {
        const doc = this.ownerDocument;
        if (this.contains(doc.activeElement)) doc.activeElement = doc.body;   // as a browser does it
        if (this.parentElement) this.parentElement.nodes.splice(this.parentElement.nodes.indexOf(this), 1);
        this.parentElement = null;
    }
    focus() { this.ownerDocument.activeElement = this; }
    select() { this.selected = [0, this.value.length]; }
    setSelectionRange(from, to) { this.selected = [from, to]; }
    addEventListener(type, run) { (this.runs[type] = this.runs[type] || []).push(run); }
    /** Sends an event up the page; gives it back. */
    send(type, more) {
        const e = Object.assign({ type, target: this, prevented: false, stopped: false, preventDefault() { e.prevented = true; }, stopPropagation() { e.stopped = true; } }, more);
        for (let el = this; el && !e.stopped; el = el.parentElement) (el.runs[type] || []).forEach((run) => run(e));
        return e;
    }
    click() { return this.send('click', { button: 0 }); }
    getBoundingClientRect() { return { left: 0, top: 0, width: 100, height: 100 }; }
    showModal() { this.open = true; this.opener = this.ownerDocument.activeElement; }
    close() { this.open = false; this.opener.focus(); }
}
['id', 'title', 'hidden', 'type'].forEach((name) => Object.defineProperty(Element.prototype, name, {
    get() { return name === 'hidden' ? this.hasAttribute('hidden') : this.getAttribute(name) || ''; },
    set(v) { if (name !== 'hidden' || v) this.setAttribute(name, name === 'hidden' ? '' : v); else this.removeAttribute('hidden'); }
}));
Object.defineProperty(Element.prototype, 'className', { get() { return this.getAttribute('class') || ''; }, set(v) { this.setAttribute('class', v); } });

/** Puts the elements of a markup text into an element. */
function write(into, html) {
    let at = into;
    for (const [, close, tag, attrs, text] of html.matchAll(/<(\/?)([a-zA-Z][\w-]*)((?:\s+[\w-]+(?:="[^"]*")?|\s)*)\/?>|([^<]+)/g)) {
        if (text !== undefined) { if (text.trim()) at.nodes.push(text); continue; }
        if (close) { at = at.parentElement; continue; }
        const el = at.appendChild(new Element(into.ownerDocument, tag));
        for (const [, name, value] of attrs.matchAll(/([\w-]+)(?:="([^"]*)")?/g)) el.setAttribute(name, value || '');
        if (!ALONE.test(tag)) at = el;
    }
    return into;
}

/** A document with this body, and window.PemsTemplate over the templates of PemsScriptTemplates.razor. */
function create(html, lang) {
    const doc = { readyState: 'complete', documentElement: null, activeElement: null, runs: {} };
    doc.documentElement = Object.assign(new Element(doc, 'html'), { lang: lang || 'en', dir: '' });
    doc.body = doc.activeElement = doc.documentElement.appendChild(new Element(doc, 'body'));
    Object.assign(doc, {
        querySelector: (s) => doc.documentElement.querySelector(s), querySelectorAll: (s) => doc.documentElement.querySelectorAll(s),
        getElementById: (id) => doc.querySelector('#' + id), addEventListener: (type, run) => doc.documentElement.addEventListener(type, run)
    });
    write(doc.body, html);
    const markup = read('PEMS.UI', 'Components', 'PemsScriptTemplates.razor'), filler = require('../../PEMS.Web/wwwroot/js/pems-template.js');
    const clone = (name) => write(new Element(doc, 'div'), new RegExp('data-pems-template="' + name + '">([^]*?)</template>').exec(markup)[1]).children[0];
    return { document: doc, PemsTemplate: { clone: (name) => { const el = clone(name); el.remove(); return el; }, fill: filler.fill }, MutationObserver: function () { this.observe = () => {}; } };
}

module.exports = { create };
