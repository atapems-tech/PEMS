using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Application.Grids;
using PEMS.Application.Organization;
using PEMS.Persistence.Context;
using PEMS.Persistence.Identity;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1082: the engine parts the letter pages needed: the period of a report, the thread of a record, who acted to the reader, a part of the audit log, the action on opening, the subordinates.</summary>
public sealed class LetterReadPartsTests
{
    private static readonly DateTime Today = new(2026, 12, 24);

    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Theory]
    [InlineData(null, null, "2026-09-26", "2026-12-24")]                    // the last 90 days, both days counted
    [InlineData("2026-12-01", null, "2026-12-01", "2026-12-24")]
    [InlineData(null, "2026-11-30", "2026-09-02", "2026-11-30")]
    [InlineData("2026-12-10", "2026-12-01", "2026-12-01", "2026-12-10")]    // the wrong order is read the other way round
    [InlineData("2020-01-01", "2026-12-24", "2024-12-24", "2026-12-24")]    // never longer than max
    [InlineData("no date", "", "2026-09-26", "2026-12-24")]
    public void A_report_period_has_defaults_an_order_and_a_longest_length(string? from, string? to, string first, string last)
    {
        var period = RecordDateRange.Period(from, to, 90, 730, Today.AddHours(9));
        Assert.Equal((DateTime.Parse(first, System.Globalization.CultureInfo.InvariantCulture), DateTime.Parse(last, System.Globalization.CultureInfo.InvariantCulture)), period);
    }

    [Fact]
    public void A_period_becomes_its_first_day_and_the_day_after_its_last()
    {
        var where = J("""{ "status": "open", "date": { "range": { "from": "param:from", "to": "param:to", "max": 730 } } }""");
        Assert.True(RecordFilter.IsWhere(where));
        var asked = new Dictionary<string, string?> { ["from"] = "2026-12-01", ["to"] = "2026-12-10" };
        Assert.Equal("""{"status":"open","date":{"gte":"2026-12-01","lt":"2026-12-11"}}""", RecordDateRange.Resolve(where, asked.GetValueOrDefault, Today).ToJsonString());
        Assert.False(RecordFilter.IsWhere(J("""{ "date": { "range": { "from": "2026-12-01", "to": "param:to" } } }""")));      // both days come from the request
        Assert.False(RecordFilter.IsWhere(J("""{ "date": { "range": { "from": "param:from", "to": "param:to", "days": 0 } } }""")));
        Assert.False(RecordFilter.IsWhere(J("""{ "date": { "range": { "from": "param:from", "to": "param:to" }, "ne": null } }""")));
    }

    [Fact]
    public void Every_source_of_the_letter_report_reads_the_same_period()
    {
        var ranges = new[] { ("letter-report-letters", "letter-date"), ("letter-report-asked", "letter-date"), ("letter-report-months-counts", "letter-date"), ("letter-report-disciplines-counts", "letter-date"),
            ("letter-report-referrals", "created-at"), ("letter-report-people-referrals", "created-at"), ("letter-report-people-letters", "letter.letter-date") }
            .Select(s => ShippedDefinitions.Payload("data-source", s.Item1)["parameters"]!["where"]![s.Item2]!.ToJsonString()).Distinct().ToList();
        Assert.Equal("""{"range":{"from":"param:from","to":"param:to","days":90,"max":730}}""", Assert.Single(ranges));
    }

    [Theory]
    [InlineData(5, "me")]
    [InlineData(9, "manager")]
    [InlineData(12, "subordinate")]
    [InlineData(77, null)]
    [InlineData(null, null)]
    public void A_relation_column_says_who_somebody_is_to_the_reader(int? employee, string? expected)
        => Assert.Equal(expected, RecordReadColumns.Relation(employee, 5, [9, 1], new HashSet<int> { 12, 13 }));

    [Fact]
    public void An_audit_source_may_show_the_changes_of_some_columns_only()
    {
        const string summary = "Subject: a -> b | ResponseRequired: False -> True | ResponseDueDate: null -> 12/30/2026";
        Assert.Equal("ResponseRequired: False -> True | ResponseDueDate: null -> 12/30/2026", RecordAuditProvider.Only(summary, ["ResponseRequired", "ResponseDueDate"]));
        Assert.Null(RecordAuditProvider.Only("Subject: a -> b", ["ResponseRequired"]));
        Assert.Null(RecordAuditProvider.Only(null, ["ResponseRequired"]));
        var provider = new RecordAuditProvider(null!);
        Assert.Empty(provider.ValidateParameters(J("""{ "model": "correspondence.letter", "fields": ["ResponseRequired"], "gate": "audit" }""")));
        Assert.Equal(["/fields", "/gate"], provider.ValidateParameters(J("""{ "model": "correspondence.letter", "fields": [], "gate": 5 }""")).Select(e => e.Pointer).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_thread_is_every_answer_below_the_first_row_and_a_loop_ends_the_walk()
    {
        // 1 <- 2 <- 3, 1 <- 4; 8 and 9 answer each other
        var parentOf = new Dictionary<int, int?> { [1] = null, [2] = 1, [3] = 2, [4] = 1, [5] = null, [8] = 9, [9] = 8 };
        var threads = await RecordThreads.WalkAsync([3, 5, 8],
            ids => Task.FromResult<IReadOnlyDictionary<int, int?>>(ids.Where(parentOf.ContainsKey).ToDictionary(i => i, i => parentOf[i])),
            ids => Task.FromResult<IReadOnlyList<(int, int)>>(parentOf.Where(p => p.Value is { } parent && ids.Contains(parent)).Select(p => (p.Key, p.Value!.Value)).ToList()));
        Assert.Equal([1, 2, 3, 4], threads[3].Order());
        Assert.Equal([5], threads[5]);
        Assert.Equal([8, 9], threads[8].Order());
    }

    [Fact]
    public async Task A_long_thread_is_read_from_its_first_row_to_its_last()
    {
        Task<IReadOnlyDictionary<int, int?>> Parents(IReadOnlyCollection<int> ids)
            => Task.FromResult<IReadOnlyDictionary<int, int?>>(ids.ToDictionary(i => i, i => i > 1 ? i - 1 : (int?)null));
        var all = Enumerable.Range(1, 40);

        var threads = await RecordThreads.WalkAsync([40], Parents,
            ids => Task.FromResult<IReadOnlyList<(int, int)>>(ids.Where(i => i < 40).Select(i => (i + 1, i)).ToList()));

        Assert.Equal(all, threads[40].Order());
        Assert.Equal(all, (await RecordThreads.UpAsync(40, Parents)).Order());
    }

    [Fact]
    public void The_action_on_opening_runs_for_one_row_only()
    {
        static object Row(int id) => new Dictionary<string, object?> { ["id"] = id };
        Assert.Equal("7", OpenedAction.IdOf([Row(7)]));
        Assert.Null(OpenedAction.IdOf([Row(7), Row(8)]));
        Assert.Null(OpenedAction.IdOf([]));
        Assert.Null(OpenedAction.IdOf([new Dictionary<string, object?> { ["name"] = "x" }]));
    }

    [Fact]
    public void Reading_the_notifications_of_a_record_names_the_kind_of_record()
    {
        var action = new NotificationReadAction(null!);
        Assert.Empty(action.ValidateParameters(J("""{ "relatedType": "Letter" }""")));
        Assert.Equal(["/other", "/relatedType"], action.ValidateParameters(J("""{ "other": 1 }""")).Select(e => e.Pointer).Order(StringComparer.Ordinal));
    }

    private static RecordModel Model(string key, string fields) => ModelRecords.Parse(key.Split('.')[0], key.Split('.')[1], $$"""{ "fields": [ {{fields}} ] }""");

    [Fact]
    public void A_list_text_names_a_field_of_the_model_row_a_lookup_points_to()
    {
        var tag = Model("shop.tag", """{ "slug": "name", "type": "text", "maxLength": 40, "title": { "fa": "نام", "en": "Name" } }""");
        var link = Model("shop.order-tag", """{ "slug": "tag", "type": "lookup", "target": "shop.tag", "targetLabel": "name", "title": { "fa": "برچسب", "en": "Tag" } }""");
        var models = new Dictionary<string, RecordModel> { [tag.Key] = tag };
        Assert.Equal(["name"], RecordListTexts.Models(link, "{tag.name} {tag}")["shop.tag"]);
        Assert.Null(RecordListTexts.Unknown(link, "{tag.name}", models));
        Assert.Equal("{tag.colour}", RecordListTexts.Unknown(link, "{tag.colour}", models));
        Assert.Equal("{tag.name}", RecordListTexts.Unknown(link, "{tag.name}"));      // a model the reader may not read gives nothing
        Assert.Contains("SELECT TOP (1)", RecordListTexts.Sql(link, "{tag.name}", _ => "@p0", models), StringComparison.Ordinal);
        Assert.DoesNotContain("SELECT TOP (1)", RecordListTexts.Sql(link, "{tag.name}", _ => "@p0"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pdf_knows_the_organisation_that_runs_the_installation()
    {
        static JsonObject Row(params (string Key, string Value)[] settings) => (JsonObject)Assert.Single(FileDatasets.SiteRow(
            new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, (string?)s.Value))).Build()))!;
        var plain = Row();
        Assert.Equal(("PEMS", ""), ((string?)plain["name"], (string?)plain["contact"]));
        var set = Row(("Letterhead:CompanyName", "Acme Oil"), ("Letterhead:Phone", "021"), ("Letterhead:Website", "acme.test"));
        Assert.Equal(("Acme Oil", "021  acme.test"), ((string?)set["name"], (string?)set["contact"]));
    }

    [Fact]
    public void The_letter_pdf_and_exports_read_the_sources_of_the_letter_model()
    {
        var pdf = ShippedDefinitions.Payload("data-source", "letter-pdf")["parameters"]!;
        Assert.Equal("letter-print", (string?)pdf["datasets"]!["letter"]!["source"]);
        Assert.True((bool)pdf["datasets"]!["letter"]!["required"]!);           // a letter the reader may not see gives no file
        foreach (var format in new[] { "xlsx", "csv" })
        {
            var export = ShippedDefinitions.Payload("action", "letter-export-" + format)["parameters"]!;
            Assert.Equal(("letter-list", format), ((string?)export["dataSource"], (string?)export["format"]));
            Assert.Null(export["maxRows"]);   // SCRUM-1384: every letter the filter finds
            Assert.Equal(16, export["columns"]!.AsArray().Count);
        }
    }

    private sealed class Chart : IOrganizationSubordinateResolver
    {
        public Task<IReadOnlyList<SubordinateInfo>> GetSubordinatesAsync(int employeeId, bool includeIndirect = true, DateTime? asOf = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SubordinateInfo>>(employeeId == 5 ? [new(12, "Sara Ahmadi", "Engineer", 1), new(13, "Ali Karimi", null, 2)] : []);

        public Task<OrgRelations> GetRelationsAsync(int employeeId, DateTime? asOf = null, CancellationToken ct = default) => Task.FromResult(OrgRelations.Empty);
    }

    [Fact]
    public async Task The_subordinates_are_those_of_the_reader()
    {
        const string name = nameof(The_subordinates_are_those_of_the_reader);
        using (var db = PemsDbContextFactory.CreateInMemory(name))
        {
            db.Users.AddRange(new ApplicationUser { Id = 1, UserName = "boss", FullName = "Boss", EmployeeId = 5 }, new ApplicationUser { Id = 2, UserName = "guest", FullName = "Guest" });
            db.SaveChanges();
        }
        var services = new ServiceCollection();
        services.AddScoped<PEMSDbContext>(_ => PemsDbContextFactory.CreateInMemory(name));
        services.AddScoped<IOrganizationSubordinateResolver, Chart>();
        await using var root = services.BuildServiceProvider();
        var provider = new OrganizationSubordinatesProvider(root.GetRequiredService<IServiceScopeFactory>());
        async Task<List<Dictionary<string, object?>>> Below(string user)
            => (await provider.QueryAsync(new GridDataRequest(new GridRequest(1, 50, [], [], null), "en", [], user, new Dictionary<string, string?>()), default)).Items.Cast<Dictionary<string, object?>>().ToList();
        Assert.Equal([(12, 1), (13, 2)], (await Below("boss")).Select(r => ((int)r["id"]!, (int)r["depth"]!)));
        Assert.Empty(await Below("guest"));
        Assert.Single(provider.ValidateParameters(J("""{ "of": 5 }""")));
    }
}
