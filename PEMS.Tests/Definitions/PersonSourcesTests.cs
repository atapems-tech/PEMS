using System.Text.Json.Nodes;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1415: the models that are a source of responsible persons (<c>storage.persons</c>). The persons, their order, the states and the texts of the shipped sources are the ones the resolver
/// had in C# before; the other rules of the resolution are in EnterpriseActorResolverTests. No database server.
/// </summary>
public sealed class PersonSourcesTests
{
    private const string Key = "GroupReview";

    /// <summary>Employees 1 to 9 (1 asks), position 50 "Reviewer" held by 5, and one responsibility of the given kind.</summary>
    private static async Task<(EnterpriseActorResolver Resolver, FakeRecordRows Rows)> SetUpAsync(string kind, string strategy = ActorSelectionStrategies.Queue)
    {
        var db = PemsDbContextFactory.CreateInMemory("ps_" + Guid.NewGuid().ToString("N"));
        foreach (var id in Enumerable.Range(1, 9))
            db.Employees.Add(new Employee { EmployeeId = id, FirstName = "E" + id, LastName = "T", DepartmentId = 1, DisciplineId = 1, IsActive = true });
        db.Positions.Add(new Position { PositionId = 50, Title = "Reviewer", IsActive = true });
        db.EmployeeAssignments.Add(new EmployeeAssignment { PositionId = 50, EmployeeId = 5, IsActive = true, StartDate = DateTime.Now.AddYears(-1) });
        db.WorkflowActorResponsibilities.Add(new WorkflowActorResponsibility { ResponsibilityKey = Key, DisplayName = Key, Kind = kind, SelectionStrategy = strategy });
        await db.SaveChangesAsync();
        var rows = new FakeRecordRows();
        return (new EnterpriseActorResolver(db, new FakePermissionService { AllowAll = false }, ShippedPersons.Over(rows)), rows);
    }

    private static void Responsible(FakeRecordRows rows, int id, int group, int? employee = null, int? position = null, int priority = 1, DateTime? from = null, bool active = true)
        => rows.Add(ShippedPersons.Commodity, id, ("responsibility-key", Key), ("commodity-group", group), ("employee", employee), ("position", position), ("priority", priority),
            ("valid-from", from), ("valid-to", null), ("is-active", active));

    private static Task<ActorResolutionResult> ResolveAsync(EnterpriseActorResolver resolver, string? first, string? second)
        => resolver.ResolveAsync(new ActorResolutionRequest(Key, 1, new Dictionary<string, string?> { ["CommodityGroup1Id"] = first, ["CommodityGroup2Id"] = second }));

    [Fact]
    public async Task The_first_group_decides_and_the_second_only_when_the_first_has_nobody()
    {
        var (resolver, rows) = await SetUpAsync("CommodityPosition", ActorSelectionStrategies.SingleActor);
        Responsible(rows, 1, group: 10, employee: 2, priority: 2);
        Responsible(rows, 2, group: 10, position: 50, priority: 1);
        Responsible(rows, 3, group: 20, employee: 3);
        Responsible(rows, 4, group: 30, employee: 4, from: DateTime.Now.AddDays(5));   // not valid yet

        var both = await ResolveAsync(resolver, "10", "20");
        Assert.Equal(new[] { (2, "CommodityOverride"), (5, "Commodity:Position:Reviewer") }, both.Candidates.Select(c => (c.EmployeeId, c.Reason)));
        Assert.Equal([5], both.SelectedEmployeeIds);   // the smallest priority, not the smallest id
        Assert.Equal(new[] { (3, "WRONG_COMMODITY_SCOPE", "Responsible for another commodity group (20)."), (4, "WRONG_COMMODITY_SCOPE", "Responsible for another commodity group (30).") },
            both.Excluded.Select(e => (e.EmployeeId, e.Code, e.Detail)));

        Assert.Equal([3], (await ResolveAsync(resolver, "30", "20")).SelectedEmployeeIds);
        Assert.Equal([3], (await ResolveAsync(resolver, null, "20")).SelectedEmployeeIds);
    }

    [Fact]
    public async Task The_states_and_texts_of_the_shipped_sources_are_the_ones_from_before()
    {
        var (resolver, rows) = await SetUpAsync("CommodityPosition");
        async Task<(string, string?)> StateAsync(string? group) { var r = await ResolveAsync(resolver, group, null); return (r.State, r.Detail); }
        async Task<(string, string, string)[]> FindingsAsync(EnterpriseActorResolver of) => (await of.GetDataQualityAsync()).Select(f => (f.Severity, f.Code, f.Message)).ToArray();

        Assert.Equal(("NO_ELIGIBLE_ACTOR", "The business object has no commodity group; commodity responsibility cannot be resolved."), await StateAsync(null));
        Assert.Equal(("NO_CONFIGURATION", "No commodity responsibility mapping exists."), await StateAsync("10"));
        Assert.Equal(new[] { ("P1", "COMMODITY_WITHOUT_RESPONSIBLE", "No commodity group has a responsible position/employee.") }, await FindingsAsync(resolver));

        foreach (var (group, active) in new[] { (10, true), (20, true), (30, true), (40, false) }) rows.Add(ShippedPersons.CommodityGroup, group, ("is-active", active));
        Responsible(rows, 1, group: 10, employee: 2);
        Responsible(rows, 2, group: 20, employee: 3, active: false);
        Assert.Equal(("WRONG_COMMODITY_SCOPE", "No active mapping covers this commodity group."), await StateAsync("20"));
        Assert.Equal(new[] { ("P2", "COMMODITY_PARTIALLY_MAPPED", "2 of 3 commodity groups have no responsible mapping.") }, await FindingsAsync(resolver));

        var (pool, people) = await SetUpAsync("AssignmentPool");
        var empty = await ResolveAsync(pool, null, null);
        Assert.Equal(("NO_CONFIGURATION", "The assignment pool is empty."), (empty.State, empty.Detail));
        Assert.Equal(new[] { ("P1", "POOL_EMPTY", "The assignment pool is empty.") }, await FindingsAsync(pool));
        people.Add(ShippedPersons.Pool, 1, ("step-key", Key), ("employee", 2), ("is-active", true));
        Assert.Equal("AssignmentPool", Assert.Single((await ResolveAsync(pool, null, null)).Candidates).Reason);
        Assert.Equal(new[] { ("P2", "POOL_SINGLE_PERSON", "Only one person is in the pool; separation of duties blocks them from their own requests.") }, await FindingsAsync(pool));
    }

    [Theory]
    [InlineData("part-catalogue.approver", new[] { "none", "empty", "few" })]
    [InlineData("part-catalogue.commodity-responsible", new[] { "none", "noGroup", "notCovered", "other", "empty", "few" })]
    public void A_sentence_of_a_source_is_in_the_language_of_the_reader_and_a_code_is_not(string model, string[] sentences)
    {
        var source = PersonSource.Parse(model, ShippedDefinitions.Payload("model", model))!;
        Assert.All(sentences, s => Assert.NotEqual(source.Words[s].En, source.Words[s].Fa));
        Assert.All(source.Words.Where(w => !sentences.Contains(w.Key)), w => Assert.Equal(w.Value.En, w.Value.Fa));
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new("fa-IR");
            Assert.Equal(source.Words["few"].Fa, source.Word("few"));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public async Task A_kind_or_a_scope_no_model_names_finds_nobody()
    {
        var (resolver, _) = await SetUpAsync("Horoscope");
        var unknown = await ResolveAsync(resolver, "10", null);
        Assert.Equal((ActorResolutionStates.NoConfiguration, "Unknown responsibility kind."), (unknown.State, unknown.Detail));
        Assert.Null(await ShippedPersons.Over().InScopeAsync("Horoscope", [1], default));
    }

    [Fact]
    public void Every_kind_and_scope_has_one_source_and_its_fields_have_a_column()
    {
        var sources = ShippedDefinitions.All("model").Select(d => PersonSource.Parse(d.Key, ShippedDefinitions.Payload("model", d.Key))).OfType<PersonSource>().ToList();
        Assert.Equal(new[] { "AssignmentPool", "CommodityPosition", "MaintenanceGroup", "Team" }, sources.Select(s => (s.Kind ?? s.Scope)!).Order(StringComparer.Ordinal));
        foreach (var source in sources)
        {
            Assert.Empty(new ModelDefinitionKind().Validate(ShippedDefinitions.Payload("model", source.Model).ToJsonString(), new DefinitionLimits()));
            var type = ShippedModels.Bound(source.Model);
            foreach (var field in source.Fields.Values) Assert.Contains("[", RecordSql.Column(type, field));
        }
        Assert.Equal("part-catalogue.commodity-group", sources.Single(s => s.Grouped && s.Kind is not null).GroupModel);
        Assert.Equal("parent-group", sources.Single(s => s.Scope == "MaintenanceGroup").Tree);
    }

    [Theory]
    [InlineData("""{ "kind": "A", "scope": "B", "employee": "person" }""", "/persons/kind")]
    [InlineData("""{ "employee": "person" }""", "/persons/kind")]
    [InlineData("""{ "scope": "B", "group": "region" }""", "/persons/employee")]
    [InlineData("""{ "scope": "B", "employee": "nobody" }""", "/persons/employee")]
    [InlineData("""{ "scope": "B", "employee": "person", "where": { "nothing": 1 } }""", "/persons/where")]
    [InlineData("""{ "scope": "B", "employee": "person", "team": "x" }""", "/persons/team")]
    [InlineData("""{ "kind": "A", "employee": "person", "words": { "none": "-" } }""", "/persons/key")]
    [InlineData("""{ "kind": "A", "key": "duty", "employee": "person", "group": "region", "words": {} }""", "/persons/facts")]
    [InlineData("""{ "kind": "A", "key": "duty", "employee": "person", "words": { "nun": "-" } }""", "/persons/words/nun")]
    [InlineData("""{ "kind": "A", "key": "duty", "employee": "person", "words": {} }""", "/persons/words/none")]
    public void A_source_that_cannot_work_is_refused_when_it_is_saved(string persons, string pointer)
    {
        var root = JsonNode.Parse("""
            { "fields": [
                { "slug": "duty", "type": "text", "maxLength": 40, "title": { "fa": "وظیفه", "en": "Duty" } },
                { "slug": "region", "type": "lookup", "target": "shop.region", "title": { "fa": "منطقه", "en": "Region" } },
                { "slug": "person", "type": "number", "title": { "fa": "شخص", "en": "Person" } } ] }
            """)!.AsObject();
        root["persons"] = JsonNode.Parse(persons);
        Assert.Contains(new ModelDefinitionKind().Validate(root.ToJsonString(), new DefinitionLimits()), e => e.Pointer == pointer);
    }
}
