using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1350 (ERP round 1, e08): "maxRows" of a record-options source: how many options it gives at most, for a choice list longer than the usual 2000 (a tree of places):
//   { "provider": "record-options", "parameters": { "recordType": "plant.location", "label": "code", "path": true, "maxRows": 20000 } }
public static class RecordOptionRows
{
    public const string Key = "maxRows";
    public const int Most = 20000;

    /// <summary>The definition check: a whole number from 1 to <see cref="Most"/>.</summary>
    public static void Check(JsonObject? parameters, List<DefinitionFieldError> errors)
    {
        if (parameters?[Key] is { } node && !(node is JsonValue v && v.TryGetValue<int>(out var most) && most is >= 1 and <= Most))
            errors.Add(new("/" + Key, "out-of-range", "Def_Err_Type", $"maxRows is a whole number from 1 to {Most}."));
    }

    /// <summary>The cap of one read: maxRows, else <see cref="RecordOptionsProvider.MaxOptions"/>.</summary>
    public static int Of(IReadOnlyDictionary<string, string?> parameters)
        => int.TryParse(parameters.GetValueOrDefault(Key), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var most) && most is >= 1 and <= Most
            ? most : RecordOptionsProvider.MaxOptions;
}
