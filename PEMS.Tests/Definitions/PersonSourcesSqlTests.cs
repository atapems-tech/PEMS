using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>SCRUM-1415, heavy: the rows of a source of persons read by the record engine from SQL Server, for a synthetic duty list with groups and a synthetic tree of crews.</summary>
public sealed class PersonSourcesSqlTests
{
    private const string Region = """{ "titleField": "name", "fields": [ { "slug": "name", "type": "text", "maxLength": 40, "title": { "fa": "نام", "en": "Name" } } ] }""";

    private const string Duty = """
        { "titleField": "duty",
          "persons": { "kind": "RegionPerson", "key": "duty", "group": "region", "facts": ["RegionId"], "employee": "person", "priority": "rank", "to": "until", "where": { "is-active": true } },
          "fields": [
            { "slug": "duty", "type": "text", "maxLength": 40, "title": { "fa": "وظیفه", "en": "Duty" } },
            { "slug": "region", "type": "lookup", "target": "@module.region", "title": { "fa": "منطقه", "en": "Region" } },
            { "slug": "person", "type": "number", "title": { "fa": "شخص", "en": "Person" } },
            { "slug": "rank", "type": "number", "title": { "fa": "رتبه", "en": "Rank" } },
            { "slug": "until", "type": "datetime", "title": { "fa": "تا", "en": "Until" } } ] }
        """;

    private const string Crew = """
        { "titleField": "name",
          "persons": { "scope": "Crew", "discipline": "trade" },
          "fields": [
            { "slug": "name", "type": "text", "maxLength": 40, "title": { "fa": "نام", "en": "Name" } },
            { "slug": "trade", "type": "number", "title": { "fa": "رشته", "en": "Trade" } },
            { "slug": "parent", "type": "lookup", "target": "@module.crew", "tree": true, "title": { "fa": "والد", "en": "Parent" } } ] }
        """;

    private static async Task<int> AddAsync(ModelSqlHarness h, string model, params (string Field, string? Value)[] values)
    {
        var made = await h.CreateAsync(model, new JsonObject(values.Select(v => KeyValuePair.Create(v.Field, (JsonNode?)v.Field))), values.ToDictionary(v => v.Field, v => v.Value));
        Assert.True(made.Ok);
        return int.Parse(made.Returned!["id"]!, CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task The_rows_of_a_responsibility_and_the_tree_of_a_scope_are_read()
    {
        await using var h = await ModelSqlHarness.StartAsync(("region", Region), ("duty", Duty), ("crew", Crew));
        var north = await AddAsync(h, "region", ("name", "North"));
        await AddAsync(h, "region", ("name", "South"));
        var first = await AddAsync(h, "duty", ("duty", "review"), ("region", north.ToString(CultureInfo.InvariantCulture)), ("person", "7"), ("rank", "0"), ("until", "2026-03-04T10:00:00"));
        await AddAsync(h, "duty", ("duty", "other"), ("region", north.ToString(CultureInfo.InvariantCulture)), ("person", "8"), ("rank", "1"));
        var top = await AddAsync(h, "crew", ("name", "Top"), ("trade", "1"));
        var middle = await AddAsync(h, "crew", ("name", "Middle"), ("trade", "2"), ("parent", top.ToString(CultureInfo.InvariantCulture)));
        await AddAsync(h, "crew", ("name", "Low"), ("trade", "3"), ("parent", middle.ToString(CultureInfo.InvariantCulture)));

        using var scope = h.Scopes.CreateScope();
        var sources = new PersonSources(scope.ServiceProvider.GetRequiredService<IDefinitionStore>(), new RecordRows(scope.ServiceProvider));
        var source = (await sources.OfKindAsync("RegionPerson", default))!;
        Assert.Equal(new PersonRow(first, 7, null, null, north, 0, null, new DateTime(2026, 3, 4, 10, 0, 0)), Assert.Single(await sources.OfResponsibilityAsync(source, "review", default)));
        Assert.Equal(2, await sources.GroupCountAsync(source, default));
        Assert.Equal(new[] { 2, 3 }, (await sources.InScopeAsync("Crew", [middle], default))!.Select(r => r.Discipline!.Value).Order());   // the chosen crew and the one below it, not the one above
    }
}
