using System.Text.Json.Nodes;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using static PEMS.Tests.TestSupport.ShippedRows;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1090: the engine parts that work on the rows of a source inside an action (rows.read, record.create-rows, text.generate, the band of entity.read) and the pipeline stages that make a
/// series (ancestors, simulate, a join with many, union). Pure: no database, synthetic rows only.
/// </summary>
public sealed class RowStepsTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0);

    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static List<Dictionary<string, object?>> Run(string stages, List<Dictionary<string, object?>> rows, params (int At, List<Dictionary<string, object?>> Rows)[] joined)
        => RowsPipelineStages.Run((JsonArray)JsonNode.Parse(stages)!, rows, joined.ToDictionary(j => j.At, j => j.Rows), new Dictionary<string, object?>(), Now);

    private static List<Dictionary<string, object?>> Lines(string? text, int limit, string more = "")
        => RowsOfLines.Read(Obj($$"""{ "of": "t", "limit": {{limit}} {{more}} }"""), new Dictionary<string, string?> { ["t"] = text });

    [Fact]
    public void The_cells_of_a_line_are_the_columns_of_its_row()
    {
        var rows = Lines("Ann | Vendor\r\n | \nBob|Client|yes|more", 5, """, "separator": "|", "cells": ["name", "kind", "answer"]""");

        Assert.Equal([("Ann", "Vendor", "", 1), ("Bob", "Client", "yes", 2)], rows.Select(r => ((string)r["name"]!, (string)r["kind"]!, (string)r["answer"]!, (int)r["index"]!)));   // the empty line is left out
    }

    [Theory]
    [InlineData("""{ "lines": { "of": "t", "separator": "|", "cells": ["name"] } }""", true)]
    [InlineData("""{ "lines": { "of": "t", "cells": ["name"] } }""", false)]                        // cells need their separator
    [InlineData("""{ "lines": { "of": "t", "separator": "|", "cells": ["name", "name"] } }""", false)]
    [InlineData("""{ "lines": { "of": "t", "separator": "|", "cells": ["index"] } }""", false)]
    [InlineData("""{ "lines": { "of": "t" }, "source": "top-items" }""", false)]                    // one of the two
    public void Reading_rows_takes_lines_in_place_of_a_source(string parameters, bool fits)
        => Assert.Equal(fits, new RowsReadStep(null!).ValidateParameters(Obj(parameters)).Count == 0);

    [Fact]
    public void Reading_rows_gives_their_number_a_value_of_the_first_and_one_text()
    {
        var parameters = Obj("""{ "source": "top-items", "first": { "best": "name" }, "texts": { "line": { "row": "{name}={count}", "separator": " | " } } }""");

        var returned = RowsReadStep.Returned(parameters, [Row(("name", "A"), ("count", 3)), Row(("name", "B"), ("count", 1))]);
        Assert.Equal("2", returned["count"]);
        Assert.Equal("A", returned["best"]);
        Assert.Equal("A=3 | B=1", returned["line"]);

        var none = RowsReadStep.Returned(parameters, []);
        Assert.Equal("0", none["count"]);
        Assert.Null(none["best"]);
    }

    [Theory]
    [InlineData("fa", "A: 3 مورد، B: 1 مورد")]
    [InlineData("en-US", "A: 3 items, B: 1 items")]
    public void A_text_of_the_rows_may_stand_in_both_languages(string culture, string expected)
    {
        var parameters = Obj("""
            { "source": "top-items", "texts": { "line": { "row": { "fa": "{name}: {count} مورد", "en": "{name}: {count} items" }, "separator": { "fa": "، ", "en": ", " } } } }
            """);
        Assert.Empty(new RowsReadStep(null!).ValidateParameters(parameters));
        Assert.Equal(expected, RowsReadStep.Returned(parameters, [Row(("name", "A"), ("count", 3)), Row(("name", "B"), ("count", 1))], culture: culture)["line"]);
        parameters["texts"]!["line"]!["row"] = Obj("""{ "fa": "{name}" }""");
        Assert.NotEmpty(new RowsReadStep(null!).ValidateParameters(parameters));   // one language alone is no text
    }

    [Fact]
    public void The_check_of_reading_rows_names_a_wrong_input()
    {
        var step = new RowsReadStep(null!);

        Assert.Empty(step.ValidateParameters(Obj("""{ "source": "top-items", "args": { "id": "param:id?" }, "first": { "best": "name" } }""")));
        Assert.NotEmpty(step.ValidateParameters(Obj("""{ "first": { "best": "name" } }""")));
        Assert.NotEmpty(step.ValidateParameters(Obj("""{ "source": "top-items", "args": { "id": "row.id" } }""")));
        Assert.NotEmpty(step.ValidateParameters(Obj("""{ "source": "top-items", "first": { "count": "name" } }""")));   // count is the number of rows
    }

    [Fact]
    public void A_text_gives_a_row_for_each_line_that_is_not_blank()
    {
        var lines = Lines("one\n\n  two \r\nthree\nfour", 3);

        Assert.Equal(["one", "two", "three"], lines.Select(l => l["text"]));
        Assert.Equal([1, 2, 3], lines.Select(l => l["index"]));
        Assert.Empty(Lines(null, 3));
    }

    [Fact]
    public void A_record_is_made_for_each_row_the_condition_holds_for()
    {
        var type = ModelRecords.Parse("reliability", "ai-insight", ShippedDefinitions.Payload("model", "reliability.ai-insight"));
        var parameters = Obj("""{ "where": "row.index < 3", "values": { "suggestion": "row.text", "facts": "values.facts", "status": "'Draft'" } }""");

        var (records, problem) = RecordCreateRowsAction.Records(type, parameters, Lines("one\ntwo\nthree", 5), new Dictionary<string, string?> { ["facts"] = "f" }, "sara", Now);

        Assert.Null(problem);
        Assert.Equal(["one", "two"], records!.Select(r => r["suggestion"]));
        Assert.All(records!, r => Assert.Equal("f", r["facts"]));
        Assert.NotNull(RecordCreateRowsAction.Records(type, Obj("""{ "values": { "no-such-field": "row.text" } }"""), Lines("one", 5), new Dictionary<string, string?>(), "sara", Now).Problem);
    }

    [Fact]
    public void The_wording_for_the_engine_takes_the_values_of_the_step()
    {
        Assert.Equal("Look at A, .", AiTextStep.Prompt("Look at {facts}, {missing}.", new Dictionary<string, string?> { ["facts"] = "A" }));
        Assert.Empty(new AiTextStep(null!).ValidateParameters(Obj("""{ "part": "grounded-answer", "prompt": "{facts}", "temperature": 0.1 }""")));
        Assert.NotEmpty(new AiTextStep(null!).ValidateParameters(Obj("""{ "part": "grounded-answer", "prompt": "{facts}", "temperature": 3 }""")));
    }

    [Fact]
    public void A_reading_takes_the_limit_whose_range_holds_its_value_the_worst_status_first()
    {
        var step = ((JsonArray)ShippedDefinitions.Payload("action", "reliability-cm-reading-record")["parameters"]!["steps"]!).OfType<JsonObject>().Single(s => (string?)s["as"] == "l");
        var limit = (JsonObject)step["parameters"]!;
        Assert.Equal(("record.read", "maintenance.evaluation-limit"), ((string?)step["handler"], (string?)limit["recordType"]));
        Assert.True((bool)limit["optional"]!);   // no limit holds the value: the reading is not evaluated
        Assert.True(RecordWhere.IsWhere(limit["where"], requireEntry: true));
        // each side is open, or strictly inside, or on the border when the border counts
        string Side(string side, string strict, string border) => $$$"""{ "$or": [ { "{{{side}}}-value": null }, { "{{{side}}}-value": { "{{{strict}}}": "param:value" } }, { "{{{side}}}-inclusive": true, "{{{side}}}-value": { "{{{border}}}": "param:value" } } ] }""";
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($"[{Side("low", "lt", "lte")}, {Side("high", "gt", "gte")}]"), limit["where"]!["$all"]));
        var order = (string)limit["orderExpr"]!;
        Assert.True(new[] { "Critical", "Alarm", "Warning", "Normal" }.Select(s => order.IndexOf(s, StringComparison.Ordinal)).ToArray() is [> 0, var alarm, var warning, var normal] && alarm < warning && warning < normal);
    }

    [Fact]
    public void Ancestors_give_each_row_with_every_row_above_it_and_stop_at_a_circle()
    {
        var rows = Run("""[ { "ancestors": { "id": "id", "parent": "parent", "as": "over", "level": "level" } }, { "sort": ["id", "level"] } ]""",
            [Row(("id", 1), ("parent", null)), Row(("id", 2), ("parent", 1)), Row(("id", 3), ("parent", 2)), Row(("id", 8), ("parent", 9)), Row(("id", 9), ("parent", 8))]);

        Assert.Equal(["3", "2", "1"], rows.Where(r => Convert.ToInt32(r["id"]) == 3).Select(r => Convert.ToString(r["over"])));
        Assert.Equal(2, rows.Count(r => Convert.ToInt32(r["id"]) == 8));
    }

    [Fact]
    public void A_join_with_many_gives_a_row_for_each_match_and_drops_a_row_without_one()
    {
        var rows = Run("""[ { "join": { "source": "parts", "many": true, "match": { "id": "of" }, "columns": { "part": "name" } } } ]""",
            [Row(("id", 1)), Row(("id", 2))], (0, [Row(("of", 1), ("name", "a")), Row(("of", 1), ("name", "b"))]));

        Assert.Equal(["a", "b"], rows.Select(r => r["part"]));
    }

    [Fact]
    public void A_union_adds_the_rows_of_another_source_under_the_names_of_this_one()
    {
        var rows = Run("""[ { "union": { "source": "others", "columns": { "id": "key", "kind": "sort" } } } ]""", [Row(("id", 1), ("kind", "x"))], (0, [Row(("key", 7), ("sort", "y"), ("more", 1))]));

        Assert.Equal([1, 7], rows.Select(r => r["id"]));
        Assert.False(rows[1].ContainsKey("more"));
    }

    [Fact]
    public void A_simulated_unit_is_the_same_for_the_same_seed_and_empty_without_its_inputs()
    {
        const string stages = """[ { "simulate": { "shape": "s", "scale": "c", "repairMean": "r", "horizon": "h", "runs": "n", "seed": "seed", "columns": { "up": "availability", "stops": "stops" } } } ]""";
        Dictionary<string, object?> Unit(object? shape, int seed) => Row(("s", shape), ("c", 100d), ("r", 10d), ("h", 10000d), ("n", 300), ("seed", seed));

        var rows = Run(stages, [Unit(2d, 5), Unit(2d, 5), Unit(null, 5)]);

        Assert.Equal(rows[0]["up"], rows[1]["up"]);
        Assert.InRange(Convert.ToDouble(rows[0]["up"]), 85, 95);   // about 88.6 h of work for 10 h of repair
        Assert.InRange(Convert.ToDouble(rows[0]["stops"]), 90, 115);
        Assert.Null(rows[2]["up"]);
        var many = Unit(2d, 5);
        many["n"] = RowsPipelineSeries.MaxRuns + 1;
        Assert.Throws<PEMS.Application.Grids.GridQueryException>(() => Run(stages, [many]));   // SCRUM-1384: refused, never fewer runs than asked
    }
}
