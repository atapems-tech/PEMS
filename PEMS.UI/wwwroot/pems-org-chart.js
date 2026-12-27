// The organization chart component: a tree of rows drawn by the vendored d3-org-chart. The rows come from a data source (data-rows, data-rows-url) or are made
// from the nested tree of teams and positions (data-tree-url). The rules without a page are in pems-org-chart-logic.js; texts and addresses are on the element.
(function () {
    'use strict';

    var Dom = window.PemsDom, Logic = window.PemsOrgChartLogic, tpl = Dom.tpl, slot = Dom.slot;
    var ROOT = '__pems_org_root__', VACANT = 'Position-Vacant';

    function part(c, name) { return c.root.querySelector('[data-org="' + name + '"]'); }
    function say(c, name) { return c.root.getAttribute('data-' + name + '-text') || ''; }
    function json(el, name) { try { return JSON.parse(el.getAttribute(name) || ''); } catch (e) { return null; } }

    /** One of loading, error, empty and viewport is shown; error and empty with their text. */
    function show(c, name, text) {
        ['loading', 'error', 'empty', 'viewport'].forEach(function (each) { part(c, each).hidden = each !== name; });
        if (text) part(c, name + 'Text').textContent = text;
    }

    // ---- the nodes

    // d3-org-chart takes the content of a node as a text of markup: the registered template is filled and written out
    function nodeHtml(c, d) {
        var n = d.data || d, empty = n.kind === VACANT, sign = { addClass: empty ? 'bi-person-dash' : 'bi-diagram-3' };
        var el = tpl('org-node', { root: { attrs: { 'data-kind': n.kind || 'Team' } }, icon: sign, kind: n.kind || '', name: n.title || '' });
        var meta = slot(el, 'meta');
        if (n.subtitle) meta.appendChild(tpl('org-occupant', { name: n.subtitle }));
        else if (empty) meta.appendChild(tpl('org-badge-vacant', { icon: sign, text: n.badge || say(c, 'vacant') }));
        else if (n.badge) meta.textContent = n.badge;
        return el.outerHTML;
    }

    function buttonHtml(o) {
        var el = tpl('org-toggle');
        el.querySelector('i').className = 'bi ' + (o.node && o.node.children ? 'bi-dash' : 'bi-plus');
        return el.outerHTML;
    }

    function draw(c, rows) {
        var look = c.look, canvas = part(c, 'canvas');
        c.nodes = [{ id: ROOT, parentId: null, title: say(c, 'root'), kind: 'Group' }].concat(Logic.nodes(rows, c.source, ROOT));
        show(c, 'viewport');
        canvas.replaceChildren();
        c.chart = new d3.OrgChart()
            .container(canvas).data(c.nodes).nodeId(function (d) { return d.id; }).parentNodeId(function (d) { return d.parentId; })
            .svgHeight(canvas.clientHeight || 520)
            .nodeWidth(function () { return look.nodeWidth || 230; }).nodeHeight(function () { return look.nodeHeight || 118; })
            .duration(look.duration || 350).layout(look.layout || 'top').compact(c.compact).pagingStep(function () { return look.pagingStep || 5; })
            .initialExpandLevel(look.initialExpandLevel || 2)
            .connections((look.connections || []).map(function (line) { return { from: line.from, to: line.to, label: line.label || '' }; }))
            .nodeContent(function (d) { return nodeHtml(c, d); }).buttonContent(buttonHtml).onNodeClick(function (d) { select(c, (d.data || d).id); }).render();
        c.chart.fit();
    }

    /** The chosen node is marked and stands in the panel beside the chart, with the link to its page. */
    function select(c, id) {
        var n = c.nodes.filter(function (node) { return node.id === id; })[0];
        if (!n || n.id === ROOT) return;
        part(c, 'noSelection').hidden = true;
        var sub = [n.subtitle || (n.kind === VACANT ? say(c, 'vacant') : ''), n.badge].filter(Boolean).join(' · ');
        var link = c.source.linkOf(n), detail = part(c, 'detail');
        var content = window.PemsTemplate.fill(window.PemsTemplate.fragment('org-detail'), { title: n.title, sub: sub });
        if (link) content.appendChild(tpl('org-detail-link', { link: { attrs: { href: link } }, label: say(c, 'view-details') }));
        detail.replaceChildren(content);
        detail.hidden = false;
        c.chart.clearHighlighting().setHighlighted(id).render().setCentered(id).render();
    }

    function search(c, value) {
        if (!c.chart) return;
        var asked = value.trim().toLowerCase();
        c.chart.clearHighlighting();
        var hit = asked && c.nodes.filter(function (n) {
            return n.id !== ROOT && [n.title, n.subtitle, n.badge, n.kind].join(' ').toLowerCase().indexOf(asked) >= 0;
        })[0];
        if (hit) select(c, hit.id); else c.chart.render();
    }

    // ---- the summary and what narrows the chart

    function showSummary(c, totals) {
        ['total', 'filled', 'vacant'].forEach(function (name) { part(c, name + 'Count').textContent = totals[name]; });
        part(c, 'filledChoice').textContent = totals.filled;
        part(c, 'vacantChoice').textContent = totals.vacant;
        part(c, 'occupancy').textContent = totals.occupancyPercent + '%';
        part(c, 'filledBar').style.width = totals.occupancyPercent + '%';
        part(c, 'vacantBar').style.width = (100 - totals.occupancyPercent) + '%';
        part(c, 'summary').hidden = false;
    }

    /** Draws the rows that the chosen value and the vacancy buttons leave; the summary counts the rows of the chosen value. */
    function redraw(c) {
        var s = c.source, rows = Logic.filterRowsByField(c.rows, s, s.filter, part(c, 'filter').value);
        if (s.summary) {
            showSummary(c, Logic.summarizeRows(rows, { id: s.countId || s.id }, s.summary));
            rows = Logic.filterRowsByVacancy(rows, s, s.summary, c.mode);
        }
        if (!s.tree && c.rows.length && !rows.length) show(c, 'empty', say(c, 'filter-empty'));
        else draw(c, rows);
    }

    /** The choices of the filter that contain the typed words; the first one, "all", always stays. */
    function writeChoices(c, typed) {
        var select = part(c, 'filter'), chosen = select.value;
        Array.from(select.options).slice(1).forEach(function (option) { option.remove(); });
        Logic.filterOptions(c.choices, typed, chosen).forEach(function (choice) { select.appendChild(new Option(choice.text, choice.value)); });
        select.value = c.choices.some(function (choice) { return String(choice.value) === chosen; }) ? chosen : '';
    }

    // ---- reading

    function load(c) {
        var s = c.source;
        show(c, 'loading');
        c.nodes = [];
        if (!s.url) { show(c, 'empty', say(c, 'empty')); return; }
        // the tree is narrowed by its source, rows are narrowed here
        var chosen = part(c, 'filter').value, asks = s.tree ? (chosen ? 'disciplineId=' + encodeURIComponent(chosen) : '') : 'page=1&pageSize=500';
        Dom.getJson(asks ? Dom.withQuery(s.url, asks) : s.url).then(function (data) {
            var items = Array.isArray(data) ? data : data.items || [];
            c.rows = s.tree ? Logic.rowsOfTree(items, { positions: say(c, 'positions'), vacant: say(c, 'vacant') }) : items;
            if (s.filter) { c.choices = Logic.rowOptions(c.rows, s.filter); writeChoices(c, ''); }
            redraw(c);
        }).catch(function () { show(c, 'error', say(c, 'error')); });
    }

    /** The choices of a tree come from their own source; without them the chart is still drawn. */
    function loadChoices(c) {
        var url = c.root.getAttribute('data-disciplines-url');
        if (!url) return Promise.resolve();
        return Dom.getJson(url).catch(function () { return []; }).then(function (items) {
            c.choices = (items || []).map(function (item) { return { value: item.value, text: item.label }; });
            writeChoices(c, '');
        });
    }

    // ---- the tools

    function image(c) { return c.chart.imageName(c.look.imageName || 'organization-chart'); }

    var TOOLS = {
        fit: function (c) { c.chart.fit(); },
        zoomIn: function (c) { c.chart.zoomIn(); },
        zoomOut: function (c) { c.chart.zoomOut(); },
        expandAll: function (c) { c.chart.expandAll().render(); c.chart.fit(); },
        collapseAll: function (c) { c.chart.collapseAll().setExpanded(ROOT, true).render(); c.chart.fit(); },
        fullscreen: function (c) { c.chart.fullscreen(part(c, 'viewport')); },
        exportImage: function (c) { image(c).exportImg({ full: true }); },
        exportSvg: function (c) { image(c).exportSvg(); }
    };

    function wire(c) {
        Object.keys(TOOLS).forEach(function (name) { part(c, name).addEventListener('click', function () { if (c.chart) TOOLS[name](c); }); });
        part(c, 'compact').addEventListener('click', function (e) {
            c.compact = !c.compact;
            e.currentTarget.setAttribute('aria-pressed', String(c.compact));
            if (c.chart) c.chart.compact(c.compact).render().fit();
        });
        part(c, 'layout').addEventListener('change', function (e) { if (c.chart) c.chart.layout(e.target.value).render().fit(); });
        part(c, 'search').addEventListener('input', function (e) { search(c, e.target.value); });
        part(c, 'filter').addEventListener('change', function () { if (c.source.tree) load(c); else redraw(c); });
        part(c, 'filterSearch').addEventListener('input', function (e) { writeChoices(c, e.target.value); });
        part(c, 'retry').addEventListener('click', function () { load(c); });
        var buttons = Array.from(part(c, 'vacancy').querySelectorAll('[data-filter]'));
        buttons.forEach(function (button) {
            button.addEventListener('click', function () {
                c.mode = button.getAttribute('data-filter');
                buttons.forEach(function (each) {
                    each.classList.toggle('active', each === button);
                    each.setAttribute('aria-pressed', String(each === button));
                });
                redraw(c);
            });
        });
    }

    function start(root) {
        if (root.dataset.pemsReady) return;
        root.dataset.pemsReady = '1';
        var rows = json(root, 'data-rows'), look = json(root, 'data-presentation') || {};
        var c = { root: root, look: look, compact: look.compact !== false, mode: 'all', rows: [], nodes: [], choices: [], chart: null };
        c.source = rows ? Logic.rowsSource(rows, root.getAttribute('data-rows-url'))
            : Logic.treeSource(root.getAttribute('data-tree-url'), root.getAttribute('data-details-url-template'));
        if (!window.d3 || !d3.OrgChart) { show(c, 'error', say(c, 'error')); return; }
        wire(c);
        loadChoices(c).then(function () { load(c); });
    }

    Dom.mount('[data-pems-org-chart]', start);
})();
