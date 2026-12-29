using System.Text.Json.Nodes;
using PEMS.Application.ActorResolution;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The check of <c>storage.persons</c>, the input with which a model says that its rows name responsible persons; it is read by
/// <see cref="PersonSources"/>.</summary>
public static class ModelPersons
{
    public static void Validate(JsonObject root, RecordModel type, List<DefinitionFieldError> errors)
    {
        const string at = "/" + PersonSource.Property;
        if (root[PersonSource.Property] is not { } node) return;
        if (node is not JsonObject persons || PersonSource.Parse(type.Key, root) is not { } source)
            { errors.WrongType(at, "persons is { kind or scope, the fields that name the persons }."); return; }
        errors.ExpectOnly(persons, CatalogInputs.Of("model.persons"), at, "an input of persons");
        foreach (var (input, field) in source.Fields)
            if (type.Field(field) is null) errors.UnknownField($"{at}/{input}", $"'{field}' is not a field of the model.");
        if (persons["where"] is { } where && !(where is JsonObject conditions && RecordFields.Unknown(type, conditions.Select(c => c.Key)) is null))
            errors.UnknownField(at + "/where", "where is { field: value } over the fields of the model.");
        if ((source.Kind is null) == (source.Scope is null))
            { errors.Required(at + "/kind", "persons names the kind or the scope its rows are the source of, not both."); return; }

        void Needs(string name, bool given, string why) { if (!given) errors.Required($"{at}/{name}", why); }
        if (source.Scope is not null)
        {
            Needs("employee", source.Fields.ContainsKey("employee")
                || source.Fields.ContainsKey("discipline"), "A scope names the field with the employee or with the discipline of the employees.");
            return;
        }
        Needs("key", source.Fields.ContainsKey("key"), "key is the field with the key of the responsibility.");
        Needs("employee", source.Fields.ContainsKey("employee")
            || source.Fields.ContainsKey("position"), "A kind names the field with the employee or with the position.");
        if (source.Grouped)
            Needs("facts", source.Facts.Count > 0
                && RecordSql.IsModelKey(source.GroupModel, out _, out _),
                "A source with groups names the facts with the group of the record, and its group field is a lookup to a model.");
        errors.ExpectOnly(persons["words"] as JsonObject, CatalogInputs.Of("model.persons.words"), $"{at}/words", "a word of persons");
        foreach (var name in new[] { "none", "emptyCode", "empty", "fewCode", "few" }.Concat(source.Grouped ? ["noGroup", "otherState", "notCovered", "other"]
            : [])
                     .Concat(source.Fields.ContainsKey("employee") ? ["employee"] : []))
            Needs("words/" + name, source.Word(name).Length > 0, $"The word '{name}' is shown by the resolution.");
    }
}
