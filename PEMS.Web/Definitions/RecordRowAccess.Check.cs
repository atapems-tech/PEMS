using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>The definition check of the row access of a model.</summary>
public static partial class RecordRowAccess
{
    /// <summary>The definition check of <c>rowAccess</c>; <paramref name="type"/> is the record type parsed from the same payload (its fields and system
    /// columns).</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors, string root = "/rowAccess")
    {
        if (node is null) return;
        if (node is JsonObject form)   // { "default": "none" | "all", "rules": [ ... ] }
        {
            errors.ExpectOnly(form, CatalogInputs.Of("rowAccess"), root, "a property of rowAccess");
            if (form["default"] is { } d && Str(d) is not ("none" or "all")) errors.WrongType($"{root}/default", "default is \"none\" or \"all\".");
            if (form["grant"] is { } grantNode) ValidateGrant(grantNode, type, $"{root}/grant", errors);
            root += "/rules";
        }
        if (RulesNode(node) is not JsonArray rules || rules.Count == 0)
            { errors.WrongType(root, "rowAccess is a list of rules { roles, where }, or { default, rules }."); return; }
        if (rules.Count > MaxRules) errors.Add(new(root, "too-many", "Def_Err_Range", $"rowAccess has at most {MaxRules} rules."));
        for (var i = 0; i < rules.Count; i++)
        {
            var at = $"{root}/{i}";
            if (rules[i] is not JsonObject rule) { errors.WrongType(at, "A rule is { roles, where }."); continue; }
            errors.ExpectOnly(rule, CatalogInputs.Of("rowAccess.rule"), at, "a property of a row access rule");
            if (rule["from"] is { } fromNode && (ModelOf(type, Str(fromNode)) is not { } fromModel || fromModel == type.Key))
                errors.WrongType($"{at}/from", "from names a lookup field of this record to another model: the rows whose lookup points to a row the user may "
                    + "see there.");
            CheckForWhom(rule, at, errors);
            if (rule["where"] is null) continue;
            if (rule["where"] is not JsonObject where) { errors.WrongType($"{at}/where", "where is an object: field to value."); continue; }
            foreach (var (name, value) in where)
            {
                if (name == Exists) { ValidateExists(value, type, $"{at}/where/{Exists}", errors); continue; }
                if (ValidateMore(name, value, type, $"{at}/where/{name}", errors)) continue;   // $or, activeEmployee, a path
                if (RecordFields.Of(type, name) is not { } field)
                    { errors.UnknownField($"{at}/where/{name}", $"'{name}' is not a field of the record type."); continue; }
                // a department id; A discipline id; A user or employee id
                if (Str(value) is UserDepartment or UserDisciplines or UserId or UserEmployee)
                {
                    if (field.Type is not ("lookup" or "number"))
                        errors.WrongType($"{at}/where/{name}", $"{Str(value)} fits a lookup or number field that holds an id.");
                    continue;
                }
                if (IsEmptyTest(value) is not null) continue;
                bool Fits(JsonNode? v) => v is null || Str(v) is User
                    || v is JsonValue && RecordValues.Convert(field, AsText(v)!, null) is not EntityJson.NotConvertible;
                foreach (var v in Values(value))
                    if (!Fits(v))
                        errors.WrongType($"{at}/where/{name}",
                            "A value is a value of the field, \"$user\", \"$userId\", \"$userEmployee\", \"$userDepartment\", \"$userDisciplines\", null, { "
                            + "\"in\": [ ... ] }, { \"notIn\": [ ... ] } or { \"null\": true | false }.");
                if (value is JsonObject o && (o.Count != 1 || (o["in"] ?? o["notIn"]) is not JsonArray list || list.Count is 0 or > MaxInValues))
                    errors.WrongType($"{at}/where/{name}",
                        $"An in list is {{ \"in\": [ 1 to {MaxInValues} values ] }} or {{ \"notIn\": [ 1 to {MaxInValues} values ] }}; an empty test is {{ "
                        + $"\"null\": true | false }}.");
            }
        }
    }

    /// <summary>A rule is for roles, for the holders of one permission, or for every signed-in user: exactly one of the three.</summary>
    private static void CheckForWhom(JsonObject rule, string at, List<DefinitionFieldError> errors)
    {
        var forWhom = (rule["roles"] is null ? 0 : 1) + (rule["permission"] is null ? 0 : 1) + (rule["everyone"] is null ? 0 : 1);
        if (forWhom > 1) errors.WrongType(at, "A rule names one of roles, permission or everyone.");
        if (rule["permission"] is { } permissionNode)
        {
            if (Str(permissionNode) is not { } permission || !RecordSql.Permission.IsMatch(permission))
                errors.WrongType($"{at}/permission", "permission is a permission name (Module.Action).");
        }
        else if (rule["everyone"] is { } everyoneNode)
        {
            if (everyoneNode is not JsonValue ev || !ev.TryGetValue<bool>(out var every) || !every)
                errors.WrongType($"{at}/everyone", "everyone is true: the rule is for every signed-in user.");
        }
        else if (rule["roles"] is not JsonArray roles || roles.Count == 0 || roles.Any(r => string.IsNullOrWhiteSpace(Str(r))))
            errors.Required($"{at}/roles", "roles is a list of role names.");
    }

    /// <summary>
    /// the check of one where at <paramref name="at"/> (a gate's, a condition's, a branch of a <c>$or</c>), by the check of the row access rules itself:
    /// the where is checked as the one rule of every user and the pointers are moved to <paramref name="at"/>.
    /// </summary>
    public static void ValidateWhere(JsonNode? where, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (where is not JsonObject w || w.Count == 0) { errors.WrongType(at, "A where is an object: field to value."); return; }
        const string inRule = "/rowAccess/0/where";
        var found = new List<DefinitionFieldError>();
        Validate(new JsonArray(new JsonObject { ["everyone"] = true, ["where"] = w.DeepClone() }), type, found);
        errors.AddRange(found.Select(e => e with { Pointer = e.Pointer.StartsWith(inRule, StringComparison.Ordinal) ? at + e.Pointer[inRule.Length..] : at }));
    }

    /// <summary>The check of a where entry that is a <c>$or</c>, an <c>activeEmployee</c> or a path; false when the entry is none of them.</summary>
    private static bool ValidateMore(string name, JsonNode? value, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (name == Or)
        {
            if (value is not JsonArray branches || branches.Count is < 2 or > MaxOr) errors.WrongType(at, $"$or is a list of 2 to {MaxOr} wheres.");
            else for (var i = 0; i < branches.Count; i++) ValidateWhere(branches[i], type, $"{at}/{i}", errors);
            return true;
        }
        if (name == ActiveEmployee)
        {
            if (!On(value)) errors.WrongType(at, "activeEmployee is true: the user's employee is active.");
            return true;
        }
        if (name == NoEmployee)
        {
            if (!On(value)) errors.WrongType(at, "noEmployee is true: the user's account belongs to no employee.");
            return true;
        }
        if (name == Candidate)
        {
            if (!On(value) || !type.IsModel)
                errors.WrongType(at, "candidate is true: the user is a selected candidate of the record's open flow task (a model's rows only).");
            return true;
        }
        if (!name.Contains('.')) return false;
        var parts = name.Split('.');
        var isList = value is JsonObject { Count: 1 } o && (o["in"] ?? o["notIn"]) is JsonArray;
        if (parts.Length is < 2 or > RecordPathHops.MaxParts || !parts.Skip(1).All(part => Slug.IsValid(part)) || ModelOf(type, parts[0]) is null)
            errors.UnknownField(at, "A path is lookup.field (or lookup.lookup.field, up to three lookups): a lookup of this record to a model, then a field of "
                + "that model.");
        else if (value is JsonObject or JsonArray && IsEmptyTest(value) is null && !isList)
            errors.WrongType(at, "The value of a path is a value of the target's field, a $user value, null, { \"in\": [ ... ] }, { \"notIn\": [ ... ] } or { "
                + "\"null\": true | false }.");
        return true;
    }

    /// <summary>
    /// the check of a grant: <c>field</c> a field of the type, <c>source</c> the name of a grant source (lowercase slugs joined by dots), and the optional
    /// <c>through</c> a field name of the target of <c>field</c>, which is then a lookup. Whether the target has that field is checked when the grant is bound
    /// (missing = no row).
    /// </summary>
    private static void ValidateGrant(JsonNode node, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject grant) { errors.WrongType(at, "grant is { field, source, through }."); return; }
        errors.ExpectOnly(grant, CatalogInputs.Of("rowAccess.grant"), at, "a property of grant");
        var granted = RecordFields.Of(type, Str(grant["field"]));
        if (granted is null) errors.UnknownField($"{at}/field", "field is a field of the record type.");
        if (Str(grant["source"]) is not { Length: > 0 } source || !source.Split('.').All(Slug.IsValid))
            errors.Required($"{at}/source", "source names a grant source (lowercase slugs joined by dots).");
        if (grant["through"] is { } through && (!RecordSql.IsName(Str(through)) || granted is not { Type: "lookup" }))
            errors.WrongType($"{at}/through", "through names a field of the target of field, which is then a lookup.");
    }

    /// <summary>
    /// the check of an <c>exists</c> membership: <c>model</c> a model key m.y, <c>match</c> 1 to 3 entries member field (a slug) to a field of this type,
    /// <c>user</c> the member's user field, and an optional <c>where</c> of member fields (slugs) to plain values. Whether m.y has these fields is checked at
    /// start (<see cref="Problems"/>).
    /// </summary>
    private static void ValidateExists(JsonNode? node, RecordType type, string at, List<DefinitionFieldError> errors)
    {
        if (node is not JsonObject e) { errors.WrongType(at, "exists is { model, match, user, where }."); return; }
        errors.ExpectOnly(e, CatalogInputs.Of("exists"), at, "a property of exists");
        // the member is a model (slug names) or a mapped entity of the database (property names, checked when the type is bound: a missing one gives no row)
        var entity = e["entity"] is not null;
        bool IsMemberName(string? name) => entity ? RecordSql.FieldName.IsMatch(name ?? "") || RecordSql.IsProperty(name) : Slug.IsValid(name);
        if (entity == e["model"] is not null) errors.Required($"{at}/model", "exists names the member model as module.model, or a platform entity as entity.");
        else if (entity ? !RecordSql.IsProperty(Str(e["entity"])) : !IsModelName(e["model"]))
            errors.Required($"{at}/{(entity ? "entity" : "model")}", entity ? "entity names a platform entity (its class name)."
                : "model names the member model as module.model.");
        if (e["match"] is not JsonObject match || match.Count is 0 or > MaxMatch)
            errors.WrongType($"{at}/match", $"match is 1 to {MaxMatch} entries {{ member field: field of this record }}.");
        else
            foreach (var (member, own) in match)
                if (!IsMemberName(member) || RecordFields.Of(type, Str(own)) is null)
                    errors.UnknownField($"{at}/match/{member}", "A match entry is { member field: field of this record }.");
        var userKeys = new[] { "user", "userId", "employee" }.Where(k => e[k] is not null).ToList();
        // a membership may name no user field when a where value is a user word ($userDepartment, $userEmployee, $userId): the member row is then picked by the
        // user's own value
        if (userKeys.Count > 1 || userKeys.Count == 0 && !AsksUserWord(e) || userKeys.Count == 1 && !IsMemberName(Str(e[userKeys[0]])))
            errors.Required($"{at}/user", "One of user (the user name), userId or employee names the member's user field.");
        if (e["where"] is { } whereNode
            && (whereNode is not JsonObject memberWhere || memberWhere.Any(w => !IsMemberName(w.Key) || w.Value is JsonObject or JsonArray)))
            errors.WrongType($"{at}/where", "where is { member field: value }.");
    }

    /// <summary>The user words a membership's where may hold: the value is the signed-in user's employee, id or department.</summary>
    public static readonly IReadOnlyCollection<string> UserWords = ["$userEmployee", "$userId", "$userDepartment"];

    private static bool AsksUserWord(JsonObject exists) => (exists["where"] as JsonObject ?? []).Any(w => Str(w.Value) is { } word && UserWords.Contains(word));

    /// <summary>
    /// the start check of the memberships of <paramref name="type"/>'s row access: the member model exists among <paramref name="types"/> and has the match,
    /// user and where fields (a missing one would give no row; it is reported, not hidden).
    /// </summary>
    public static IEnumerable<string> Problems(RecordType type, IReadOnlyDictionary<string, RecordType> types)
    {
        foreach (var rule in type.RowAccess ?? [])
        {
            if (rule.Where?[Exists] is not JsonObject e || e["entity"] is not null) continue;   // an entity membership is resolved when bound
            var what = $"{(type.IsModel ? "model" : "record-type")} {type.Key}: rowAccess exists";
            var modelKey = Str(e["model"]) ?? "";
            if (!types.TryGetValue(modelKey, out var member))
            {
                yield return $"{what} names '{modelKey}', which is not a model.";
                continue;
            }
            var user = Str(e["user"] ?? e["userId"] ?? e["employee"]);
            var names = (e["match"] as JsonObject ?? []).Select(m => m.Key).Concat(string.IsNullOrEmpty(user) ? [] : [user])
                .Concat((e["where"] as JsonObject ?? []).Select(w => w.Key));
            foreach (var name in names.Where(n => RecordFields.Of(member, n) is null).Distinct(StringComparer.Ordinal))
                yield return $"{what}: '{name}' is not a field of {modelKey}.";
        }
    }

    /// <summary>The column of a field of a model by its name (null for a name it cannot have); An adopted model reads the entity's columns.</summary>
    internal static Func<string?, string?> ModelColumns(string modelKey)
    {
        var adopted = ModelAdoptions.TableOf(modelKey);
        return name => !Slug.IsValid(name) ? null : adopted is not null ? adopted.Columns.GetValueOrDefault(name!) : ModelSql.Name(name!);
    }
}
