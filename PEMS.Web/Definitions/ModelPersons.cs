using System.Text.Json.Nodes;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>SCRUM-1415: the check of <c>storage.persons</c>, the input with which a model says that its rows name responsible persons; it is read by <see cref="PersonSources"/>.</summary>
public static class ModelPersons
{
    public static void Validate(JsonObject root, RecordType type, List<DefinitionFieldError> errors)
    {
        const string at = "/" + PersonSource.Property;
        if (root[PersonSource.Property] is not { } node) return;
        if (node is not JsonObject persons || PersonSource.Parse(type.Key, root) is not { } source) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "persons is { kind or scope, the fields that name the persons }.")); return; }
        foreach (var name in CatalogInputs.Of("model.persons").Unknown(persons)) errors.Add(new($"{at}/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not an input of persons."));
        foreach (var (input, field) in source.Fields)
            if (type.Field(field) is null) errors.Add(new($"{at}/{input}", "unknown-field", "Def_Err_UnknownField", $"'{field}' is not a field of the model."));
        if (persons["where"] is { } where && !(where is JsonObject conditions && RecordFields.Unknown(type, conditions.Select(c => c.Key)) is null))
            errors.Add(new(at + "/where", "unknown-field", "Def_Err_UnknownField", "where is { field: value } over the fields of the model."));
        if ((source.Kind is null) == (source.Scope is null)) { errors.Add(new(at + "/kind", "required", "Def_Err_Required", "persons names the kind or the scope its rows are the source of, not both.")); return; }

        void Needs(string name, bool given, string why) { if (!given) errors.Add(new($"{at}/{name}", "required", "Def_Err_Required", why)); }
        if (source.Scope is not null)
        {
            Needs("employee", source.Fields.ContainsKey("employee") || source.Fields.ContainsKey("discipline"), "A scope names the field with the employee or with the discipline of the employees.");
            return;
        }
        Needs("key", source.Fields.ContainsKey("key"), "key is the field with the key of the responsibility.");
        Needs("employee", source.Fields.ContainsKey("employee") || source.Fields.ContainsKey("position"), "A kind names the field with the employee or with the position.");
        if (source.Grouped) Needs("facts", source.Facts.Count > 0 && RecordSql.IsModelKey(source.GroupModel, out _, out _), "A source with groups names the facts with the group of the record, and its group field is a lookup to a model.");
        foreach (var name in CatalogInputs.Of("model.persons.words").Unknown(persons["words"] as JsonObject ?? []))
            errors.Add(new($"{at}/words/{name}", "unknown-property", "Def_Err_UnknownProperty", $"'{name}' is not a word of persons."));
        foreach (var name in new[] { "none", "emptyCode", "empty", "fewCode", "few" }.Concat(source.Grouped ? ["noGroup", "otherState", "notCovered", "other"] : [])
                     .Concat(source.Fields.ContainsKey("employee") ? ["employee"] : []))
            Needs("words/" + name, source.Word(name).Length > 0, $"The word '{name}' is shown by the resolution.");
    }
}
