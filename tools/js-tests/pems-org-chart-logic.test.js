// SCRUM-1299 (E2 IB8a): the rows-mode helpers of pems-org-chart-logic.js (staffing summary, field filter that keeps ancestors, vacancy filter, filter choices),
// next to the team-tree helpers they mirror. Node 18+, no packages; synthetic rows only.
'use strict';
const assert = require('assert');
const Logic = require('../../PEMS.UI/wwwroot/pems-org-chart-logic.js');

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
    // the same shape as the team-tree summary, also for no rows
    assert.deepStrictEqual(Logic.summarizeRows([], keys, summary), Logic.summarize([]));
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
    // as the team-tree vacancy filter: matching active positions stay with their ancestors, the rest go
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

test('the_team_tree_helpers_are_unchanged', () => {
    const tree = [{ teams: [{ positions: [{ positionId: 1, isVacant: false }, { positionId: 1, isVacant: false }, { positionId: 2, isVacant: true }, { positionId: 3, isActive: false }] }] }];
    assert.deepStrictEqual(Logic.summarize(tree), { total: 2, filled: 1, vacant: 1, occupancyPercent: 50 });
    assert.strictEqual(Logic.filterTree(tree, 'vacant')[0].teams[0].positions.length, 1);
    assert.strictEqual(Logic.normalize('كنترل'), 'کنترل');
});

if (failed) { console.error(failed + ' of ' + total + ' tests failed'); process.exit(1); }
console.log('org chart logic ok: ' + total);
