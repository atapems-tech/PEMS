// The rules of the organization chart (pems-org-chart-logic.js): rows of a nested tree, nodes, staffing summary, filters that keep ancestors, filter choices.
// Node 18+, no packages; synthetic rows only.
'use strict';
const assert = require('assert');
global.window = global;
['pems-dom.js', 'pems-org-chart-logic.js'].forEach((name) => require('../../PEMS.UI/wwwroot/' + name));
const Logic = window.PemsOrgChartLogic;

let failed = 0, total = 0;
function test(name, run) {
    total++;
    try { run(); } catch (e) { failed++; console.error('FAIL ' + name + ' -> ' + e.message); }
}
const keys = { id: 'id', parent: 'parent' };
const ids = (rows) => rows.map((r) => r.id);

// a group, two teams and their positions; P2 is listed twice, P5 is inactive, the Lead row names its parent in another case
const rows = [
    { id: 'G', parent: '', name: 'Group', 'node-type': 'Group', discipline: '' },
    { id: 'T1', parent: 'G', name: 'Mechanical', 'node-type': 'Team', discipline: 'Mech', holder: 'Supervisor A' },
    { id: 'T2', parent: 'G', name: 'Electrical', 'node-type': 'Team', discipline: 'Elec', holder: '' },
    { id: 'P1', parent: 'T1', name: 'Fitter', 'node-type': 'Position', discipline: 'Mech', holder: 'Person A', 'is-active': true },
    { id: 'P2', parent: 'T1', name: 'Welder', 'node-type': 'Position', discipline: 'Mech', holder: '', 'is-active': true },
    { id: 'P2', parent: 'T1', name: 'Welder', 'node-type': 'Position', discipline: 'Mech', holder: '', 'is-active': true },
    { id: 'P3', parent: 'T2', name: 'Electrician', 'node-type': 'Position', discipline: 'Elec', holder: '  ', 'is-active': 'true' },
    { id: 'P4', parent: 'T2', name: 'Instrument tech', 'node-type': 'Position', discipline: 'Inst', holder: 'Person B' },
    { id: 'P5', parent: 'T2', name: 'Retired post', 'node-type': 'Position', discipline: 'Elec', holder: '', 'is-active': 'False' }
];
const summary = { vacant: 'holder', active: 'is-active', where: { 'node-type': 'Position' } };

test('summarize_rows_counts_active_vacant_and_filled_once', () => {
    // P1..P4 counted (P2 once, P5 inactive, group and teams not positions): filled P1, P4; vacant P2, P3 (blank holder)
    assert.deepStrictEqual(Logic.summarizeRows(rows, keys, summary), { total: 4, filled: 2, vacant: 2, occupancyPercent: 50 });
    // without where every row is counted; without active none is skipped as inactive
    assert.deepStrictEqual(Logic.summarizeRows(rows, keys, { vacant: 'holder' }), { total: 8, filled: 3, vacant: 5, occupancyPercent: 38 });
    assert.deepStrictEqual(Logic.summarizeRows(null, keys, summary), { total: 0, filled: 0, vacant: 0, occupancyPercent: 0 });
    // field names match whatever their case is, as the chart's own field reading does
    assert.deepStrictEqual(Logic.summarizeRows([{ ID: 'a', Holder: 'x' }, { ID: 'b', HOLDER: '' }], keys, { vacant: 'holder' }), { total: 2, filled: 1, vacant: 1, occupancyPercent: 50 });
    // rows without an id are each counted
    assert.strictEqual(Logic.summarizeRows([{ holder: '' }, { holder: '' }], keys, { vacant: 'holder' }).total, 2);
});

test('filter_rows_by_a_field_keeps_ancestors', () => {
    // Elec: T2 and P3, P5 match; their ancestor G is kept, the Mech team and positions go; order is kept
    assert.deepStrictEqual(ids(Logic.filterRowsByField(rows, keys, 'discipline', 'Elec')), ['G', 'T2', 'P3', 'P5']);
    // Inst: P4 matches; its team T2 (Elec) and the group are kept as ancestors
    assert.deepStrictEqual(ids(Logic.filterRowsByField(rows, keys, 'discipline', 'Inst')), ['G', 'T2', 'P4']);
    // an empty choice keeps every row; an unknown value keeps none
    assert.strictEqual(Logic.filterRowsByField(rows, keys, 'discipline', '').length, rows.length);
    assert.deepStrictEqual(Logic.filterRowsByField(rows, keys, 'discipline', 'None'), []);
    // a parent cycle does not loop
    const cycle = [{ id: 'a', parent: 'b', d: 'x' }, { id: 'b', parent: 'a', d: 'y' }, { id: 'c', parent: 'c', d: 'z' }];
    assert.deepStrictEqual(ids(Logic.filterRowsByField(cycle, keys, 'd', 'x')), ['a', 'b']);
    assert.deepStrictEqual(ids(Logic.filterRowsByField(cycle, keys, 'd', 'z')), ['c']);
    // the input is not changed
    assert.strictEqual(rows.length, 9);
});

test('filter_rows_by_vacancy_keeps_counted_matches_and_their_ancestors', () => {
    // matching active positions stay with their ancestors, the rest go
    assert.deepStrictEqual(ids(Logic.filterRowsByVacancy(rows, keys, summary, 'vacant')), ['G', 'T1', 'T2', 'P2', 'P2', 'P3']);
    assert.deepStrictEqual(ids(Logic.filterRowsByVacancy(rows, keys, summary, 'filled')), ['G', 'T1', 'T2', 'P1', 'P4']);
    assert.strictEqual(Logic.filterRowsByVacancy(rows, keys, summary, 'all'), rows);
    assert.strictEqual(Logic.filterRowsByVacancy(rows, keys, null, 'vacant'), rows);
});

test('row_options_are_the_distinct_values_of_the_field', () => {
    assert.deepStrictEqual(Logic.rowOptions(rows, 'discipline'), [
        { value: 'Elec', text: 'Elec' }, { value: 'Inst', text: 'Inst' }, { value: 'Mech', text: 'Mech' }
    ]);
    assert.deepStrictEqual(Logic.rowOptions(rows, ''), []);
    // the existing discipline search works on them
    assert.deepStrictEqual(Logic.filterOptions(Logic.rowOptions(rows, 'discipline'), 'me', ''), [{ value: 'Mech', text: 'Mech' }]);
});

// a nested tree becomes rows: position 1 stands in two places, position 3 is inactive
const tree = [{
    maintenanceGroupId: 7, name: 'Shop', code: 'S', disciplineName: 'Mech',
    teams: [{
        teamId: 4, name: 'Day', supervisorName: 'Lead', positionCount: 2, nodeKind: 'Shift',
        positions: [{ positionId: 1, title: 'Fitter', employeeName: 'Person A' }, { positionId: 2, title: 'Welder', isVacant: true }, { positionId: 3, title: 'Old', isActive: false }],
        children: [{ teamId: 5, name: 'Night', positionCount: 0, positions: [{ positionId: 1, title: 'Fitter', employeeName: 'Person A' }] }]
    }]
}];
const shape = {
    url: '/x/tree', first: 'group',
    levels: {
        group: { id: 'maintenanceGroupId', title: 'name', subtitle: 'code', badge: '{disciplineName}', kind: 'Group', lists: { teams: 'team' } },
        team: {
            id: 'teamId', title: 'name', subtitle: 'supervisorName', badge: '{positionCount} posts', kind: 'Team', kindField: 'nodeKind', itemUrl: '/p/team?teamId={teamId}',
            lists: { children: 'team', positions: 'position' }
        },
        position: { id: 'positionId', title: 'title', subtitle: 'employeeName', kind: 'Position', vacant: 'isVacant', active: 'isActive', itemUrl: '/p/team?teamId={teamId}' }
    }
};
const source = Logic.treeSource(shape);
const made = Logic.rowsOfTree(tree, shape, 'free');
const G = '/group-0', T = G + '/team-teams-0', N = T + '/team-children-0', P = '/position-positions-';

test('a_nested_tree_becomes_rows_with_the_same_summary_and_filters', () => {
    const drawn = Logic.nodes(made, source, 'root');
    assert.deepStrictEqual(drawn.map((n) => [n.id, n.parentId, n.title, n.subtitle, n.badge, n.kind, n.state]), [
        [G, 'root', 'Shop', 'S', 'Mech', 'Group', ''], [T, G, 'Day', 'Lead', '2 posts', 'Shift', ''], [N, T, 'Night', '', '0 posts', 'Team', ''],
        [N + P + 0, N, 'Fitter', 'Person A', '', 'Position', 'filled'], [T + P + 0, T, 'Fitter', 'Person A', '', 'Position', 'filled'],
        [T + P + 1, T, 'Welder', '', 'free', 'Position', 'vacant'], [T + P + 2, T, 'Old', '', '', 'Position', 'filled']
    ]);
    assert.deepStrictEqual(Logic.summarizeRows(made, { id: source.countId }, source.summary), { total: 2, filled: 1, vacant: 1, occupancyPercent: 50 });
    assert.deepStrictEqual(ids(Logic.filterRowsByVacancy(made, source, source.summary, 'vacant')), [G, T, T + P + 1]);
    assert.deepStrictEqual(drawn.slice(0, 2).map(source.linkOf), [null, '/p/team?teamId=4']);
    assert.strictEqual(Logic.normalize('كنترل'), 'کنترل');
});

test('rows_become_nodes_and_a_broken_parent_stands_under_the_root', () => {
    const own = Logic.rowsSource({ id: 'id', parent: 'parent', title: 'name', subtitle: 'holder', itemUrl: '/p/x?id={id}' }, '/d/rows');
    const drawn = Logic.nodes([{ id: 'a', parent: 'b' }, { id: 'b', parent: 'a' }, { id: 'c', parent: 'c' }, { id: 'd', parent: 'gone' }, { ID: 'e', parent: 'd', holder: 'P' }, { id: 'd' }, { name: 'n' }], own, 'root');
    assert.deepStrictEqual(drawn.map((n) => n.id + '<' + n.parentId), ['a<root', 'b<root', 'c<root', 'd<root', 'e<d', 'row-6<root']);
    assert.deepStrictEqual(drawn.slice(3, 5).map((n) => n.state), ['vacant', 'filled']);
    assert.strictEqual(own.linkOf({ id: 'a b' }), '/p/x?id=a%20b');
    assert.deepStrictEqual([{ kind: 'Post' }, {}].map((more) => Logic.nodes([{ id: 1 }], Object.assign({ id: 'id' }, more), 'root')[0].kind), ['Post', '']);
    // rows of one named kind are not asked whether somebody holds them
    assert.strictEqual(Logic.nodes([{ id: 1 }], { id: 'id', subtitle: 'holder', kind: 'Post' }, 'root')[0].state, '');
    assert.deepStrictEqual(Object.assign({}, Logic.tonesOf([{ kind: 'Plant' }, { kind: 'Line', also: ['Cell'] }, { kind: 'Post', state: 'vacant' }, { kind: 'Shift' }])),
        { Plant: 1, Line: 2, Cell: 2, Shift: 3 });
});

if (failed) { console.error(failed + ' of ' + total + ' tests failed'); process.exit(1); }
console.log('org chart logic ok: ' + total);
