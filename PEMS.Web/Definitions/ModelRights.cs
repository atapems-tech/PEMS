using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

// SCRUM-1302 (G-CE): a model may split its write right. "rights": ["create", "edit"] gives the listed verbs their own permissions m.x.create and m.x.edit; a verb not listed stays
// with m.x.write, so a model that declares nothing keeps one write right. The engine checks the verb's permission on each save (RecordCreateAction / RecordUpdateAction); a role that
// held write gets the grants of a new create or edit permission once (ModelPermissions), so no role loses access. Field write roles are not touched.
// SCRUM-1420: or the model names its permissions itself (section access.permissions), "permissions": { "read": "Shop.View", "create": "Shop.Sell", "edit": "Shop.Sell", "delete": "Shop.Admin" }:
// permissions a set of its module declares, which models may share. Then it has none of its own, and the roles of a step alone say who takes it (RecordType.StepsByRole).
public static class ModelRights
{
    public const string Property = "rights";
    public const string Create = "create";
    public const string Edit = "edit";
    public static readonly IReadOnlyList<string> Verbs = [Create, Edit];

    public const string Named = "permissions";
    private static readonly IReadOnlyList<string> NamedVerbs = ["read", Create, Edit, "delete"];

    /// <summary>SCRUM-1420: the permission the model names for each verb; empty = it has its own (<c>m.x.read</c>, ...).</summary>
    public static IReadOnlyDictionary<string, string> NamedOf(JsonObject? root)
        => NamedVerbs.Select(v => (Verb: v, Name: EntityJson.Str((root?[Named] as JsonObject)?[v]))).Where(p => p.Name is not null).ToDictionary(p => p.Verb, p => p.Name!, StringComparer.Ordinal);

    /// <summary>The permission of <paramref name="verb"/> (read, create, edit, delete) of the model: the one it names, else its own.</summary>
    public static string Permission(string module, string model, string verb, IReadOnlyList<string> rights, IReadOnlyDictionary<string, string> named)
        => named.GetValueOrDefault(verb) ?? (Verbs.Contains(verb) ? Permission(module, model, verb, rights) : ModelRecords.Permission(module, model, verb));

    /// <summary>The verbs a model payload gives their own permission (none when it declares no <c>rights</c>).</summary>
    public static IReadOnlyList<string> Of(JsonObject? root)
        => (root?[Property] as JsonArray ?? []).Select(EntityJson.Str).Where(v => v is not null && Verbs.Contains(v)).Distinct(StringComparer.Ordinal).ToList()!;

    /// <summary>The permission of <paramref name="verb"/> (create or edit) of the model <c>module.model</c>: its own when the model lists it, else <c>m.x.write</c>.</summary>
    public static string Permission(string module, string model, string verb, IReadOnlyList<string> rights)
        => ModelRecords.Permission(module, model, rights.Contains(verb) ? verb : "write");

    /// <summary>
    /// The permission of a part that serves both verbs (the model's form and its save action): <c>m.x.write</c> while the verbs share it; with split rights the read permission, as the
    /// save checks the verb's own permission per row and the screens show new and edit only to who holds it. SCRUM-1420: the same for the permissions a model names.
    /// </summary>
    public static string Shared(string module, string model, IReadOnlyList<string> rights, IReadOnlyDictionary<string, string>? named = null)
        => named is { Count: > 0 } ? named[Create] == named[Edit] ? named[Edit] : named["read"] : ModelRecords.Permission(module, model, rights.Count == 0 ? "write" : "read");

    /// <summary>The definition check: <c>rights</c> lists create and/or edit, once each; <c>permissions</c> names one permission for every verb.</summary>
    public static void Validate(JsonObject root, List<DefinitionFieldError> errors)
    {
        if (root[Named] is { } own && (root[Property] is not null || own is not JsonObject names || names.Count != NamedVerbs.Count
                                       || NamedVerbs.Any(v => EntityJson.Str(names[v]) is not { } name || !RecordSql.Permission.IsMatch(name))))
            errors.Add(new("/" + Named,
                "wrong-permission", "Def_Err_Type", "permissions names a permission Module.Action for each of read, create, edit and delete, and stands without rights. | permissions برای هر یک از read، create، edit و delete یک مجوز Module.Action نام می‌برد و بدون rights می‌آید."));
        if (root[Property] is not { } node) return;
        if (node is not JsonArray list || list.Count == 0 || list.Any(v => EntityJson.Str(v) is not { } verb || !Verbs.Contains(verb)) || list.Select(EntityJson.Str).Distinct().Count() != list.Count)
            errors.Add(new("/" + Property, "wrong-type", "Def_Err_Type", "rights lists create and/or edit, once each. | rights فهرستی از create و/یا edit است، هر کدام یک بار."));
    }
}
