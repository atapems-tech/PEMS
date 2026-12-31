// What the script tests share: runs page scripts in a fake page, in the order the layout loads them. Node 18+, no packages.
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');

const folder = path.join(__dirname, '..', '..', 'PEMS.UI', 'wwwroot');
const read = (name) => fs.readFileSync(path.join(folder, name), 'utf8');

/** Runs pems-dom.js, pems-errors.js (the requests) and then the named scripts with this context as their global object. */
function run(context, ...names) {
    if (!vm.isContext(context)) vm.createContext(context);
    if (!context.window.addEventListener) context.window.addEventListener = () => {};
    ['pems-dom.js', 'pems-errors.js', ...names].forEach((name) => vm.runInContext(read(name), context, { filename: name }));
    return context;
}

module.exports = { read, run };
