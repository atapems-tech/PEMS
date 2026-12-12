using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (G-CE): a model may split its write right. "rights": ["create", "edit"] gives the listed verbs their own permissions m.x.create and m.x.edit; a verb not listed stays
// with m.x.write, so a model that declares nothing keeps one write right. The engine checks the verb's permission on each save (RecordCreateAction / RecordUpdateAction); a role that
// held write gets the grants of a new create or edit permission once (ModelPermissions), so no role loses access. Field write roles are not touched.
public static class ModelRights
{
    public const string Property = "rights";
    public const string Create = "create";
    public const string Edit = "edit";
    public static readonly IReadOnlyList<string> Verbs = [Create, Edit];

    /// <summary>The verbs a model payload gives their own permission (none when it declares no <c>rights</c>).</summary>
    public static IReadOnlyList<string> Of(JsonObject? root)
        => (root?[Property] as JsonArray ?? []).Select(EntityJson.Str).Where(v => v is not null && Verbs.Contains(v)).Distinct(StringComparer.Ordinal).ToList()!;

    /// <summary>The permission of <paramref name="verb"/> (create or edit) of the model <c>module.model</c>: its own when the model lists it, else <c>m.x.write</c>.</summary>
    public static string Permission(string module, string model, string verb, IReadOnlyList<string> rights)
        => ModelRecords.Permission(module, model, rights.Contains(verb) ? verb : "write");

    /// <summary>
    /// The permission of a part that serves both verbs (the model's form and its save action): <c>m.x.write</c> while the verbs share it; with split rights the read permission, as the
    /// save checks the verb's own permission per row and the screens show new and edit only to who holds it.
    /// </summary>
    public static string Shared(string module, string model, IReadOnlyList<string> rights)
        => ModelRecords.Permission(module, model, rights.Count == 0 ? "write" : "read");

    /// <summary>The definition check: <c>rights</c> lists create and/or edit, once each.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Property] is not { } node) return;
        if (node is not JsonArray list || list.Count == 0 || list.Any(v => EntityJson.Str(v) is not { } verb || !Verbs.Contains(verb)) || list.Select(EntityJson.Str).Distinct().Count() != list.Count)
            errors.Add(new("/" + Property, "wrong-type", "Def_Err_Type", "rights lists create and/or edit, once each. | rights فهرستی از create و/یا edit است، هر کدام یک بار."));
    }
}
