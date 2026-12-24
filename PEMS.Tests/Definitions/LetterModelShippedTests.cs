using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.Numbering;
using PEMS.Tests.TestSupport;
using PEMS.Web.Definitions;
using PEMS.Web.Functions.Correspondence;

namespace PEMS.Tests.Definitions;

/// <summary>
/// SCRUM-1250 (wave 2f): what LetterService.CreateAsync and the operation LetterCompose.RegisterIncoming did is data of the model correspondence.letter now: the response rule, the defaults, the
/// number of the department, the knowledge-base entry and the register action. These are spec tests on the shipped definition and on the generic inputs it uses (index, takes, the user number part).
/// </summary>
public sealed class LetterModelShippedTests
{
    private static JsonObject Flat() => ShippedDefinitions.Payload("model", "correspondence.letter");   // the flat payload the engines read

    private static RecordType Type() => ModelRecords.Parse("correspondence", "letter", Flat());

    private static Dictionary<string, object?> Row(bool required, DateTime? due, DateTime date)
        => new() { ["response-required"] = required, ["response-due-date"] = due, ["letter-date"] = date };

    private static string? Broken(Dictionary<string, object?> row)
        => RecordRules.Broken(Type().Rules!, row, new Dictionary<string, IReadOnlyDictionary<string, object?>>(), new Dictionary<RecordRule, IReadOnlyDictionary<string, object?>>(), DateTime.Today)?.Field;

    // the cases LetterResponseRules.Validate had (LetterPhase2Tests): not required, due on or after the letter date, missing, before
    [Theory]
    [InlineData(false, null, "2026-03-01", null)]
    [InlineData(true, "2026-03-05", "2026-03-01", null)]
    [InlineData(true, "2026-03-01", "2026-03-01", null)]
    [InlineData(true, null, "2026-03-01", "response-due-date")]
    [InlineData(true, "2026-02-28", "2026-03-01", "response-due-date")]
    public void The_response_rule_of_the_model_is_the_old_one(bool required, string? due, string letterDate, string? brokenField)
    {
        Assert.Equal(brokenField, Broken(Row(required, due is null ? null : DateTime.Parse(due), DateTime.Parse(letterDate))));
        // and the same answer as the rule the old service called
        Assert.Equal(brokenField is not null, PEMS.Application.Common.LetterResponseRules.Validate(required, due is null ? null : DateTime.Parse(due), DateTime.Parse(letterDate)) is not null);
    }

    [Fact]
    public void Priority_and_confidentiality_default_as_the_old_create_did_and_the_number_is_unique()
    {
        var type = Type();
        Assert.Equal("Normal", type.Field("priority")!.Default!.GetValue<string>());
        Assert.Equal("Internal", type.Field("confidentiality")!.Default!.GetValue<string>());
        Assert.Contains(type.UniqueRules!, r => r["fields"]!.AsArray().Single()!.GetValue<string>() == "letter-number");
    }

    [Fact]
    public void The_body_is_cleaned_and_the_letter_is_kept_in_the_knowledge_base_last()
    {
        var type = Type();
        Assert.Equal("rich-text", type.Field("body")!.Sanitize);
        Assert.Equal(RecordWrites.Index, RecordWrites.CreateSteps(type, false).Last());
        Assert.Equal(RecordWrites.Index, RecordWrites.UpdateSteps(type).Last());
        Assert.Equal("Letter", type.Index!.Type);
    }

    // the entry text IndexLetterForSemanticSearchAsync built: number, subject and the body without tags, joined by a space, empty ones left out
    [Fact]
    public void The_index_entry_is_the_text_the_old_index_built()
    {
        var spec = Type().Index!;
        var row = new Dictionary<string, object?> { ["letter-number"] = "N-1", ["subject"] = "Pump", ["body"] = "<p>Hello <b>world</b></p>" };
        var legacy = string.Join(" ", new[] { "N-1", "Pump", System.Text.RegularExpressions.Regex.Replace("<p>Hello <b>world</b></p>", "<.*?>", " ") }.Where(s => !string.IsNullOrWhiteSpace(s)));
        Assert.Equal(legacy, RecordIndex.Content(spec, row));
        Assert.Equal("N-2", RecordIndex.Content(spec, new Dictionary<string, object?> { ["letter-number"] = "N-2", ["subject"] = " ", ["body"] = "<p> </p>" }));
        Assert.Equal("", RecordIndex.Content(spec, new Dictionary<string, object?>()));
    }

    [Fact]
    public void The_number_of_a_letter_is_the_number_the_numbering_service_made()
    {
        var pattern = Type().Field("letter-number")!.Numbering!;
        var parts = NumberTokens.Parse(pattern, out var error)!;
        Assert.Null(error);
        Assert.True(RecordNumbers.IsComposed(pattern));
        var counter = parts.Single(p => p.Kind == "counter");
        Assert.Equal(LetterNumberingService.CounterType, counter.Text);
        var resolved = parts.Concat(NumberTokens.UserParts(parts)).Where(p => p.Kind == "user").Distinct().ToDictionary(p => p, _ => "ENG01");
        var scope = NumberTokens.Compose(counter.Scope!, new DateTime(2026, 12, 21), null, _ => null, p => resolved.GetValueOrDefault(p));
        Assert.Equal("ENG01-2026", scope);   // the key LetterNumberingService asks the counter for
        var number = NumberTokens.Compose(parts, new DateTime(2026, 12, 21), null, _ => null, p => p.Kind == "counter" ? NumberTokens.Counter(p, 42) : resolved.GetValueOrDefault(p));
        Assert.Equal(LetterNumberingService.Format("ENG01", 2026, 42), number);
    }

    [Theory]
    [InlineData("eng", "GEN", "ENG")]
    [InlineData("ENG-01", "GEN", "ENG01")]
    [InlineData(" qa/qc ", "GEN", "QAQC")]
    [InlineData("a-very-long-department-code", "GEN", "AVERYLONGD")]
    [InlineData("بخش", "GEN", "GEN")]
    [InlineData("", "GEN", "GEN")]
    [InlineData(null, "GEN", "GEN")]
    [InlineData(null, null, null)]
    public void A_user_part_makes_the_code_of_the_old_department_scope(string? raw, string? fallback, string? expected)
    {
        Assert.Equal(expected, NumberTokens.UserCode(raw, fallback));
        if (raw is not null && fallback == "GEN") Assert.Equal(LetterNumberingService.SanitizeScope(raw), NumberTokens.UserCode(raw, fallback));   // the same as the old scope
    }

    [Theory]
    [InlineData("{user:department.Code:GEN}-{yyyy}-{counter:Letter:{user:department.Code:GEN}-{yyyy}:5}", true)]
    [InlineData("{user:department.Code}-{counter:Letter:{user:department.Code}:5}", true)]
    [InlineData("{user:employee.Code}-{id}", false)]
    [InlineData("{user:department}-{id}", false)]
    [InlineData("{user:department.Code:TOOLONGFALLBACK}-{id}", false)]
    [InlineData("{counter:Letter:{tail:x:4:digits}:5}", false)]
    public void The_user_part_has_a_narrow_grammar(string pattern, bool valid) => Assert.Equal(valid, NumberTokens.Parse(pattern, out _) is not null);

    [Fact]
    public void The_register_action_is_a_record_create_with_the_old_gates_and_the_screen_no_longer_holds_it()
    {
        var action = ShippedDefinitions.Payload("action", "letter-register-incoming");   // the action is its own kind, held by the model's actions section
        Assert.Equal("record.create", action["handler"]!.GetValue<string>());
        Assert.Equal("Correspondence.Create", action["permission"]!.GetValue<string>());
        var parameters = (JsonObject)action["parameters"]!;
        var takes = (JsonObject)parameters["takes"]!;
        Assert.Equal("Correspondence.ManualNumber", takes["letterNumber"]!["permission"]!.GetValue<string>());   // a typed number is for a holder of the manual number permission
        Assert.Equal("Incoming", parameters["defaults"]!["letter-type"]!.GetValue<string>());
        Assert.Equal("Registered", parameters["defaults"]!["status"]!.GetValue<string>());
        Assert.Equal(new[] { "subject", "sender" }, parameters["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        // the action's own permission decides: the model asks no second right for a create (no role would hold it), and every source, step and row rule names the right of its read
        Assert.Null(Type().CreatePermission);
        Assert.Null(Type().ReadPermission);
        Assert.Subset(Flat()["derivedOff"]!.AsArray().Select(n => n!.GetValue<string>()).ToHashSet(), new HashSet<string> { "create", "read" });   // no address of the model gives rows without that right
        Assert.DoesNotContain("RegisterIncoming", File.ReadAllText(Path.Combine(ShippedDefinitions.Folder, "screen", "core", "core.letters.json")));   // the old operation no longer has a caller
    }

    [Fact]
    public void A_value_only_a_holder_of_a_permission_may_send_is_checked_in_the_definition()
    {
        var errors = new List<DefinitionFieldError>();
        RecordTakes.Check(JsonNode.Parse("""{ "takes": { "a": { "when": "values.b == 'true'", "permission": "M.Do" } } }""") as JsonObject, errors);
        Assert.Empty(errors);
        foreach (var bad in new[] { """{ "takes": { "a": { "permission": "nope" } } }""", """{ "takes": { "a": {} } }""", """{ "takes": { "a": { "when": "values.b ==" } } }""", """{ "takes": [] }""", """{ "takes": { "a": { "x": 1 } } }""" })
        {
            errors.Clear();
            RecordTakes.Check(JsonNode.Parse(bad) as JsonObject, errors);
            Assert.NotEmpty(errors);
        }
    }

    [Fact]
    public void The_index_section_is_checked_against_the_fields_of_the_model()
    {
        var type = Type();
        var errors = new List<DefinitionFieldError>();
        RecordIndex.Validate(Flat()["index"], type, errors);
        Assert.Empty(errors);
        foreach (var bad in new[] { """{ "target": "elsewhere", "type": "T", "text": ["subject"] }""", """{ "target": "knowledge-base", "type": "T", "text": ["nope"] }""", """{ "target": "knowledge-base", "type": "T", "text": ["subject"], "plain": ["body"] }""",
                     """{ "target": "knowledge-base", "text": ["subject"] }""", """{ "target": "knowledge-base", "type": "T", "text": [] }""", """{ "target": "knowledge-base", "type": "T", "text": ["subject"], "extra": 1 }""" })
        {
            errors.Clear();
            RecordIndex.Validate(JsonNode.Parse(bad), type, errors);
            Assert.NotEmpty(errors);
        }
    }
}
