using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (E10, E11, E13 and the column names of the MOC pilot): the record engine's numbering by a lookup's own id, the search's project filter and list of sub-labels, the operator
/// form of a fixed where (counts with "status is not one of") and a grid's second column names. Synthetic data only.
/// </summary>
public sealed class RecordPilotInputsTests
{
    private const string Change = """
        { "titleField": "title",
          "fields": [
            { "slug": "number", "type": "text", "maxLength": 40, "numbering": "CHG-{field:project.id}-{seq:4}", "title": { "fa": "شماره", "en": "Number" } },
            { "slug": "title", "type": "text", "maxLength": 120, "title": { "fa": "عنوان", "en": "Title" } },
            { "slug": "project", "type": "lookup", "target": "core.project", "targetLabel": "project-name", "title": { "fa": "پروژه", "en": "Project" } },
            { "slug": "risk", "type": "choice", "title": { "fa": "ریسک", "en": "Risk" }, "choices": [ { "slug": "high", "title": { "fa": "بالا", "en": "High" } } ] } ],
          "search": { "fields": ["number", "title"], "label": "number", "subLabel": ["title", "risk"], "project": "project" } }
        """;

    private static RecordModel Type() => ModelRecords.Parse("desk", "change", Change);

    [Fact]
    public void The_model_with_the_new_inputs_is_valid()
    {
        Assert.Empty(new ModelDefinitionKind().Validate(Change, new DefinitionLimits()));
        Assert.Empty(new ModelDefinitionKind().Validate(Change.Replace("{field:project.id}", "{field:project.code}", StringComparison.Ordinal), new DefinitionLimits()));
        // a token reads the row of a lookup, not of any other field
        Assert.Contains(new ModelDefinitionKind().Validate(Change.Replace("{field:project.id}", "{field:title.id}", StringComparison.Ordinal), new DefinitionLimits()),
            e => e.Pointer == "/fields/0/numbering");
    }

    [Fact]
    public async Task The_id_token_is_the_lookups_own_value()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["project"] = 7 };
        var (refusal, tokens) = await RecordWrites.NumberingAsync(services, null!, Type(), null, row, CancellationToken.None);
        Assert.Null(refusal);
        Assert.Equal("7", tokens!["project.id"]);
        Assert.Equal("CHG-7-", RecordNumbering.Prefix("CHG-{field:project.id}-{seq:4}", new DateTime(2026, 12, 17), tokens));

        var empty = new Dictionary<string, object?>(StringComparer.Ordinal) { ["project"] = null };
        await using var known = new ServiceCollection().AddSingleton<IDefinitionStore>(TestSupport.ShippedFiles.Store).AddSingleton<RecordModelRegistry>().BuildServiceProvider();   // the refusal names the field
        Assert.NotNull((await RecordWrites.NumberingAsync(known, null!, Type(), null, empty, CancellationToken.None)).Refusal);
    }

    [Fact]
    public void The_search_takes_a_project_field_and_a_list_of_sub_labels()
    {
        var spec = Type().Search!;
        Assert.Equal(("project", "title"), (spec.Project, spec.SubLabel));
        Assert.Equal(new[] { "title", "risk" }, spec.SubLabels);
        Assert.Equal("/desk/change/{id}", spec.Url);

        var errors = new List<DefinitionFieldError>();
        RecordSearch.Validate(JsonNode.Parse("""{ "fields": ["title"], "subLabel": ["title", "nope"], "project": "title" }"""), Type(), errors);
        Assert.Contains(errors, e => e.Pointer == "/search/subLabel/1");
        Assert.Contains(errors, e => e.Pointer == "/search/project");

        var titles = new Dictionary<string, IReadOnlyDictionary<string, object?>> { ["risk"] = new Dictionary<string, object?> { ["high"] = "High" } };
        Assert.Equal("Pump change — High", RecordSearch.SubLabelText(["title", "risk"], ["Pump change", "high"], titles));
        Assert.Equal("High", RecordSearch.SubLabelText(["title", "risk"], [null, "high"], titles));
    }

    [Fact]
    public void A_where_takes_the_operator_form()
    {
        Assert.True(RecordFilter.IsWhere(JsonNode.Parse("""{ "risk": { "notIn": ["high", "low"] }, "title": null, "number": { "null": false } }""")));
        Assert.True(RecordFilter.IsWhere(JsonNode.Parse("""{ "risk": "high" }"""), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(JsonNode.Parse("{}"), requireEntry: true));
        Assert.False(RecordFilter.IsWhere(JsonNode.Parse("""{ "risk": { "like": "h" } }""")));
        Assert.False(RecordFilter.IsWhere(JsonNode.Parse("""{ "risk": { "notIn": [] } }""")));
        Assert.False(RecordFilter.IsWhere(JsonNode.Parse("""{ "risk": { "in": [["x"]] } }""")));

        var parameters = new List<object?>();
        var filter = new RecordFilter(Type(), parameters);
        filter.Fixed(JsonNode.Parse("""{ "risk": { "notIn": ["high", "low"] }, "number": { "null": false } }""")!.AsObject(), null);
        Assert.Equal(new object?[] { "high", "low" }, parameters);
        Assert.Contains("IS NOT NULL", filter.Condition, StringComparison.Ordinal);
        Assert.Equal(2, filter.Condition.Split(" AND ").Length);

        // a count measure of its own where: the open ones (status is not one of closed, rejected)
        var aggregate = new RecordAggregateProvider(null!);
        JsonObject Counts(string where) => JsonNode.Parse("""{ "model": "desk.change", "measures": [ { "name": "total", "fn": "count" }, { "name": "open", "fn": "count", "where": """ + where + " } ] }")!.AsObject();
        Assert.DoesNotContain(aggregate.ValidateParameters(Counts("""{ "risk": { "notIn": ["high", "low"] } }""")), e => e.Pointer == "/measures/1/where");
        Assert.Contains(aggregate.ValidateParameters(Counts("{}")), e => e.Pointer == "/measures/1/where");
    }

    [Fact]
    public void A_sort_by_a_second_name_of_a_looked_up_label_is_the_order_of_the_field_of_that_name()
    {
        // SCRUM-1250 (wave 2, Help): "as": { "category": "categoryName" } keeps the sort "category" (the field); a second name of a field sorts by that field; an unknown name by none
        string[] fields = ["number", "category", "id"];
        Assert.Equal("category", RecordGridProvider.SortField(fields, "categoryName", "category"));
        Assert.Equal("number", RecordGridProvider.SortField(fields, "number", "changeNumber"));
        Assert.Equal("id", RecordGridProvider.SortField(fields, "id", "changeId"));
        Assert.Null(RecordGridProvider.SortField(fields, "categoryName", "categoryLabel"));
    }

    [Fact]
    public void A_default_sort_names_a_field_of_the_record_a_lookup_of_the_grid_points_to()
    {
        // SCRUM-1250 (wave 2, Help): the list of help articles is ordered by the name of the category (as the reader sees it), then by the order of the article
        var provider = new RecordGridProvider(null!);
        JsonObject P(string sort) => JsonNode.Parse("""{ "model": "desk.change", "fields": ["number", "project"], "sort": """ + sort + " }")!.AsObject();
        Assert.DoesNotContain(provider.ValidateParameters(P("""["project.name", "-number"]""")), e => e.Pointer == "/sort");
        Assert.DoesNotContain(provider.ValidateParameters(P("""["-project.name"]""")), e => e.Pointer == "/sort");
        Assert.Contains(provider.ValidateParameters(P("""["owner.name"]""")), e => e.Pointer == "/sort");     // the lookup is one of the fields
        Assert.Contains(provider.ValidateParameters(P("""["project.a.b"]""")), e => e.Pointer == "/sort");    // one step only
        Assert.Equal(("project", "name"), RecordGridProvider.LabelSort("-project.name"));
        Assert.Null(RecordGridProvider.LabelSort("number"));

        var group = ModelRecords.Parse("wq", "group", """{ "fields": [ { "slug": "name", "type": "text", "twin": "name-fa", "title": { "fa": "ن", "en": "N" } }, { "slug": "name-fa", "type": "text", "title": { "fa": "ن", "en": "N" } } ] }""");
        var item = ModelRecords.Parse("wq", "item", """{ "fields": [ { "slug": "group", "type": "lookup", "target": "wq.group", "title": { "fa": "گ", "en": "G" } } ] }""");
        var en = RecordGridProvider.LabelOrderSql(item, "group", group, "name", "en");
        Assert.StartsWith("(SELECT TOP (1) t.[v] FROM (SELECT ", en, StringComparison.Ordinal);
        Assert.Contains(RecordSql.Column(group, "name") + " AS [v] FROM " + RecordSql.Quoted(group.Key) + ") t WHERE t.[k] = " + RecordSql.Column(item, "group") + ")", en, StringComparison.Ordinal);
        Assert.Contains("COALESCE(NULLIF(" + RecordSql.Column(group, "name-fa") + ", N''), " + RecordSql.Column(group, "name") + ") AS [v]", RecordGridProvider.LabelOrderSql(item, "group", group, "name", "fa"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_grid_names_a_second_column_for_a_field_the_id_or_a_lookup()
    {
        var provider = new RecordGridProvider(null!);
        JsonObject P(string alias) => JsonNode.Parse("""
            { "model": "desk.change", "fields": ["number", "title", "project"], "lookups": [ { "name": "projectName", "field": "project", "label": "project-name" } ], "as":
            """ + alias + " }")!.AsObject();
        Assert.DoesNotContain(provider.ValidateParameters(P("""{ "changeNumber": "number", "changeId": "id", "project": "projectName" }""")), e => e.Pointer == "/as");
        Assert.Contains(provider.ValidateParameters(P("""{ "changeNumber": "risk" }""")), e => e.Pointer == "/as");
        Assert.Contains(provider.ValidateParameters(P("""{ "change-number": "number" }""")), e => e.Pointer == "/as");
        Assert.Contains(provider.ValidateParameters(P("{}")), e => e.Pointer == "/as");
    }
}
