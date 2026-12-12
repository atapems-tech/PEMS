using Microsoft.Extensions.DependencyInjection;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1295 (E2 IB3a): the pure rank engine of a model's rank field, the generic form of TaskManagerService.MoveRankAsync, ReorderAsync and SetSprintAsync and of TaskAccess.CanRank
/// (the lead-only gate). Synthetic slugs only (desk.ticket, its desk and sprint scope).
/// </summary>
public sealed class RecordRanksTests
{
    private static readonly string DeskA = RecordRanks.ScopeOf("desk-a", "s1");
    private static readonly string DeskAOther = RecordRanks.ScopeOf("desk-a", "s2");
    private static readonly string DeskB = RecordRanks.ScopeOf("desk-b", "s1");

    private static RankedRow Row(int id, decimal rank, string? scope = null, bool active = true) => new(id, rank, active, scope ?? DeskA);

    private static Dictionary<int, decimal> Apply(IReadOnlyList<RankedRow> rows, RankOutcome outcome)
    {
        var ranks = rows.ToDictionary(r => r.Id, r => r.Rank);
        foreach (var w in outcome.Writes) ranks[w.Id] = w.Rank;
        return ranks;
    }

    private static int[] Order(IReadOnlyList<RankedRow> rows, RankOutcome outcome, string scope)
    {
        var ranks = Apply(rows, outcome);
        return rows.Where(r => r.Scope == scope && r.Active).OrderBy(r => ranks[r.Id]).ThenBy(r => r.Id).Select(r => r.Id).ToArray();
    }

    // 1
    [Fact]
    public void Up_swaps_with_the_previous_row_of_its_scope_and_renumbers()
    {
        // ranks with gaps and a tie; an inactive row and a row of another scope sit between them and are not touched
        RankedRow[] rows = [Row(1, 2m), Row(2, 2m), Row(3, 7.5m), Row(4, 3m, active: false), Row(5, 4m, DeskB), Row(6, 9m)];

        var up = RecordRanks.Up(true, rows, 3);

        Assert.True(up.Ok);
        Assert.Equal([1, 3, 2, 6], Order(rows, up, DeskA));
        var ranks = Apply(rows, up);
        Assert.Equal([1m, 2m, 3m, 4m], new[] { ranks[1], ranks[3], ranks[2], ranks[6] });
        Assert.DoesNotContain(up.Writes, w => w.Id is 4 or 5);
        Assert.Equal(3m, ranks[4]);
        Assert.Equal(4m, ranks[5]);

        var down = RecordRanks.Down(true, rows, 1);
        Assert.True(down.Ok);
        Assert.Equal([2, 1, 3, 6], Order(rows, down, DeskA));
    }

    // 2
    [Fact]
    public void At_the_top_nothing_changes()
    {
        RankedRow[] rows = [Row(1, 1m), Row(2, 2m), Row(3, 3m)];

        var top = RecordRanks.Up(true, rows, 1);
        var bottom = RecordRanks.Down(true, rows, 3);
        var inactive = RecordRanks.Up(true, [.. rows, Row(4, 4m, active: false)], 4);
        var missing = RecordRanks.Up(true, rows, 99);

        foreach (var outcome in new[] { top, bottom, inactive, missing })
        {
            Assert.True(outcome.Ok);
            Assert.Empty(outcome.Writes);
        }
    }

    // 3
    [Fact]
    public void Reorder_reslots_only_the_given_rows()
    {
        // 4 (Done, inactive) and 5 (not shown) keep their place; 1, 2, 3 swap among their own slots 1, 3, 6
        RankedRow[] rows = [Row(1, 1m), Row(5, 2m), Row(2, 3m), Row(4, 4m, active: false), Row(3, 6m)];

        var outcome = RecordRanks.Reorder(true, rows, [3, 1, 2]);

        Assert.True(outcome.Ok);
        var ranks = Apply(rows, outcome);
        Assert.Equal(1m, ranks[3]);
        Assert.Equal(3m, ranks[1]);
        Assert.Equal(6m, ranks[2]);
        Assert.Equal(2m, ranks[5]);
        Assert.Equal(4m, ranks[4]);
        Assert.DoesNotContain(outcome.Writes, w => w.Id is 4 or 5);
    }

    // 4
    [Fact]
    public void Equal_slots_are_bumped_apart_by_a_thousandth()
    {
        RankedRow[] rows = [Row(1, 5m), Row(2, 5m), Row(3, 5m), Row(4, 8m)];

        var outcome = RecordRanks.Reorder(true, rows, [4, 3, 2, 1]);

        Assert.True(outcome.Ok);
        var ranks = Apply(rows, outcome);
        Assert.Equal(5m, ranks[4]);
        Assert.Equal(5.001m, ranks[3]);
        Assert.Equal(5.002m, ranks[2]);
        Assert.Equal(8m, ranks[1]);
        Assert.Equal([4, 3, 2, 1], Order(rows, outcome, DeskA));
    }

    // 5 (negative)
    [Fact]
    public void A_reorder_across_scopes_or_with_an_inactive_or_repeated_id_or_none_or_over_500_is_stale()
    {
        RankedRow[] rows = [Row(1, 1m), Row(2, 2m), Row(3, 3m, DeskB), Row(4, 4m, active: false), Row(5, 5m, DeskAOther)];
        var many = Enumerable.Range(1, 501).Select(i => Row(i, i)).ToArray();

        var cases = new[]
        {
            RecordRanks.Reorder(true, rows, [1, 3]),                       // across desks
            RecordRanks.Reorder(true, rows, [1, 5]),                       // across sprints
            RecordRanks.Reorder(true, rows, [1, 4]),                       // an inactive row
            RecordRanks.Reorder(true, rows, [1, 2, 1]),                    // repeated
            RecordRanks.Reorder(true, rows, []),                           // none
            RecordRanks.Reorder(true, rows, [1, 99]),                      // gone meanwhile
            RecordRanks.Reorder(true, rows, [1, 2], DeskAOther),           // not the scope the page showed
            RecordRanks.Reorder(true, many, [.. many.Select(r => r.Id)]),  // over 500
        };

        foreach (var outcome in cases)
        {
            Assert.False(outcome.Ok);
            Assert.Equal(RecordRanks.StaleOrder, outcome.Refusal!.Code);
            Assert.Equal("Tm_Err_StaleOrder", outcome.Refusal.MessageKey);
            Assert.Empty(outcome.Writes);
        }
        Assert.True(RecordRanks.Reorder(true, many[..500], [.. many[..500].Select(r => r.Id).Reverse()]).Ok);
        Assert.True(RecordRanks.Reorder(true, rows, [2, 1], DeskA).Ok);
    }

    // 6
    [Fact]
    public void A_new_row_and_a_row_moved_to_another_scope_go_last()
    {
        // max + 1 over every row of the scope, an inactive one included (as SetSprintAsync); an empty scope starts at 1
        RankedRow[] rows = [Row(1, 1m), Row(2, 4.5m), Row(3, 9m, active: false), Row(4, 20m, DeskB), Row(5, 2m, DeskAOther)];

        Assert.Equal(10m, RecordRanks.Place(rows, DeskA));
        Assert.Equal(1m, RecordRanks.Place(rows, RecordRanks.ScopeOf("desk-c", null)));

        var moved = RecordRanks.MoveScope(true, rows, 5, DeskA, targetHolds: true);
        Assert.True(moved.Ok);
        Assert.Equal([new RankWrite(5, 10m)], moved.Writes);
    }

    // 7
    [Fact]
    public void Moving_to_the_same_scope_changes_nothing()
    {
        RankedRow[] rows = [Row(1, 1m), Row(2, 2m)];

        var outcome = RecordRanks.MoveScope(true, rows, 1, DeskA, targetHolds: true);

        Assert.True(outcome.Ok);
        Assert.Empty(outcome.Writes);
    }

    // 8 (negative)
    [Fact]
    public void A_closed_sprint_or_one_of_another_space_is_refused()
    {
        var spec = RecordRanks.Parse(JsonNode.Parse("""
            { "scope": ["desk", "sprint"], "active": "is-active",
              "scopeTargets": { "sprint": { "where": { "state": { "not": "Closed" } }, "same": "desk" } } }
            """))!;
        var target = spec.Targets["sprint"];
        var ticket = new Dictionary<string, object?> { ["desk"] = 7, ["sprint"] = 1 };
        Dictionary<string, object?> Sprint(string state, object desk) => new() { ["state"] = state, ["desk"] = desk };

        Assert.True(RecordRanks.TargetHolds(target, 2, Sprint("Active", 7), ticket));
        Assert.True(RecordRanks.TargetHolds(target, 2, Sprint("Planned", "7"), ticket));    // the same value as text or number
        Assert.False(RecordRanks.TargetHolds(target, 2, Sprint("Closed", 7), ticket));
        Assert.False(RecordRanks.TargetHolds(target, 2, Sprint("Active", 8), ticket));
        Assert.False(RecordRanks.TargetHolds(target, 2, null, ticket));                       // the sprint is gone
        Assert.True(RecordRanks.TargetHolds(target, null, null, ticket));                     // back to the backlog: no target row to check
        Assert.True(RecordRanks.TargetHolds(null, 2, null, ticket));                          // a scope field without scopeTargets

        RankedRow[] rows = [Row(1, 1m), Row(2, 1m, DeskAOther)];
        var refused = RecordRanks.MoveScope(true, rows, 1, DeskAOther, targetHolds: false);
        Assert.False(refused.Ok);
        Assert.Equal(RecordRanks.InvalidScope, refused.Refusal!.Code);
        Assert.Equal("Tm_Err_InvalidSprint", refused.Refusal.MessageKey);
        Assert.Empty(refused.MissingLanguages());
        Assert.Empty(refused.Writes);

        // a closed current sprint is refused even when it does not change (SetSprintAsync checks the sprint before the no-op)
        Assert.False(RecordRanks.MoveScope(true, rows, 1, DeskA, targetHolds: false).Ok);

        // the definition's own message replaces the generic one
        var named = RecordRanks.Parse(JsonNode.Parse("""
            { "scope": ["desk", "sprint"], "scopeTargets": { "sprint": { "same": "desk", "message": { "fa": "اسپرینت نامعتبر است.", "en": "Invalid sprint." } } } }
            """))!;
        var own = RecordRanks.MoveScope(true, rows, 1, DeskAOther, targetHolds: false, named.Targets["sprint"]);
        Assert.Equal("Invalid sprint.", own.Refusal!.Message.Texts["en"]);
    }

    // 9 (negative)
    [Fact]
    public void An_inactive_row_may_not_change_scope()
    {
        RankedRow[] rows = [Row(1, 1m, active: false), Row(2, 1m, DeskAOther)];

        var outcome = RecordRanks.MoveScope(true, rows, 1, DeskAOther, targetHolds: true);

        Assert.False(outcome.Ok);
        Assert.Equal(RecordRanks.NotAuthorized, outcome.Refusal!.Code);
        Assert.Equal("Tm_Err_NotAuthorized", outcome.Refusal.MessageKey);
        Assert.Empty(outcome.Writes);
        Assert.False(RecordRanks.MoveScope(true, rows, 99, DeskAOther, targetHolds: true).Ok);   // a row that is gone
    }

    // 10 (negative)
    [Fact]
    public void An_editor_who_is_not_a_lead_of_the_space_may_not_rank_reorder_or_change_scope()
    {
        var spec = RecordRanks.Parse(JsonNode.Parse("""
            { "scope": ["desk", "sprint"], "active": "is-active",
              "gate": { "exists": { "model": "desk.desk-member", "match": { "desk": "desk" }, "user": "employee", "where": { "role": "Lead" } } } }
            """))!;
        JsonObject? asked = null;
        bool NotALead(JsonObject gate) { asked = gate; return false; }

        var mayRank = RecordRanks.Gate(canWrite: true, spec, NotALead);

        Assert.False(mayRank);
        Assert.Equal("Lead", asked!["exists"]!["where"]!["role"]!.GetValue<string>());   // the membership answer is asked with the gate's where
        Assert.True(RecordRanks.Gate(canWrite: true, spec, _ => true));

        RankedRow[] rows = [Row(1, 1m), Row(2, 2m), Row(3, 1m, DeskAOther)];
        foreach (var outcome in new[]
                 {
                     RecordRanks.Up(mayRank, rows, 2), RecordRanks.Down(mayRank, rows, 1),
                     RecordRanks.Reorder(mayRank, rows, [2, 1]), RecordRanks.Reorder(mayRank, rows, []),   // the gate answers before the stale check
                     RecordRanks.MoveScope(mayRank, rows, 1, DeskAOther, targetHolds: true),
                 })
        {
            Assert.False(outcome.Ok);
            Assert.Equal(RecordRanks.NotAuthorized, outcome.Refusal!.Code);
            Assert.Empty(outcome.MissingLanguages());
            Assert.Empty(outcome.Writes);
        }
    }

    // 11
    [Fact]
    public void Without_a_gate_the_edit_permission_alone_decides()
    {
        var spec = RecordRanks.Parse(JsonNode.Parse("""{ "scope": ["desk"] }"""))!;
        var gated = RecordRanks.Parse(JsonNode.Parse("""{ "scope": ["desk"], "gate": { "exists": { "model": "desk.desk-member", "match": { "desk": "desk" }, "user": "employee" } } }"""))!;
        var calls = 0;
        bool Member(JsonObject _) { calls++; return true; }

        Assert.True(RecordRanks.Gate(canWrite: true, spec, Member));
        Assert.False(RecordRanks.Gate(canWrite: false, spec, Member));
        Assert.False(RecordRanks.Gate(canWrite: false, gated, Member));   // the edit permission is checked first: a lead without it may not rank
        Assert.Equal(0, calls);
        Assert.Null(spec.Gate);
    }

    [Fact]
    public void The_rank_property_parses_and_its_definition_check_names_wrong_fields()
    {
        var spec = RecordRanks.Parse(JsonNode.Parse("""
            { "scope": ["desk", "sprint"], "active": "is-active",
              "scopeTargets": { "sprint": { "where": { "state": { "notIn": ["Closed"] } }, "same": "desk" } } }
            """))!;
        Assert.Equal(["desk", "sprint"], spec.Scope);
        Assert.Equal("is-active", spec.Active);
        Assert.Equal("desk", spec.Targets["sprint"].Same);
        Assert.Null(RecordRanks.Parse(null));

        string[] fields = ["desk", "sprint", "is-active", "state"];
        List<DefinitionFieldError> Check(string json) { var e = new List<DefinitionFieldError>(); RecordRanks.Validate(JsonNode.Parse(json), fields, "/fields/3/rank", e); return e; }

        Assert.Empty(Check("""{ "scope": ["desk", "sprint"], "active": "is-active", "gate": { "exists": { "model": "desk.desk-member" } }, "scopeTargets": { "sprint": { "same": "desk", "where": { "state": { "ne": "Closed" } } } } }"""));
        Assert.Empty(Check("{}"));   // no scope: the whole model is one list
        Assert.Contains(Check("""{ "scope": ["queue"] }"""), e => e is { Pointer: "/fields/3/rank/scope/0", Code: "unknown-field" });
        Assert.Contains(Check("""{ "scope": ["desk", "desk"] }"""), e => e.Code == "duplicate");
        Assert.Contains(Check("""{ "active": "closed" }"""), e => e is { Pointer: "/fields/3/rank/active", Code: "unknown-field" });
        Assert.Contains(Check("""{ "order": "asc" }"""), e => e is { Pointer: "/fields/3/rank/order", Code: "unknown-property" });
        Assert.Contains(Check("""{ "gate": { "any": {} } }"""), e => e is { Pointer: "/fields/3/rank/gate", Code: "wrong-type" });
        Assert.Contains(Check("""{ "scope": ["desk"], "scopeTargets": { "sprint": { "same": "desk" } } }"""), e => e is { Pointer: "/fields/3/rank/scopeTargets/sprint", Code: "unknown-field" });
        Assert.Contains(Check("""{ "scope": ["desk", "sprint"], "scopeTargets": { "sprint": { "same": "sprint" } } }"""), e => e is { Pointer: "/fields/3/rank/scopeTargets/sprint/same" });
        Assert.Contains(Check("""{ "scope": ["desk", "sprint"], "scopeTargets": { "sprint": { "where": { "state": { "like": "C%" } } } } }"""), e => e is { Pointer: "/fields/3/rank/scopeTargets/sprint/where/state" });
        Assert.Contains(Check("""{ "scope": ["desk", "sprint"], "scopeTargets": { "sprint": { "message": "closed" } } }"""), e => e.Pointer == "/fields/3/rank/scopeTargets/sprint/message");
        Assert.Contains(Check("[]"), e => e is { Pointer: "/fields/3/rank", Code: "wrong-type" });
    }

    [Fact]
    public void A_record_type_with_a_decimal_rank_field_is_unchanged()
    {
        // the rank property is read by the binding slice (A13); until then a record type's rank column validates and behaves as before
        const string payload = """
            { "titleField": "title",
              "fields": [
                { "name": "title", "type": "text", "maxLength": 200, "title": { "fa": "عنوان", "en": "Title" } },
                { "name": "rank", "type": "decimal", "title": { "fa": "رتبه", "en": "Rank" } } ] }
            """;

        Assert.Empty(new RecordTypeKind().Validate(payload, new DefinitionLimits()));
    }

    // ---- SCRUM-1294 (IB3b): the rank handlers

    private const string RankedTask = """
        { "fields": [
            { "slug": "work-space", "type": "text", "maxLength": 40, "title": { "fa": "فضا", "en": "Space" } },
            { "slug": "rank", "type": "decimal", "scale": 3, "title": { "fa": "رتبه", "en": "Rank" },
              "rank": { "scope": ["work-space"],
                        "gate": { "exists": { "model": "tasks.work-space-member", "match": { "work-space": "work-space" }, "user": "employee", "where": { "role": "Lead" } } } } } ] }
        """;

    [Fact]
    public void The_gate_builds_the_exists_with_where_through_RecordRowAccess()
    {
        var type = ModelRecords.Parse("tasks", "task", RankedTask);
        var spec = type.Field("rank")!.Rank!;
        var values = new List<object?>();
        var sql = RecordRowAccess.ExistsCondition(type, spec.Gate!["exists"] as JsonObject, "desk.lead", v => { values.Add(v); return "@p" + values.Count; });
        Assert.StartsWith("EXISTS (SELECT 1 FROM [tasks].[work-space-member] a_m WHERE ", sql);
        Assert.Contains("a_m.[work-space] = [tasks].[task].[work-space]", sql);   // the member row of the ranked row's space
        Assert.Contains("a_m.[role] = @p2", sql);                                // with the where of the A10 hook
        Assert.Equal(["desk.lead", "Lead"], values);
    }

    [Fact]
    public void Reorder_ids_are_read_from_a_list_or_a_comma_list()
    {
        Assert.Equal([3, 1, 2], RankReorderAction.Ids("[3,1,2]"));
        Assert.Equal([3, 1], RankReorderAction.Ids(" 3, 1 "));
        Assert.Empty(RankReorderAction.Ids(null)!);
        Assert.Null(RankReorderAction.Ids("3,x"));   // stale
        Assert.Null(RankReorderAction.Ids("3,-1"));
    }

    [Fact]
    public void The_rank_handlers_check_their_parameters_and_are_registered()
    {
        var set = new RankSetScopeAction(null!);
        Assert.Empty(set.ValidateParameters(JsonNode.Parse("""{ "recordType": "tasks.task", "field": "rank", "scope": "work-space" }""")!.AsObject()));
        var errors = set.ValidateParameters(JsonNode.Parse("""{ "recordType": "tasks.task" }""")!.AsObject()).Select(e => e.Pointer).ToList();
        Assert.Contains("/field", errors);
        Assert.Contains("/scope", errors);
        Assert.Contains("/field", new RankUpAction(null!).ValidateParameters(JsonNode.Parse("""{ "recordType": "tasks.task", "field": "Rank" }""")!.AsObject()).Select(e => e.Pointer));
        Assert.Equal(["rank.up", "rank.down", "rank.reorder", "rank.set-scope"],
            new IActionHandler[] { new RankUpAction(null!), new RankDownAction(null!), new RankReorderAction(null!), set }.Select(h => h.Key));

        var services = new ServiceCollection();
        EngineRegistrations.AddModelEngines(services);
        foreach (var handler in new[] { typeof(RankUpAction), typeof(RankDownAction), typeof(RankReorderAction), typeof(RankSetScopeAction) })
            Assert.Single(services, d => d.ServiceType == typeof(IActionHandler) && d.ImplementationType == handler && d.Lifetime == ServiceLifetime.Singleton);
    }
}
