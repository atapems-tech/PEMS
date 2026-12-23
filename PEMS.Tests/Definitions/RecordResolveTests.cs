using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2, Vdr): the optional inputs the vendor document register needed of the record writes. <c>resolve</c> turns a typed text into the id of the entity row it names,
/// <c>note</c> writes why a row was switched off as one more audit row, an action default <c>$field:a|b</c> copies another field of the new row, a gate that names only a permission
/// also gates a create, and the read step answers its own text when no row fits. An action without them is unchanged.
/// </summary>
public sealed class RecordResolveTests
{
    private static JsonObject Obj(string json) => (JsonObject)JsonNode.Parse(json)!;
    private static List<string> Pointers(Action<JsonObject?, List<DefinitionFieldError>> check, string json)
    {
        var errors = new List<DefinitionFieldError>();
        check(Obj(json), errors);
        return errors.Select(e => e.Pointer).ToList();
    }

    private static readonly (string Table, string Key, IReadOnlyDictionary<string, string> Columns) Equipment =
        ("[Equipments]", "[EquipmentId]", new Dictionary<string, string> { ["TagNumber"] = "[TagNumber]", ["ProjectId"] = "[ProjectId]" });

    [Fact]
    public void Resolve_reads_the_row_a_typed_text_names_the_preferred_one_first()
    {
        Assert.Equal("SELECT TOP (1) [EquipmentId] FROM [Equipments] WHERE UPPER([TagNumber]) = UPPER(@p0) ORDER BY [EquipmentId];", RecordResolve.Sql(Equipment, "TagNumber", null));
        Assert.Equal("SELECT TOP (1) [EquipmentId] FROM [Equipments] WHERE UPPER([TagNumber]) = UPPER(@p0) ORDER BY CASE WHEN [ProjectId] = @p1 THEN 0 ELSE 1 END, [EquipmentId];",
            RecordResolve.Sql(Equipment, "TagNumber", "ProjectId"));
        Assert.Null(RecordResolve.Sql(Equipment, "Serial", null));        // an unknown property finds nothing
        Assert.Null(RecordResolve.Sql(Equipment, "TagNumber", "Plant"));
        Assert.Null(RecordResolve.Sql(null, "TagNumber", null));          // an entity that is not mapped
    }

    [Fact]
    public void Resolve_is_checked_when_the_definition_is_saved()
    {
        Assert.Empty(Pointers(RecordResolve.Check, """{ "recordType": "wq.item" }"""));
        Assert.Empty(Pointers(RecordResolve.Check, """{ "resolve": { "equipmentId": { "from": "equipmentTag", "field": "equipment", "by": "TagNumber", "prefer": { "ProjectId": "project" }, "message": { "fa": "ن", "en": "No" } } } }"""));
        Assert.Equal(["/resolve"], Pointers(RecordResolve.Check, """{ "resolve": [] }"""));
        Assert.Equal(["/resolve"], Pointers(RecordResolve.Check, """{ "resolve": { } }"""));
        Assert.Equal(["/resolve/equipmentId"], Pointers(RecordResolve.Check, """{ "resolve": { "equipmentId": { "from": "equipmentTag", "field": "equipment" } } }"""));
        Assert.Equal(["/resolve/equipmentId"], Pointers(RecordResolve.Check, """{ "resolve": { "equipmentId": { "from": "equipmentTag", "field": "equipment", "by": "Tag Number" } } }"""));
        Assert.Equal(["/resolve/equipmentId"], Pointers(RecordResolve.Check, """{ "resolve": { "equipmentId": { "from": "equipmentTag", "field": "equipment", "by": "TagNumber", "sql": "x" } } }"""));
    }

    [Fact]
    public void A_note_is_the_text_of_one_more_audit_row()
    {
        var values = new Dictionary<string, string?> { ["reason"] = "  duplicate of 0144-012  ", ["empty"] = null };
        Assert.Equal("Reason: duplicate of 0144-012", RecordAuditNote.Text("Reason: {reason}", values, 1000));
        Assert.Equal("Reason: dupl", RecordAuditNote.Text("Reason: {reason}", values, 4));
        Assert.Equal("a  b ", RecordAuditNote.Text("a {empty} b {unknown}", values, 10));
        Assert.Empty(Pointers(RecordAuditNote.Check, """{ "note": { "action": "Deactivate", "text": "Reason: {reason}", "max": 1000 } }"""));
        Assert.Empty(Pointers(RecordAuditNote.Check, """{ "recordType": "wq.item" }"""));
        Assert.Equal(["/note"], Pointers(RecordAuditNote.Check, """{ "note": { "text": "Reason: {reason}" } }"""));
        Assert.Equal(["/note"], Pointers(RecordAuditNote.Check, """{ "note": { "action": "Deactivate", "text": "x", "max": 0 } }"""));
        Assert.Equal(["/note"], Pointers(RecordAuditNote.Check, """{ "note": { "action": "Deactivate", "text": "x", "to": "y" } }"""));
    }

    [Fact]
    public void A_default_may_copy_another_field_of_the_new_row()
    {
        Assert.Equal(["document-description", "document-number"], RecordWrites.FieldDefault("$field:document-description|document-number"));
        Assert.Equal(["document-number"], RecordWrites.FieldDefault("$field: document-number "));
        Assert.Null(RecordWrites.FieldDefault("$field:"));
        Assert.Null(RecordWrites.FieldDefault("Planned"));
        Assert.Null(RecordWrites.FieldDefault(null));
    }

    private const string Item = """
        { "fields": [ { "slug": "title", "type": "text", "title": { "fa": "عنوان", "en": "Title" } } ],
          "gates": { "create": { "permission": "Doc.Create" }, "open": { "permission": "Doc.Edit", "where": { "title": "x" } }, "free": { "where": { "title": "x" } } } }
        """;

    [Fact]
    public void A_gate_that_names_only_a_permission_gates_a_create_too()
    {
        RecordType Bound(params string[] permissions)
            => ModelRecords.Parse("wq", "item", Item) with { RowBound = new RowAccessBound(permissions.ToHashSet(StringComparer.Ordinal), new Dictionary<string, AdoptedTable?>()) };
        var none = new Dictionary<string, object?>();
        Assert.Equal("1 = 1", RecordGates.ValuesSql(Bound("Doc.Create"), "create", none, "sara", _ => "@p"));
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound("Doc.Edit"), "create", none, "sara", _ => "@p"));                 // the permission is not held
        Assert.Equal("1 = 0", RecordGates.ValuesSql(ModelRecords.Parse("wq", "item", Item), "create", none, "sara", _ => "@p"));   // not bound to a user: fail closed
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound("Doc.Edit"), "open", none, "sara", _ => "@p"));                   // a gate over a row is no create gate
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound("Doc.Edit"), "free", none, "sara", _ => "@p"));
        Assert.Equal("1 = 0", RecordGates.ValuesSql(Bound("Doc.Create"), "missing", none, "sara", _ => "@p"));
    }

    [Fact]
    public void The_read_step_may_answer_its_own_text_when_no_row_fits()
    {
        var read = new RecordReadAction(null!);
        Assert.Empty(read.ValidateParameters(Obj("""{ "recordType": "wq.link", "match": { "source": "itemId" }, "missing": { "fa": "ن", "en": "None" } }""")));
        // SCRUM-1250 (ERP round 1): without a match it is the text for a posted id that names no row; it is a text in both languages either way
        Assert.Empty(read.ValidateParameters(Obj("""{ "recordType": "wq.link", "missing": { "fa": "ن", "en": "None" } }""")));
        Assert.Contains(read.ValidateParameters(Obj("""{ "recordType": "wq.link", "missing": { "en": "None" } }""")), e => e.Pointer.StartsWith("/missing"));
    }
}
