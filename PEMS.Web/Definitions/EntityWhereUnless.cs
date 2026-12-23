using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1250 (ERP round 1): conditions of an entity grid (<see cref="EntityGridProvider"/>) that hold only while the request does NOT give a parameter: the list a page shows before the
/// user picks a value. <c>"where": { "IsActive": true, "Status": "param:status?" }, "whereUnless": { "status": { "Status": { "in": ["Open", "Assigned"] } } }</c> shows the open and
/// assigned rows until the request names a status (<c>f.status=Closed</c>), and then the rows of that status. The name is a parameter of the request, read as <c>param:</c> is (the
/// equality filter of that name); its value is a fixed where of the entity grammar without parameters. While the parameter is missing or blank its entries are added to the where, in
/// place of an entry of the same name (the optional parameter the request did not give). 1 to 5 parameters.
/// </summary>
public static class EntityWhereUnless
{
    public const string Key = "whereUnless";
    public const int Max = 5;
    private static readonly Regex ParameterName = new("^[A-Za-z][A-Za-z0-9]{0,40}$", RegexOptions.Compiled);

    private static JsonObject? Parse(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>The checks of <c>whereUnless</c>: an object of 1 to 5 parameter names, each with a fixed where of the entity (no parameter inside).</summary>
    public static IEnumerable<DefinitionFieldError> Validate(EntityRegistration entity, JsonObject parameters, EntityCatalog? catalog)
    {
        if (parameters[Key] is not { } node) yield break;
        if (node is not JsonObject unless || unless.Count is 0 or > Max)
        {
            yield return new("/" + Key, "wrong-type", "Def_Err_Type", $"whereUnless is an object of 1 to {Max} request parameters, each with the where that holds while the request does not give it.");
            yield break;
        }
        foreach (var (name, inner) in unless)
        {
            var at = $"/{Key}/{name}";
            if (!ParameterName.IsMatch(name) || inner is not JsonObject conditions || conditions.Count == 0)
            {
                yield return new(at, "wrong-type", "Def_Err_Type", "An entry of whereUnless is a request parameter name with a where of at least one condition.");
                continue;
            }
            if (EntityFilters.HasParam(conditions))
            {
                yield return new(at, "wrong-type", "Def_Err_Type", "The where of a whereUnless entry takes no parameter: it holds while the request gives none.");
                continue;
            }
            foreach (var error in EntityFilters.Validate(entity, conditions, at, catalog)) yield return error;
        }
    }

    /// <summary>The entry names the inner wheres read (for the rights check of what a source reads), from the parameter as a request carries it.</summary>
    public static IEnumerable<string> Names(string? unlessJson)
        => Parse(unlessJson)?.Select(entry => entry.Value).OfType<JsonObject>().SelectMany(conditions => EntityFilters.EntryNames(conditions)).ToList() ?? [];

    /// <summary>
    /// The where with the entries of every parameter the request does not give (<paramref name="given"/> answers null or blank for it); the where itself when there is nothing to add.
    /// Call it after the parameters of the where are bound, so an optional parameter that was not given has already left its entry.
    /// </summary>
    public static string? Apply(string? whereJson, string? unlessJson, Func<string, string?> given)
    {
        if (Parse(unlessJson) is not { Count: > 0 } unless) return whereJson;
        var where = Parse(whereJson) ?? new JsonObject();
        var changed = false;
        foreach (var (name, inner) in unless)
        {
            if (inner is not JsonObject conditions || !string.IsNullOrWhiteSpace(given(name))) continue;
            foreach (var (field, condition) in conditions) where[field] = condition?.DeepClone();
            changed = true;
        }
        return changed ? where.ToJsonString() : whereJson;
    }
}
