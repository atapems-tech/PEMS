using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;
using Xunit;
using C = PEMS.Web.Definitions.StagedImportClassifier;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (review of wave 2, guideline 15): focused spec tests for the engine inputs <c>addMissing</c> (seed list), <c>ifMade</c> (import link) and <c>transient</c> (import profile); <c>rowKey</c> (adopted
/// side table) is in ModelAdoptionTableTests and <c>numberingScope</c> in ModelNumberingTests. Pure: no database. Synthetic data only.
/// </summary>
public sealed class EngineInputsSpecTests
{
    private static ShippedRow Shipped(string key, params (string Field, string? Value)[] values)
        => new(key, "platform", values.ToDictionary(v => v.Field, v => v.Value, StringComparer.Ordinal));

    private static IReadOnlyDictionary<string, object?> Stored(params (string Field, object? Value)[] values)
        => values.ToDictionary(v => v.Field, v => v.Value, StringComparer.Ordinal);

    [Fact]
    public void addMissing_adds_only_the_shipped_rows_whose_identifying_values_no_stored_row_has()
    {
        string[] identity = ["article", "caption"];
        var stored = new[] { Stored(("article", 7), ("caption", "Overview")), Stored(("article", 8), ("caption", null)) };
        var shipped = new[]
        {
            Shipped("a", ("article", "7"), ("caption", "Overview"), ("note", "x")),   // stored: skipped (a stored number is compared as its text)
            Shipped("b", ("article", "7"), ("caption", "Detail")),                     // another caption: added
            Shipped("c", ("article", "8"), ("caption", null)),                          // stored with an empty value: skipped
            Shipped("d", ("article", "7"), ("caption", "Detail")),                     // the same as b, shipped twice: added once
        };

        Assert.Equal(["b"], RecordReferenceDataApplier.MissingRows(identity, stored, shipped).Select(r => r.Key));
        Assert.Equal(["a", "b", "c"], RecordReferenceDataApplier.MissingRows(identity, [], shipped).Select(r => r.Key));   // nothing stored: the first row of each identity
        Assert.Empty(RecordReferenceDataApplier.MissingRows(identity, stored, []));
    }

    [Fact]
    public void ifMade_lets_a_link_run_only_after_the_named_link_made_its_row_and_only_last_only_for_the_last_block()
    {
        var made = new Dictionary<string, bool> { ["revision"] = true, ["transmittal"] = false };
        static JsonObject Link(string json) => JsonNode.Parse(json)!.AsObject();

        Assert.True(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x" }"""), false, made));                                   // no condition
        Assert.True(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x", "ifMade": "revision" }"""), false, made));              // the named link made its row
        Assert.False(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x", "ifMade": "transmittal" }"""), false, made));          // it found an existing one
        Assert.False(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x", "ifMade": "never-run" }"""), false, made));            // no such link before it counts as not made
        Assert.False(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x", "only": "last" }"""), false, made));
        Assert.True(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x", "only": "last", "ifMade": "revision" }"""), true, made));
        Assert.False(StagedImportCommitAction.LinkApplies(Link("""{ "model": "desk.x", "only": "last", "ifMade": "transmittal" }"""), true, made));   // both must hold
    }

    private static readonly RecordModel Target = ModelRecords.Parse("desk", "doc", """
        { "titleField": "name",
          "fields": [
            { "slug": "name", "type": "text", "maxLength": 100, "title": { "fa": "نام", "en": "Name" } } ] }
        """);

    [Fact]
    public void transient_keeps_the_text_of_a_column_no_field_has_for_the_rules_and_leaves_any_other_unknown_column_out()
    {
        C.SourceRow Row() => new("Sheet1", 2, new Dictionary<string, string?> { ["name"] = "D-1", ["requisition"] = "  mr 12 ", ["scratch"] = "x", ["blank"] = "  " });
        var withTransient = C.Classify(Target, JsonNode.Parse("""{ "transient": ["requisition", "blank"], "normalizers": { "requisition": "trim,upper" } }""")!.AsObject(), [Row()]);
        var values = Assert.Single(withTransient.Rows).Values;
        Assert.Equal("D-1", values["name"]);
        Assert.Equal("MR 12", values["requisition"]);   // kept, and normalised as the profile says
        Assert.False(values.ContainsKey("scratch"));     // not named: dropped
        Assert.False(values.ContainsKey("blank"));       // a blank text is no text

        var without = Assert.Single(C.Classify(Target, JsonNode.Parse("{}")!.AsObject(), [Row()]).Rows);
        Assert.False(without.Values.ContainsKey("requisition"));
    }
}
