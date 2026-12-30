using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1302 (E1-A8 of SCRUM-1250), heavy: a cascading lookup of a model on SQL Server. The save refuses a stage of another approach on the stage field (the synthesized rule, checked by
/// the record engine's rules), and the derived options grid answers only the stages of the chosen approach. Run after R17 (the runner leaves SQL classes out of the light tiers).
/// </summary>
public sealed class ModelLookupFilterSqlTests
{
    private const string Stage = """
        { "titleField": "name",
          "fields": [
            { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "approach", "type": "text", "maxLength": 20, "title": { "fa": "رویکرد", "en": "Approach" } } ] }
        """;

    private const string Ticket = """
        { "fields": [
            { "slug": "approach", "type": "text", "maxLength": 20, "title": { "fa": "رویکرد", "en": "Approach" } },
            { "slug": "stage", "type": "lookup", "target": "@module.stage", "filter": { "approach": "approach" }, "title": { "fa": "مرحله", "en": "Stage" } } ] }
        """;

    private static readonly JsonObject StageMap = new() { ["name"] = "name", ["approach"] = "approach" };
    private static readonly JsonObject TicketMap = new() { ["approach"] = "approach", ["stage"] = "stage" };

    private static Dictionary<string, string?> Values(params (string Key, string? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public async Task A_posted_stage_of_another_approach_is_refused_on_the_stage_field()
    {
        await using var h = await ModelSqlHarness.StartAsync(("stage", Stage), ("ticket", Ticket));
        var plan = await h.CreateAsync("stage", StageMap, Values(("name", "Plan"), ("approach", "pdca")));
        var define = await h.CreateAsync("stage", StageMap, Values(("name", "Define"), ("approach", "dmaic")));
        Assert.True(plan.Ok && define.Ok);
        Assert.True((await h.CreateAsync("ticket", TicketMap, Values(("approach", "pdca"), ("stage", plan.Returned!["id"])))).Ok);
        var wrong = await h.CreateAsync("ticket", TicketMap, Values(("approach", "pdca"), ("stage", define.Returned!["id"])));
        Assert.False(wrong.Ok);
        Assert.Equal("stage", Assert.Single(wrong.FieldErrors!).Key);
        Assert.Single(await h.ColumnAsync("ticket", "stage"));
    }

    /// <summary>SCRUM-1484: a value list may be a model, whose own columns have other names than those of an old table.</summary>
    [Theory]
    [InlineData("qa-job-state")]
    [InlineData("@module.state")]   // the model named itself, without a list between
    public async Task A_choice_whose_value_list_is_a_model_shows_the_title_of_its_row(string list)
    {
        await using var h = await ModelSqlHarness.StartAsync(("state", """
            { "titleField": "name",
              "fields": [
                { "slug": "code", "type": "text", "maxLength": 20, "title": { "fa": "کد", "en": "Code" } },
                { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
            """), ("job", """
            { "fields": [ { "slug": "state", "type": "choice", "list": "$list", "title": { "fa": "وضعیت", "en": "State" } } ] }
            """.Replace("$list", list, StringComparison.Ordinal)));
        h.List("qa-job-state", "state");
        var planned = await h.CreateAsync("state", new JsonObject { ["code"] = "code", ["name"] = "name" }, Values(("code", "PLANNED"), ("name", "Planned")));
        Assert.True(planned.Ok);
        Assert.True((await h.CreateAsync("job", new JsonObject { ["state"] = "state" }, Values(("state", "PLANNED")))).Ok);
        var request = new GridDataRequest(GridRequest.FromQuery([]), "en", ["Tester"], "tester", new Dictionary<string, string>
        {
            ["model"] = h.Key("job"), ["fields"] = """[{ "name": "state", "hidden": true }]""", ["lookups"] = """[{ "name": "stateTitle", "field": "state", "label": "name" }]""",
            ["as"] = """{ "state": "stateTitle" }""",   // the helper is not sent, the second name that takes its name is
        });
        var (items, _) = await new RecordGridProvider(h.Scopes).QueryAsync(request, CancellationToken.None);
        var row = Assert.IsType<Dictionary<string, object?>>(Assert.Single(items));
        Assert.Equal(["Planned", "Planned"], new[] { "stateTitle", "state" }.Select(name => Convert.ToString(row[name], CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task The_options_grid_with_f_approach_returns_only_that_approachs_stages()
    {
        await using var h = await ModelSqlHarness.StartAsync(("stage", Stage));
        Assert.True((await h.CreateAsync("stage", StageMap, Values(("name", "Plan"), ("approach", "pdca")))).Ok);
        Assert.True((await h.CreateAsync("stage", StageMap, Values(("name", "Define"), ("approach", "dmaic")))).Ok);
        var info = ModelInfo.From(new PublishedDefinition(SlugKinds.Model, h.Key("stage"), "core", 1, h.Own(Stage), "h-stage", """{ "fa": "مرحله", "en": "Stage" }"""))!;
        var parameters = ModelDefaults.OptionsGrid(info, ["approach"])["parameters"]!.AsObject()
            .ToDictionary(p => p.Key, p => p.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : p.Value!.ToJsonString(), StringComparer.Ordinal);
        var request = new GridDataRequest(GridRequest.FromQuery([new KeyValuePair<string, string?>("f.approach", "pdca")]), "en", ["Tester"], "tester", parameters);
        var (items, total) = await new RecordGridProvider(h.Scopes).QueryAsync(request, CancellationToken.None);
        Assert.Equal(1, total);
        var row = Assert.IsType<Dictionary<string, object?>>(Assert.Single(items));
        Assert.Equal("Plan", Convert.ToString(row["label"], CultureInfo.InvariantCulture));
    }
}
