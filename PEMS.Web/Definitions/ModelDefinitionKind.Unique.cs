using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The unique rules and the number patterns of a model.</summary>
public sealed partial class ModelDefinitionKind
{
    private static void ValidateUnique(JsonNode? node, RecordModel type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonArray unique) { errors.WrongType("/unique", EngineBoth("record.uniqueListRules")); return; }
        for (var i = 0; i < unique.Count; i++)
        {
            if (unique[i] is not JsonObject rule || EntityJson.Names(rule["fields"]).Count == 0)
            {
                errors.WrongType($"/unique/{i}",
                    EngineBoth("record.uniqueRuleFieldsMessageIgnoreempty"));
                continue;
            }
            foreach (var n in EntityJson.Names(rule["fields"]))
                if (RecordFields.Of(type, n) is null)
                    errors.UnknownField($"/unique/{i}/fields", EngineBoth("record.notField", n, EngineText("model.word")));
            errors.Expect(rule["where"], w => w is JsonObject, $"/unique/{i}/where",
                EngineBoth("record.whereObjectFieldValue"));
            if (rule["message"] is { } msg) RefusalTexts.Check(msg, $"/unique/{i}/message", ["values"], errors);
            errors.Expect(rule["ignoreEmpty"], IsYesNo, $"/unique/{i}/ignoreEmpty", EngineBoth("record.ignoreemptyTrueOrFalse"));
            errors.Expect(rule["whenChanged"], IsYesNo, $"/unique/{i}/whenChanged", EngineBoth("record.whenchangedTrueOrFalse"));
            errors.Expect(rule["own"], own => IsYesNo(own) && RecordRanks.IsMatch(rule["where"]), $"/unique/{i}/own",
                "own is true beside a where of values, in, notIn or not: the rule is asked only for a row that holds the where itself.");
            if (rule[RecordRules.SetProperty] is { } set && !RecordRules.IsSetName(Str(set)))
                errors.InvalidName($"/unique/{i}/{RecordRules.SetProperty}",
                    "set names the rule set a create or an update asks for: small letters, digits and -.");
            // (A, B) is the same pair as (B, A)
            if (rule["symmetric"] is { } sym && (!IsYesNo(sym) || EntityJson.Names(rule["fields"]).Count != 2))
                errors.Add(new($"/unique/{i}/symmetric", "wrong-fields", "Def_Err_Type",
                    EngineBoth("record.symmetricTrueOrFalseOn")));
        }
    }

    /// <summary>The unique rules as the engine reads them (<see cref="RecordModel.UniqueRules"/>).</summary>
    internal static IReadOnlyList<JsonObject>? ParseUnique(JsonNode? node)
        => (node as JsonArray)?.OfType<JsonObject>().Select(r => (JsonObject)r.DeepClone()).ToList();

    private static void ValidateNumbering(JsonObject field, string? type, string at, List<DefinitionFieldError> errors)
    {
        if (field["numbering"] is not { } numbering) return;
        // a composed pattern (NumberTokens) is checked against the fields by ValidateNumberTokens
        var fits = Str(numbering) is { } pattern && (RecordNumbering.ModelPattern.IsMatch(pattern) || RecordNumbers.IsComposed(pattern));
        if (type != "text" || !fits)
            errors.Add(new($"{at}/numbering", "invalid-pattern", "Def_Err_Pattern", EngineBoth("record.numberingTextFieldFixedLetters")));
        else if (field["formula"] is not null) errors.Overlap($"{at}/numbering", EngineBoth("record.fieldComputedOrNumberedNot"));
    }
}
