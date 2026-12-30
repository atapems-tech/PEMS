// The organization chart component: a tree of rows drawn by the vendored d3-org-chart. The rows come from a data source (data-rows, data-rows-url) or are made
// from a nested tree whose levels the definition describes (data-tree). The rules without a page are in
// pems-org-chart-logic.js; texts and addresses are on the element.
(function () {
    'use strict';

    var Dom = window.PemsDom, Logic = window.PemsOrgChartLogic, tpl = Dom.tpl, slot = Dom.slot;
    var ROOT = '__pems_org_root__';

    function chartPart(c, name) { return c.root.querySelector('[data-org="' + name + '"]'); }
    function chartText(c, name) { return c.root.getAttribute('data-' + name + '-text') || ''; }
    function jsonAttribute(el, name) { try { return JSON.parse(el.getAttribute(name) || ''); } catch (e) { return null; } }

    /** One of loading, error, empty and viewport is shown; error and empty with their text. */
    function showState(c, name, text) {
        ['loading', 'error', 'empty', 'viewport'].forEach(function (each) { chartPart(c, each).hidden = each !== name; });
        if (text) chartPart(c, name + 'Text').textContent = text;
    }

    // ---- the nodes

    // d3-org-chart takes the content of a node as a text of markup: the registered template is filled and written out
    function nodeHtml(c, d) {
        var n = d.data || d, empty = n.state === 'vacant', sign = { addClass: empty ? 'bi-person-dash' : 'bi-diagram-3' };
        // a node without a kind has the second colour, one of a kind the legend does not name has none, and a state has its own
        var tone = n.id === ROOT ? 1 : c.tones[n.kind] || (n.kind || n.state ? '' : 2);
        var el = tpl('org-node', { root: { attrs: { 'data-tone': tone, 'data-state': n.state || '' } }, icon: sign, kind: n.kind || '', name: n.title || '' });
        var meta = slot(el, 'meta');
        if (n.subtitle) meta.appendChild(tpl('org-occupant', { name: n.subtitle }));
        else if (empty) meta.appendChild(tpl('org-badge-vacant', { icon: sign, text: n.badge || chartText(c, 'vacant') }));
        else if (n.badge) meta.textContent = n.badge;
        return el.outerHTML;
    }

    function buttonHtml(o) {
        var el = tpl('org-toggle');
        el.querySelector('i').className = 'bi ' + (o.node && o.node.children ? 'bi-dash' : 'bi-plus');
        return el.outerHTML;
    }

    function drawChart(c, rows) {
        var canvas = chartPart(c, 'canvas');
        c.nodes = [{ id: ROOT, parentId: null, title: chartText(c, 'root') }].concat(Logic.nodes(rows, c.source, ROOT));
        showState(c, 'viewport');
        canvas.replaceChildren();
        c.chart = new d3.OrgChart()
            .container(canvas).data(c.nodes).nodeId(function (d) { return d.id; }).parentNodeId(function (d) { return d.parentId; })
            .svgHeight(canvas.clientHeight || 520)
            .nodeWidth(function () { return 230; }).nodeHeight(function () { return 118; })
            .duration(350).layout('top').compact(c.compact).pagingStep(function () { return 5; }).initialExpandLevel(2)
            .nodeContent(function (d) { return nodeHtml(c, d); }).buttonContent(buttonHtml)
            .onNodeClick(function (d) { selectNode(c, (d.data || d).id); }).render();
        c.chart.fit();
    }

    /** The chosen node is marked and stands in the panel beside the chart, with the link to its page. */
    function selectNode(c, id) {
        var n = c.nodes.filter(function (node) { return node.id === id; })[0];
        if (!n || n.id === ROOT) return;
        chartPart(c, 'noSelection').hidden = true;
        var sub = [n.subtitle || (n.state === 'vacant' ? chartText(c, 'vacant') : ''), n.badge].filter(Boolean).join(' · ');
        var link = c.source.linkOf(n), detail = chartPart(c, 'detail');
        var content = window.PemsTemplate.fill(window.PemsTemplate.fragment('org-detail'), { title: n.title, sub: sub });
        if (link) content.appendChild(tpl('org-detail-link', { link: { attrs: { href: link } }, label: chartText(c, 'view-details') }));
        detail.replaceChildren(content);
        detail.hidden = false;
        c.chart.clearHighlighting().setHighlighted(id).render().setCentered(id).render();
    }

    function search(c, value) {
        if (!c.chart) return;
        var asked = value.trim().toLowerCase();
        c.chart.clearHighlighting();
        var hit = asked && c.nodes.filter(function (n) {
            return n.id !== ROOT && [n.title, n.subtitle, n.badge, n.kind, n.state].join(' ').toLowerCase().indexOf(asked) >= 0;
        })[0];
        if (hit) selectNode(c, hit.id); else c.chart.render();
    }

    // ---- the summary and what narrows the chart

    function showSummary(c, totals) {
        ['total', 'filled', 'vacant'].forEach(function (name) { chartPart(c, name + 'Count').textContent = totals[name]; });
        chartPart(c, 'filledChoice').textContent = totals.filled;
        chartPart(c, 'vacantChoice').textContent = totals.vacant;
        chartPart(c, 'occupancy').textContent = totals.occupancyPercent + '%';
        chartPart(c, 'filledBar').style.width = totals.occupancyPercent + '%';
        chartPart(c, 'vacantBar').style.width = (100 - totals.occupancyPercent) + '%';
        chartPart(c, 'summary').hidden = false;
    }

    /** Draws the rows that the chosen value and the vacancy buttons leave; the summary counts the rows of the chosen value. */
    function redrawChart(c) {
        var s = c.source, rows = Logic.filterRowsByField(c.rows, s, s.filter, chartPart(c, 'filter').value);
        if (s.summary) {
            showSummary(c, Logic.summarizeRows(rows, { id: s.countId || s.id }, s.summary));
            rows = Logic.filterRowsByVacancy(rows, s, s.summary, c.mode);
        }
        if (!s.tree && c.rows.length && !rows.length) showState(c, 'empty', chartText(c, 'filter-empty'));
        else drawChart(c, rows);
    }

    /** The choices of the filter that contain the typed words; the first one, "all", always stays. */
    function writeChoices(c, typed) {
        var select = chartPart(c, 'filter'), chosen = select.value;
        Array.from(select.options).slice(1).forEach(function (option) { option.remove(); });
        Logic.filterOptions(c.choices, typed, chosen).forEach(function (choice) { select.appendChild(new Option(choice.text, choice.value)); });
        select.value = c.choices.some(function (choice) { return String(choice.value) === chosen; }) ? chosen : '';
    }

    // ---- reading

    function loadChart(c) {
        var s = c.source;
        showState(c, 'loading');
        c.nodes = [];
        if (!s.url) { showState(c, 'empty', chartText(c, 'empty')); return; }
        // the tree is narrowed by its source, rows are narrowed here
        var chosen = chartPart(c, 'filter').value, url = s.url;
        if (s.tree && chosen) url = Dom.withQuery(url, encodeURIComponent(s.tree.filter.parameter) + '=' + encodeURIComponent(chosen));
        (s.tree ? Dom.getJson(url) : Dom.getAll(url)).then(function (data) {
            var items = Array.isArray(data) ? data : data.items || [];
            c.rows = s.tree ? Logic.rowsOfTree(items, s.tree, chartText(c, 'vacant')) : items;
            chartPart(c, 'missing').textContent = data.total > items.length ? Dom.fmt(chartText(c, 'limited'), items.length, data.total) : '';
            if (s.filter) { c.choices = Logic.rowOptions(c.rows, s.filter); writeChoices(c, ''); }
            redrawChart(c);
        }).catch(function () { showState(c, 'error', chartText(c, 'error')); });
    }

    /** The choices of a tree come from their own source; without them the chart is still drawn. */
    function loadChoices(c) {
        var filter = c.source.tree && c.source.tree.filter;
        if (!filter) return Promise.resolve();
        return Dom.getJson(filter.url).catch(function () { return []; }).then(function (items) {
            c.choices = (items || []).map(function (item) { return { value: item.value, text: item.label }; });
            writeChoices(c, '');
        });
    }

    // ---- the tools

    function image(c) { return c.chart.imageName('organization-chart'); }

    var TOOLS = {
        fit: function (c) { c.chart.fit(); },
        zoomIn: function (c) { c.chart.zoomIn(); },
        zoomOut: function (c) { c.chart.zoomOut(); },
        expandAll: function (c) { c.chart.expandAll().render(); c.chart.fit(); },
        collapseAll: function (c) { c.chart.collapseAll().setExpanded(ROOT, true).render(); c.chart.fit(); },
        fullscreen: function (c) { c.chart.fullscreen(chartPart(c, 'viewport')); },
        exportImage: function (c) { image(c).exportImg({ full: true }); },
        exportSvg: function (c) { image(c).exportSvg(); }
    };

    function wireTools(c) {
        Object.keys(TOOLS).forEach(function (name) { chartPart(c, name).addEventListener('click', function () { if (c.chart) TOOLS[name](c); }); });
        chartPart(c, 'compact').addEventListener('click', function (e) {
            c.compact = !c.compact;
            e.currentTarget.setAttribute('aria-pressed', String(c.compact));
            if (c.chart) c.chart.compact(c.compact).render().fit();
        });
        chartPart(c, 'layout').addEventListener('change', function (e) { if (c.chart) c.chart.layout(e.target.value).render().fit(); });
        chartPart(c, 'search').addEventListener('input', function (e) { search(c, e.target.value); });
        chartPart(c, 'filter').addEventListener('change', function () { if (c.source.tree) loadChart(c); else redrawChart(c); });
        chartPart(c, 'filterSearch').addEventListener('input', function (e) { writeChoices(c, e.target.value); });
        chartPart(c, 'retry').addEventListener('click', function () { loadChart(c); });
        var buttons = Array.from(chartPart(c, 'vacancy').querySelectorAll('[data-filter]'));
        buttons.forEach(function (button) {
            button.addEventListener('click', function () {
                c.mode = button.getAttribute('data-filter');
                buttons.forEach(function (each) {
                    each.classList.toggle('active', each === button);
                    each.setAttribute('aria-pressed', String(each === button));
                });
                redrawChart(c);
            });
        });
    }

    function startChart(root) {
        if (root.dataset.pemsReady) return;
        root.dataset.pemsReady = '1';
        var rows = jsonAttribute(root, 'data-rows'), tree = jsonAttribute(root, 'data-tree');
        var c = { root: root, compact: true, mode: 'all', rows: [], nodes: [], choices: [], chart: null,
            tones: Logic.tonesOf(jsonAttribute(root, 'data-legend')) };
        c.source = rows ? Logic.rowsSource(rows, root.getAttribute('data-rows-url'))
            : tree ? Logic.treeSource(tree) : {};
        if (!window.d3 || !d3.OrgChart) { showState(c, 'error', chartText(c, 'error')); return; }
        wireTools(c);
        loadChoices(c).then(function () { loadChart(c); });
    }

    Dom.mount('[data-pems-org-chart]', startChart);
})();
