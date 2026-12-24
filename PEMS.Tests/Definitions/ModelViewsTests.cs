using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Tests.TestSupport;
using PEMS.UI.Abstractions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1293 (IB1a of SCRUM-1250, E2-B): the pure parts of the board and calendar on models (<see cref="ModelViews"/>): the single transition a drop on a status takes, the targets a card may be
/// dropped on (each transition gated once, then each row's condition), the board columns, the conflict flag over the loaded window, the day and span moves, and the order of the move checks.
/// The provider and the movers are registered by IB1b and IB1c. Synthetic data only.
/// </summary>
public sealed class ModelViewsTests
{
    private const string Workflow = """
        { "slug": "desk", "model": "ticket",
          "statuses": [
            { "slug": "open", "title": { "en": "Open", "fa": "باز" }, "initial": true },
            { "slug": "doing", "title": { "en": "In progress", "fa": "در حال انجام" } },
            { "slug": "old", "title": { "en": "Old", "fa": "قدیمی" }, "retired": true },
            { "slug": "dropped", "title": { "en": "Dropped", "fa": "کنار گذاشته" }, "final": true },
            { "slug": "closed", "title": { "en": "Closed", "fa": "بسته" }, "final": true } ],
          "transitions": [
            { "slug": "start", "from": [ "open" ], "to": "doing", "roles": [ "Desk.Agent" ] },
            { "slug": "finish", "from": [ "open" ], "to": "closed", "condition": "record.score > 2" },
            { "slug": "close", "from": [ "doing" ], "to": "closed" },
            { "slug": "drop", "from": [ "open" ], "to": "dropped" },
            { "slug": "discard", "from": [ "open" ], "to": "dropped" },
            { "slug": "escalate", "from": [ "doing" ], "to": "open", "roles": [ "Desk.Lead" ] },
            { "slug": "archive", "from": [ "open" ], "to": "old" } ] }
        """;

    private const string ModelPayload = """
        { "fields": [
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "score", "type": "number", "title": { "fa": "امتیاز", "en": "Score" } },
            { "slug": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
        """;

    private static readonly string[] Agent = ["Desk.Agent"];

    private static ModelFlow Flow() => ModelFlow.Parse("desk.ticket", Workflow)!;

    private static string En(TranslatableText? text) => text!.Resolve(CultureInfo.GetCultureInfo("en"));
    private static string Fa(TranslatableText? text) => text!.Resolve(CultureInfo.GetCultureInfo("fa"));

    /// <summary>Counts every permission question, and refuses the permissions it is given.</summary>
    private sealed class CountingAccess(params string[] denied) : IDefinitionAccess
    {
        public int Calls;
        public Task<bool> CanOpenAsync(string? permission, IReadOnlyCollection<string> roles, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(!denied.Contains(permission, StringComparer.Ordinal));
        }
    }

    // ---- 1, 2: the single transition a drop on a status takes

    [Fact]
    public void A_drop_on_a_status_takes_the_single_transition_to_it()
    {
        var flow = Flow();
        var (transition, refusal) = ModelViews.Pick(flow, "open", "doing");
        Assert.Null(refusal);
        Assert.Equal("start", transition!.Slug);
        Assert.Equal("close", ModelViews.Pick(flow, "doing", "closed").Transition!.Slug);
        Assert.Equal("start", ModelViews.Pick(flow, null, "doing").Transition!.Slug);   // a record made before the workflow is in the initial status
    }

    [Theory]
    [InlineData("open", "dropped")]    // two transitions (drop, discard) lead there: ambiguous
    [InlineData("open", "open")]       // none: the record is already there
    [InlineData("doing", "dropped")]   // none leaves doing for dropped
    [InlineData("open", "old")]        // a retired status is never a target
    [InlineData("open", "nowhere")]
    [InlineData("open", null)]
    public void No_transition_or_two_transitions_to_the_status_are_refused(string? current, string? to)
    {
        var (transition, refusal) = ModelViews.Pick(Flow(), current, to);
        Assert.Null(transition);
        Assert.NotNull(refusal);
        Assert.False(string.IsNullOrWhiteSpace(En(refusal)));
        Assert.False(string.IsNullOrWhiteSpace(Fa(refusal)));
        Assert.NotEqual(En(refusal), Fa(refusal));
    }

    [Fact]
    public void A_drop_with_no_transition_says_only_allowed_transitions_are_accepted()
    {
        var refusal = ModelViews.Pick(Flow(), "doing", "dropped").Refusal;
        Assert.Equal("Only allowed transitions are accepted.", En(refusal));   // the text of the task board today
        Assert.Equal("فقط گذارهای مجاز پذیرفته می‌شود.", Fa(refusal));
    }

    // ---- 3: allowed, gated once per transition, then each row's condition

    [Fact]
    public async Task Allowed_lists_only_targets_the_user_may_take_and_checks_each_transition_once()
    {
        var type = ModelRecords.Parse("desk", "ticket", ModelPayload);
        var access = new CountingAccess("desk.ticket.close");
        await using var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(access).BuildServiceProvider();
        var flow = Flow();

        var gate = await ModelViews.GateAsync(services, type, flow, Agent, CancellationToken.None);

        // escalate needs Desk.Lead: refused by the role test without a permission question; close is refused by its permission
        Assert.Equal(new[] { "archive", "discard", "drop", "finish", "start" }, gate.OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal(6, access.Calls);   // start, finish, close, drop, discard, archive: once each

        var rows = Enumerable.Range(1, 500).Select(i => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
        {
            ["id"] = i, ["status"] = (i % 3) switch { 0 => "open", 1 => "doing", _ => null }, ["score"] = i % 2 == 0 ? 5m : 1m,
        }).ToList();
        var allowed = ModelViews.Allowed(flow, ModelFlow.StatusField(type)!, gate, rows, "agent.one", Agent);

        Assert.Equal(6, access.Calls);   // 500 rows ask nothing more
        Assert.Equal(rows.Count, allowed.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var status = rows[i]["status"] as string ?? "open";
            var high = (decimal)rows[i]["score"]! > 2;
            string[] expected = status == "doing" ? [] : high ? ["doing", "closed"] : ["doing"];   // dropped: two transitions; old: retired; closed from open: its condition
            Assert.Equal(expected, allowed[i]);
        }
    }

    [Fact]
    public async Task A_user_without_the_role_or_the_permission_gets_no_target()
    {
        var type = ModelRecords.Parse("desk", "ticket", ModelPayload);
        var access = new CountingAccess("desk.ticket.start", "desk.ticket.finish", "desk.ticket.drop", "desk.ticket.discard", "desk.ticket.archive", "desk.ticket.close");
        await using var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(access).BuildServiceProvider();
        var gate = await ModelViews.GateAsync(services, type, Flow(), ["Desk.Viewer"], CancellationToken.None);
        Assert.Empty(gate);
        Assert.Equal(5, access.Calls);   // start and escalate are refused by their roles first
        var row = new Dictionary<string, object?> { ["id"] = 1, ["status"] = "open", ["score"] = 9m };
        Assert.Empty(ModelViews.Allowed(Flow(), ModelFlow.StatusField(type)!, gate, [row], "viewer", ["Desk.Viewer"])[0]);
    }

    // ---- 4: the board columns

    [Fact]
    public void Columns_are_the_flow_statuses_with_titles_in_both_languages()
    {
        var en = ModelViews.Columns(Flow(), "en");
        var fa = ModelViews.Columns(Flow(), "fa-IR");
        Assert.Equal(new[] { "open", "doing", "dropped", "closed" }, en.Select(c => c["value"]));   // in the flow's order; the retired status is no column
        Assert.Equal(new[] { "Open", "In progress", "Dropped", "Closed" }, en.Select(c => c["label"]));
        Assert.Equal(new[] { "باز", "در حال انجام", "کنار گذاشته", "بسته" }, fa.Select(c => c["label"]));
        Assert.Equal(new[] { "neutral", "info", "success", "success" }, en.Select(c => c["tone"]));   // the tones of the task board: to do, in progress, done
        Assert.All(en, c => Assert.Equal(new[] { "value", "label", "tone" }, c.Keys));   // the rows data-view reads from groupsUrl
    }

    [Fact]
    public void A_status_title_missing_in_one_language_falls_back_to_the_other_then_to_the_slug()
    {
        var flow = ModelFlow.Parse("desk.ticket", """
            { "slug": "desk", "model": "ticket", "statuses": [ { "slug": "new", "title": { "en": "New" } }, { "slug": "done" } ], "transitions": [] }
            """)!;
        Assert.Equal(new[] { "New", "done" }, ModelViews.Columns(flow, "fa").Select(c => c["label"]));
    }

    // ---- 5-7: the conflict flag

    private static readonly ConflictRule Rule = ConflictRule.Parse(JsonNode.Parse("""
        { "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish", "except": { "status": [ "cancelled", "rejected" ] } }
        """) as JsonObject)!;

    private static readonly DateTime Today = new(2026, 6, 15);
    private static readonly ViewWindow Window = ViewWindow.Parse("-90d", "+365d", Today)!;

    private static Dictionary<string, object?> Order(int id, int? employee, DateTime start, DateTime end, string status = "assigned")
        => new() { ["id"] = id, ["assigned-employee"] = employee, ["planned-start"] = start, ["planned-finish"] = end, ["status"] = status };

    [Fact]
    public void Overlapping_windows_of_one_employee_are_flagged_conflict()
    {
        var d = Today.AddDays(3);
        var rows = new[]
        {
            Order(1, 7, d.AddHours(8), d.AddHours(12)),
            Order(2, 7, d.AddHours(11), d.AddHours(15)),    // overlaps 1
            Order(3, 7, d.AddHours(15), d.AddHours(17)),    // touches 2 at 15:00: no overlap
            Order(4, 8, d.AddHours(9), d.AddHours(10)),     // another employee
            Order(5, null, d.AddHours(9), d.AddHours(10)),  // nobody assigned
            Order(6, null, d.AddHours(9), d.AddHours(10)),
        };
        Assert.Equal(new[] { true, true, false, false, false, false }, ModelViews.Conflicts(rows, Rule, Window));
        Assert.Equal(ViewWindow.Parse(null, null, Today), Window);   // no window: today - 90 days to today + 365 days, as the maintenance calendar loads
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("rejected")]
    [InlineData("Cancelled")]
    public void A_cancelled_or_rejected_row_neither_gets_nor_causes_a_conflict(string status)
    {
        var d = Today.AddDays(3);
        var rows = new[] { Order(1, 7, d.AddHours(8), d.AddHours(12)), Order(2, 7, d.AddHours(9), d.AddHours(11), status) };
        Assert.Equal(new[] { false, false }, ModelViews.Conflicts(rows, Rule, Window));
        var three = rows.Append(Order(3, 7, d.AddHours(10), d.AddHours(13))).ToArray();
        Assert.Equal(new[] { true, false, true }, ModelViews.Conflicts(three, Rule, Window));   // the others still clash with each other
    }

    [Fact]
    public void A_row_outside_the_window_causes_no_conflict()
    {
        var early = Today.AddDays(-200);
        var late = Today.AddDays(400);
        var rows = new[]
        {
            Order(1, 7, early, Today.AddDays(500)),                    // spans the window: inside
            Order(2, 7, early.AddDays(1), early.AddDays(2)),           // ends before the window: out
            Order(3, 7, late, late.AddDays(1)),                        // starts after the window: out
            Order(4, 7, late.AddHours(1), late.AddHours(5)),           // out, even though it overlaps 3
            Order(5, 9, Today.AddDays(-90).AddHours(-2), Today.AddDays(-90)),   // ends exactly at the window's start: out
        };
        Assert.Equal(new[] { false, false, false, false, false }, ModelViews.Conflicts(rows, Rule, Window));
        Assert.Equal(new[] { true, false, true, true, false }, ModelViews.Conflicts(rows, Rule, new ViewWindow(late.AddDays(-1), late.AddDays(5))));   // a later window: 1, 3 and 4 are in it and overlap
    }

    [Fact]
    public void A_row_without_start_or_end_neither_gets_nor_causes_a_conflict()
    {
        var d = Today.AddDays(3);
        var rows = new[] { Order(1, 7, d, d.AddHours(4)), new Dictionary<string, object?> { ["id"] = 2, ["assigned-employee"] = 7, ["planned-start"] = d, ["planned-finish"] = null } };
        Assert.Equal(new[] { false, false }, ModelViews.Conflicts(rows, Rule, Window));
    }

    [Theory]
    [InlineData("""{ "start": "a", "end": "b" }""")]                         // no overlap field
    [InlineData("""{ "overlap": "e", "end": "b" }""")]                       // no start
    [InlineData("""{ "overlap": "e", "start": "a" }""")]                     // no end
    [InlineData("""{ "overlap": "e", "start": "a", "end": "b", "except": [ "x" ] }""")]   // except is { field: [values] }
    public void A_conflict_rule_without_its_fields_does_not_parse(string json) => Assert.Null(ConflictRule.Parse(JsonNode.Parse(json) as JsonObject));

    [Theory]
    [InlineData("-90d", "+365d", "2026-03-17", "2027-06-15")]
    [InlineData("0d", "+7d", "2026-06-15", "2026-06-22")]
    [InlineData("2026-01-01", "2026-02-01", "2026-01-01", "2026-02-01")]
    public void A_window_is_days_from_today_or_dates(string from, string to, string start, string end)
        => Assert.Equal(new ViewWindow(DateTime.Parse(start, CultureInfo.InvariantCulture), DateTime.Parse(end, CultureInfo.InvariantCulture)), ViewWindow.Parse(from, to, Today));

    [Theory]
    [InlineData("-90x", "+1d")]
    [InlineData("+5d", "-5d")]   // the end before the start
    [InlineData("soon", "+1d")]
    public void A_window_that_does_not_read_is_null(string from, string to) => Assert.Null(ViewWindow.Parse(from, to, Today));

    // ---- 9-11: the day and span moves

    [Fact]
    public void A_day_move_keeps_the_time_of_day_and_the_duration()
    {
        var start = new DateTime(2026, 6, 15, 9, 30, 0);
        var move = ModelViews.DayMove(start, start.AddHours(26).AddMinutes(15), new DateTime(2026, 6, 20));
        Assert.Null(move.Refusal);
        Assert.Equal(new DateTime(2026, 6, 20, 9, 30, 0), move.Start);
        Assert.Equal(new DateTime(2026, 6, 21, 11, 45, 0), move.End);   // the finish moves too: 26 h 15 min later
        Assert.Equal(new DateTime(2026, 6, 10, 9, 30, 0), ModelViews.DayMove(start, start.AddHours(1), new DateTime(2026, 6, 10, 17, 0, 0)).Start);   // the dropped date's own time is ignored
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void A_day_move_of_a_row_without_start_or_end_is_refused(bool hasStart, bool hasEnd)
    {
        var start = new DateTime(2026, 6, 15, 9, 0, 0);
        var move = ModelViews.DayMove(hasStart ? start : null, hasEnd ? start.AddHours(2) : null, new DateTime(2026, 6, 20));
        Assert.Null(move.Start);
        Assert.Null(move.End);
        Assert.Equal("The record has no start or end to move.", En(move.Refusal));
        Assert.Equal("رکورد شروع یا پایانی برای جابه‌جایی ندارد.", Fa(move.Refusal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-60)]
    public void A_span_move_with_the_end_not_after_the_start_is_refused(int minutes)
    {
        var start = new DateTime(2026, 6, 15, 9, 0, 0);
        var move = ModelViews.SpanMove(start, start.AddMinutes(minutes));
        Assert.Null(move.Start);
        Assert.Equal("The end must be after the start.", En(move.Refusal));
        Assert.Equal("پایان باید بعد از شروع باشد.", Fa(move.Refusal));
        Assert.NotNull(ModelViews.SpanMove(null, start).Refusal);
        Assert.NotNull(ModelViews.SpanMove(start, null).Refusal);
        var ok = ModelViews.SpanMove(start, start.AddMinutes(1));
        Assert.Equal((start, start.AddMinutes(1), (TranslatableText?)null), (ok.Start!.Value, ok.End!.Value, ok.Refusal));
    }

    // ---- 12: the order of the move checks (ruling 2 of the re-review)

    [Fact]
    public async Task The_move_checks_run_in_the_old_order_and_the_first_refusal_wins()
    {
        // operation.invoke runs the phase guard before the service; ScheduleWorkOrderAsync then checks finish > start, the row, the instance, status and discipline (guards), the actor (the named
        // check), then writes. A day move reads the row first (MoveDay's "Not found"), because its new finish comes from the row; a lane move has no span to check.
        Assert.Equal(new[] { "phase-guard", "duration", "row", "deny", "guards", "check", "write" }, ModelViews.MoveSteps("span"));
        Assert.Equal(new[] { "phase-guard", "row", "duration", "deny", "guards", "check", "write" }, ModelViews.MoveSteps("day"));
        Assert.Equal(new[] { "phase-guard", "row", "deny", "guards", "check", "write" }, ModelViews.MoveSteps("lane"));
        Assert.Empty(ModelViews.MoveSteps("diagonal"));

        var ran = new List<string>();
        var duration = TranslatableText.Of(("en", "duration"), ("fa", "مدت"));
        var guards = TranslatableText.Of(("en", "guards"), ("fa", "شرط"));
        var (step, refusal) = await ModelViews.RunStepsAsync(ModelViews.MoveSteps("span"), s =>
        {
            ran.Add(s);
            return Task.FromResult(s switch { "duration" => duration, "guards" => guards, _ => null });
        });
        Assert.Equal(("duration", duration), (step, refusal));
        Assert.Equal(new[] { "phase-guard", "duration" }, ran);   // nothing after the first refusal runs, the write least of all

        ran.Clear();
        var (none, noRefusal) = await ModelViews.RunStepsAsync(ModelViews.MoveSteps("lane"), s => { ran.Add(s); return Task.FromResult<TranslatableText?>(null); });
        Assert.Equal(((string?)null, (TranslatableText?)null), (none, noRefusal));
        Assert.Equal(ModelViews.MoveSteps("lane"), ran);
    }

    // ---- record types are unchanged (E1 §1 rule 4)

    [Fact]
    public async Task A_record_type_is_unchanged_it_gets_no_gate_and_asks_nothing()
    {
        // a record type keeps RecordWorkflow (workflow.start/execute); the model views serve models only
        var type = RecordTypeKind.Parse("desk-ticket", """
            { "fields": [ { "name": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } }, { "name": "status", "type": "status", "title": { "fa": "وضعیت", "en": "Status" } } ] }
            """);
        Assert.False(type.IsModel);
        var access = new CountingAccess();
        await using var services = new ServiceCollection().AddSingleton<IDefinitionAccess>(access).BuildServiceProvider();
        Assert.Empty(await ModelViews.GateAsync(services, type, Flow(), Agent, CancellationToken.None));
        Assert.Equal(0, access.Calls);
        Assert.Null(ModelFlow.Parse("ticket", Workflow));
    }

    // ---- SCRUM-1294 (IB1b): test 8, the model-view rows and the registration

    [Fact]
    public void A_workflow_move_with_an_old_version_is_refused_as_stale()
    {
        var loaded = ModelViews.Version(new byte[] { 0, 0, 0, 0, 0, 0, 0x07, 0xD1 });
        var now = ModelViews.Version(new byte[] { 0, 0, 0, 0, 0, 0, 0x07, 0xD5 });
        Assert.Equal("00000000000007D1", loaded);
        Assert.True(ModelViews.IsStale(loaded, now));                         // the card was loaded before another change
        Assert.False(ModelViews.IsStale(now, now));
        Assert.False(ModelViews.IsStale(now!.ToLowerInvariant(), now));       // the same version in either case
        Assert.False(ModelViews.IsStale(null, now));                          // a post without a version is left to the status compare-and-swap
        Assert.True(ModelViews.IsStale(loaded, null));                        // the row has no version any more
        Assert.Equal("The record was changed meanwhile; reload and try again.", En(ModelViews.Stale));
        Assert.Equal("رکورد هم‌زمان تغییر کرد؛ دوباره بارگذاری کنید و دوباره تلاش کنید.", Fa(ModelViews.Stale));
        Assert.Null(ModelViews.Version(null));
    }

    [Fact]
    public void The_view_rows_are_the_model_grid_with_the_paths_the_view_shows()
    {
        var grid = (JsonObject)JsonNode.Parse("""
            { "recordType": "desk.ticket", "fields": [ "title", "assigned-team", "status" ], "sort": [ "-created-at" ],
              "lookups": [ { "name": "assigned-team_label", "field": "assigned-team", "label": "name" } ] }
            """)!;
        var parameters = ModelViews.GridParameters(grid, """[ "assigned-team.code", "assigned-team.code", "assigned-team.lead.name", "Bad Path" ]""");

        Assert.Equal("desk.ticket", parameters["recordType"]);
        Assert.Equal("""["-created-at"]""", parameters["sort"]);
        var lookups = (JsonArray)JsonNode.Parse(parameters["lookups"]!)!;
        Assert.Equal(["assigned-team_label", "assigned-team.code"], lookups.Select(l => (string?)l!["name"]));   // one more label column, once; a longer path is not read
        Assert.Equal(("assigned-team", "code"), ((string?)lookups[1]!["field"], (string?)lookups[1]!["label"]));
        Assert.Single((JsonArray)grid["lookups"]!);                            // the grid source itself is not changed
        Assert.Equal(grid["lookups"]!.ToJsonString(), ModelViews.GridParameters(grid, null)["lookups"]);   // no path: the grid's own label columns
    }

    [Fact]
    public void The_view_rows_carry_the_overdue_and_conflict_flags()
    {
        var d = Today.AddDays(3);
        var rows = new[]
        {
            Order(1, 7, d.AddHours(8), d.AddHours(12)),
            Order(2, 7, d.AddHours(11), d.AddHours(15)),
            Order(3, 8, d.AddHours(8), d.AddHours(9)),
        };
        rows[2]["is-overdue"] = true;
        var flags = JsonNode.Parse("""
            { "overdue": "is-overdue", "conflict": { "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish", "except": { "status": [ "cancelled" ] } } }
            """) as JsonObject;

        var marks = ModelViews.Flags(rows, flags, null, Today)!;
        Assert.Equal(["conflict"], marks[0]);
        Assert.Equal(["conflict"], marks[1]);
        Assert.Equal(["overdue"], marks[2]);
        Assert.All(ModelViews.Flags(rows, flags, JsonNode.Parse("""{ "from": "+10d", "to": "+20d" }""") as JsonObject, Today)!.Take(2), m => Assert.Empty(m));   // outside the window: no conflict
        Assert.Null(ModelViews.Flags(rows, null, null, Today));               // a view without flags gets none
    }

    [Fact]
    public void The_provider_and_the_board_move_check_their_parameters()
    {
        var provider = new ModelViewProvider(null!);
        Assert.Equal("model-view", provider.Key);
        Assert.Empty(provider.ValidateParameters(JsonNode.Parse("""
            { "recordType": "desk.ticket", "view": "calendar", "date": "planned-start", "end": "planned-finish", "subtitle": "assigned-team.name", "paths": [ "assigned-team.name" ],
              "flags": { "overdue": "is-overdue", "conflict": { "overlap": "assigned-employee", "start": "planned-start", "end": "planned-finish" } }, "window": { "from": "-90d", "to": "+365d" } }
            """) as JsonObject));
        var errors = provider.ValidateParameters(JsonNode.Parse("""
            { "recordType": "desk-ticket", "view": "map", "date": "Planned Start", "paths": "x", "flags": { "conflict": { "overlap": "e" } }, "window": { "from": "+5d", "to": "-5d" } }
            """) as JsonObject);
        Assert.Equal(["/recordType", "/view", "/date", "/paths", "/flags/conflict", "/window"], errors.Select(e => e.Pointer));

        var move = new WorkflowMoveAction(null!);
        Assert.Equal("workflow.move", move.Key);
        Assert.Null(move.AllowedRoles);
        Assert.Empty(move.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk.ticket" }""") as JsonObject));
        Assert.Equal("/recordType", Assert.Single(move.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk-ticket" }""") as JsonObject)).Pointer);   // a record type keeps RecordWorkflow
    }

    [Fact]
    public void The_components_register_the_view_rows_and_the_board_move()
    {
        var services = new ServiceCollection();
        EngineRegistrations.AddModelEngines(services);
        Assert.Single(services, d => d.ServiceType == typeof(IGridDataProvider) && d.ImplementationType == typeof(ModelViewProvider) && d.Lifetime == ServiceLifetime.Singleton);
        Assert.Single(services, d => d.ServiceType == typeof(IActionHandler) && d.ImplementationType == typeof(WorkflowMoveAction) && d.Lifetime == ServiceLifetime.Singleton);
        Assert.Single(services, d => d.ServiceType == typeof(IActionHandler) && d.ImplementationType == typeof(PreviewPinAction) && d.Lifetime == ServiceLifetime.Singleton);   // IB6b
    }

    // ---- SCRUM-1294 (IB1c): view.move

    private sealed class Check(Func<NamedFunctionCall, NamedFunctionResult> answer) : INamedFunction
    {
        public string Name => "desk.check-scheduler";
        public List<NamedFunctionCall> Calls { get; } = [];
        public Task<NamedFunctionResult> RunAsync(NamedFunctionCall call, CancellationToken ct) { Calls.Add(call); return Task.FromResult(answer(call)); }
    }

    private static NamedFunctionCall MoveCall(IServiceProvider services)
        => new("desk.ticket", 7, new Dictionary<string, object?> { ["status"] = "assigned" }, ScreenViews.MoveHandler, "assigned", "assigned", "desk.planner", ["Desk.Planner"], services);

    [Fact]
    public async Task A_refusing_check_refuses_the_move_with_its_reason()
    {
        var refusing = new Check(_ => NamedFunctionResult.Refused("Only the head or the deputy of the discipline may schedule.", "فقط سرپرست یا جانشین دیسیپلین می‌تواند زمان‌بندی کند."));
        var services = new ServiceCollection().AddSingleton<INamedFunction>(refusing).BuildServiceProvider();
        var reason = await ViewMoveAction.NamedCheckAsync(services, "desk.check-scheduler", MoveCall(services), default);
        Assert.Equal("Only the head or the deputy of the discipline may schedule.", DefaultTexts.In(reason!, "en"));
        Assert.True(Assert.Single(refusing.Calls).Check);   // asked as a check, not run as an effect

        var allowing = new ServiceCollection().AddSingleton<INamedFunction>(new Check(_ => NamedFunctionResult.Done)).BuildServiceProvider();
        Assert.Null(await ViewMoveAction.NamedCheckAsync(allowing, "desk.check-scheduler", MoveCall(allowing), default));
        var failing = new ServiceCollection().AddSingleton<INamedFunction>(new Check(_ => throw new InvalidOperationException("synthetic"))).BuildServiceProvider();
        Assert.Equal("The move was refused.", DefaultTexts.In((await ViewMoveAction.NamedCheckAsync(failing, "desk.check-scheduler", MoveCall(failing), default))!, "en"));   // fail closed
        Assert.Equal("The action is not set up.", DefaultTexts.In((await ViewMoveAction.NamedCheckAsync(allowing, "desk.other", MoveCall(allowing), default))!, "en"));
    }

    private sealed class RefusingPhases : IRecordPhaseAccess
    {
        public List<(string Model, int? Record, string Part, string Action)> Asked { get; } = [];

        public Task<PhaseDecision> AuthorizeAsync(string recordType, int? recordId, string part, string action, PhaseCaller caller, string? reason = null, string? recordRef = null)
        {
            Asked.Add((recordType, recordId, part, action));   // the real service logs each refusal itself (the log of the model)
            return Task.FromResult(new PhaseDecision(false, "phase", new PhaseText("Scheduling is not allowed in this phase.", "زمان‌بندی در این مرحله مجاز نیست."), "Execution", 409));
        }

        public Task RecordChangeAsync(string recordType, int recordId, string part, string action, PhaseCaller caller, string? recordRef, string? reason, string? before, string? after, string? status = null) => Task.CompletedTask;
        public Task<PhasePage?> PageAsync(string recordType, int recordId, IReadOnlyCollection<string> roles) => Task.FromResult<PhasePage?>(null);
    }

    private const string Scheduled = """
        { "fields": [
            { "slug": "planned-start", "type": "datetime", "title": { "fa": "شروع", "en": "Start" } },
            { "slug": "planned-finish", "type": "datetime", "title": { "fa": "پایان", "en": "Finish" } } ] }
        """;

    private static JsonObject DayMove() => JsonNode.Parse("""
        { "recordType": "desk.ticket", "start": "planned-start", "end": "planned-finish", "mode": "day",
          "guards": [ { "when": "planned-start == null", "message": { "en": "Not planned.", "fa": "برنامه‌ریزی نشده." } } ],
          "check": "desk.check-scheduler",
          "phaseGuard": { "recordType": "desk.ticket", "part": "Schedule", "action": "Edit", "recordId": "field:id", "audit": "Date={date}" } }
        """)!.AsObject();

    [Fact]
    public async Task The_phase_guard_runs_first_and_its_refusal_stops_the_move()
    {
        // ruling 2: the phase guard before the row; the in-memory database has no model table, so reaching the row would fail
        var guard = new RefusingPhases();
        var provider = new ServiceCollection()
            .AddScoped(_ => PemsDbContextFactory.CreateInMemory("view-move-" + Guid.NewGuid().ToString("N")))
            .AddSingleton<IDefinitionStore>(new StubDefinitionStore(new PublishedDefinition("model", "desk.ticket", "core", 1, Scheduled, "h1", """{ "en": "Ticket", "fa": "تیکت" }""")))
            .AddSingleton<IDefinitionAccess>(new OpenDefinitionAccess())
            .AddSingleton<IRecordPhaseAccess>(guard)
            .AddScoped<RecordTypeRegistry>()
            .BuildServiceProvider();
        var outcome = await new ViewMoveAction(provider.GetRequiredService<IServiceScopeFactory>()).ExecuteAsync(
            new ActionInvocation(new Dictionary<string, string?> { ["id"] = "42", ["date"] = "2026-03-04", ["version"] = "00000000000007D1" }, "en", ["Desk.Planner"], "desk.planner", DayMove()), default);
        Assert.False(outcome.Ok);
        Assert.Equal("Scheduling is not allowed in this phase.", DefaultTexts.In(outcome.FormError!, "en"));
        Assert.Equal(("desk.ticket", (int?)42, "Schedule", "Edit"), Assert.Single(guard.Asked));
    }

    [Fact]
    public void View_move_checks_its_parameters_and_is_registered()
    {
        var action = new ViewMoveAction(null!);
        Assert.Empty(action.ValidateParameters(DayMove()));
        Assert.Empty(action.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk.ticket", "lane": "assigned-team", "mode": "lane" }""")!.AsObject()));
        var errors = action.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk.ticket", "mode": "range", "guards": "x", "check": 3, "phaseGuard": { "recordType": "desk.ticket", "part": "No where", "action": "Edit", "recordId": "field:id" } }""")!.AsObject())
            .Select(e => e.Pointer).ToList();
        Assert.Contains("/mode", errors);
        Assert.Contains("/guards", errors);
        Assert.Contains("/check", errors);
        Assert.Contains("/phaseGuard/part", errors);
        Assert.Contains("/lane", action.ValidateParameters(JsonNode.Parse("""{ "recordType": "desk.ticket", "mode": "lane" }""")!.AsObject()).Select(e => e.Pointer));
        Assert.Equal(ScreenViews.MoveHandler, action.Key);

        var services = new ServiceCollection();
        EngineRegistrations.AddModelEngines(services);
        Assert.Single(services, d => d.ServiceType == typeof(IActionHandler) && d.ImplementationType == typeof(ViewMoveAction) && d.Lifetime == ServiceLifetime.Singleton);
    }
}
