using System.Globalization;
using System.Text.RegularExpressions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250: the audit rows of the record engine (<see cref="RecordAudit"/>) read as the rows of the EF audit do: the entity and property names of an adopted table, "Prop: old -> new", no secret and
/// no restricted value; and the stamps of an adopted table are local time. Pure parts only, synthetic data.
/// </summary>
public sealed class RecordAuditTests
{
    private const string Kpi = """
        { "adopt": { "entity": "KpiTarget",
                     "columns": { "key": "KpiKey", "target": "TargetValue", "state": { "column": "State", "values": { "under-review": "UnderReview", "draft": "Draft" } },
                                  "related": { "id": "RelatedId", "type": "RelatedType", "types": { "desk.one": "One", "desk.two": "Two" } } },
                     "system": { "is-active": "IsActive", "created-at": "CreatedDate", "created-by": "CreatedBy", "updated-at": "ModifiedDate", "updated-by": "ModifiedBy" }, "write": true },
          "fields": [
            { "slug": "key", "type": "text", "maxLength": 60, "title": { "fa": "کلید", "en": "Key" } },
            { "slug": "target", "type": "decimal", "precision": 18, "scale": 4, "title": { "fa": "هدف", "en": "Target" } },
            { "slug": "state", "type": "status", "title": { "fa": "وضعیت", "en": "State" } },
            { "slug": "related", "type": "reference", "targets": [ "desk.one", "desk.two" ], "title": { "fa": "مرتبط", "en": "Related" } } ] }
        """;

    private const string Note = """
        { "fields": [
            { "slug": "subject", "type": "text", "maxLength": 200, "title": { "fa": "موضوع", "en": "Subject" } },
            { "slug": "score", "type": "decimal", "read": [ "Reviewer" ], "title": { "fa": "امتیاز", "en": "Score" } },
            { "slug": "payload-json", "type": "text", "maxLength": 200, "title": { "fa": "داده", "en": "Payload" } } ] }
        """;

    private static RecordType Adopted(string slug)
    {
        var type = ModelRecords.Parse("auditqa", slug, Kpi);
        ModelAdoptions.Set(type.Key, new AdoptedTable("[dbo].[KpiTargets]", new Dictionary<string, string>
        {
            ["id"] = "[KpiTargetId]", ["key"] = "[KpiKey]", ["target"] = "[TargetValue]", ["state"] = "(CASE [State] WHEN N'UnderReview' THEN N'under-review' ELSE [State] END)", ["related"] = "(N'x')",
            ["is-active"] = "[IsActive]", ["created-at"] = "[CreatedDate]", ["created-by"] = "[CreatedBy]", ["updated-at"] = "[ModifiedDate]", ["updated-by"] = "[ModifiedBy]",
        })
        {
            Values = new Dictionary<string, AdoptedValues> { ["state"] = new("[State]", new Dictionary<string, string> { ["under-review"] = "UnderReview", ["draft"] = "Draft" }) },
            References = new Dictionary<string, AdoptedReference> { ["related"] = new("[RelatedId]", "[RelatedType]", new Dictionary<string, string> { ["desk.one"] = "One", ["desk.two"] = "Two" }) },
        });
        return type;
    }

    private static Dictionary<string, object?> Changes(params (string Name, object? Value)[] changes) => changes.ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal);

    [Fact]
    public void The_entity_of_the_log_is_the_adopted_entity_or_the_model_key()
    {
        Assert.Equal("KpiTarget", RecordAudit.EntityOf(Adopted("entity")));
        Assert.Equal("desk.note", RecordAudit.EntityOf(ModelRecords.Parse("desk", "note", Note)));
    }

    [Fact]
    public void An_adopted_table_is_logged_by_its_properties_and_stored_values_with_its_stamps()
    {
        var columns = RecordAudit.Columns(Adopted("columns"), Changes(("id", 7), ("target", 15m), ("state", "under-review"), ("related", "desk.two/9")));
        Assert.Equal(["TargetValue", "State", "RelatedId", "RelatedType", "ModifiedDate", "ModifiedBy"], columns.Select(c => c.Name));
        Assert.Equal(["[TargetValue]", "[State]", "[RelatedId]", "[RelatedType]", "[ModifiedDate]", "[ModifiedBy]"], columns.Select(c => c.Column));   // the raw columns, never the reading expression
        Assert.Equal(new object?[] { 15m, "UnderReview", 9, "Two" }, columns.Take(4).Select(c => c.Given));
        Assert.DoesNotContain(columns, c => c.Masked);
        Assert.StartsWith(" OUTPUT INSERTED.[KpiTargetId], DELETED.[TargetValue], INSERTED.[TargetValue], DELETED.[State], INSERTED.[State]", RecordAudit.Output(Adopted("columns"), columns), StringComparison.Ordinal);
    }

    [Fact]
    public void The_changes_read_as_the_EF_audit_writes_them()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            RecordAuditColumn Given(string name, object? value) => new("[c]", name, value, false);
            RecordAuditColumn[] columns = [Given("TargetValue", 13m), Given("WarnValue", 12.5m), Given("IsActive", false), Given("DueDate", null), Given("Title", "B"), Given("State", RecordAudit.AsStored)];
            (object? Old, object? New)[] values =
            [
                (12.5000m, 13.0000m),                                   // the new value as given, not padded to the scale of the column
                (12.5000m, 12.5000m),                                   // not changed
                (true, false), (new DateTime(2026, 3, 4, 5, 6, 7), null), (null, "B"), ("Draft", "Closed"),
            ];
            Assert.Equal("TargetValue: 12.5000 -> 13 | IsActive: True -> False | DueDate: 03/04/2026 05:06:07 -> null | Title: null -> B | State: Draft -> Closed", RecordAudit.Summary(columns, values));
            Assert.Null(RecordAudit.Summary([Given("Title", "B")], [("B", "B")]));   // nothing changed: no audit row
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void A_restricted_value_never_reaches_the_log()
    {
        var columns = RecordAudit.Columns(ModelRecords.Parse("desk", "note", Note), Changes(("subject", "B"), ("score", 4m), ("payload-json", "{}")));
        Assert.Equal(["subject", "score"], columns.Select(c => c.Name));   // a secret column is masked by its mark (SecretColumnsTests); the technical one is left out, as in the EF audit; no stamps of the engine's own table
        Assert.Equal("subject: A -> B | score: [changed]", RecordAudit.Summary(columns, [("A", "B"), (3m, 4m)]));
    }

    [Fact]
    public void The_statement_of_the_audit_rows_takes_four_values_a_row()
    {
        var (sql, parameters) = RecordAudit.Insert([new("Note", "1", "Insert", null), new("Note", "2", "Update", "a: b -> c")], "ali");
        Assert.Equal(["Note", "1", "Insert", null, "Note", "2", "Update", "a: b -> c"], parameters.Skip(3));
        Assert.Contains("(VALUES (@p3, @p4, @p5, @p6), (@p7, @p8, @p9, @p10))", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("@p11", sql, StringComparison.Ordinal);
        Assert.True(3 + RecordAudit.MaxRows * 4 <= 2100);
    }

    [Fact]
    public void An_adopted_table_is_stamped_in_local_time_and_an_own_table_in_utc()
    {
        var stamp = ModelAdoptions.Stamp(Adopted("stamp"), "@p0");
        var written = Regex.Match(stamp, @"^, \[ModifiedDate\] = CAST\(N'(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7})' AS datetime2\), \[ModifiedBy\] = @p0$");
        Assert.True(written.Success, stamp);
        var time = DateTime.Parse(written.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.None);
        Assert.InRange((DateTime.Now - time).TotalMinutes, 0, 5);
        Assert.Equal("SYSUTCDATETIME()", ModelAdoptions.Now(ModelRecords.Parse("desk", "note", Note)));
    }
}
