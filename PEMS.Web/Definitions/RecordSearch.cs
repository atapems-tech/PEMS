using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Application.DTOs;
using PEMS.Application.Grids;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;
using PEMS.Shared.Search;
using PEMS.UI.Abstractions;

namespace PEMS.Web.Definitions;

// SCRUM-1014 (ADR-0017, guideline 10): a record type declares that its rows are found by the existing search (the command palette and the search page, ISearchableEntityProvider), so a module made of
// definitions reaches the search without a provider class of its own:
//   "search": { "fields": ["title", "titleFa", "keywords"], "label": "title", "subLabel": "code", "where": { "itemStatus": "Published" }, "url": "/p/km-bank-view?id={id}",
//               "title": { "fa": "بانک دانش", "en": "Knowledge bank" } }
// The rows are read live, not copied into an index: every search applies the record type's read permission and roles (and the grants of the definition), its rowAccess (SCRUM-1005), active rows
// only and the fixed where, so a row that is unpublished, deactivated or confidential for the reader is never found, whatever path changed it (a form, a workflow, record.createFrom, reference data).

/// <summary>The search input of a record type: the text fields searched, the label and sub-label of a hit, a fixed filter, the local page a hit opens ({id}) and the group title.</summary>
public sealed record RecordSearchSpec(IReadOnlyList<string> Fields, string? Label, string? SubLabel, JsonObject? Where, string Url, TranslatableText? Title);

public static class RecordSearch
{
    public const int MaxFields = 10;
    public const int MaxRowsPerType = 50;

    /// <summary>The search input of a valid payload; null when the record type declares none. SCRUM-1260: <paramref name="defaultUrl"/> is the address a hit opens when <c>url</c> is left out (a model's detail).</summary>
    public static RecordSearchSpec? Parse(JsonNode? node, string? titleField, string? defaultUrl = null)
    {
        if (node is not JsonObject o || (EntityJson.Str(o["url"]) ?? defaultUrl) is not { } url) return null;
        var fields = (o["fields"] as JsonArray ?? []).Select(EntityJson.Str).OfType<string>().ToList();
        if (fields.Count == 0) return null;
        TranslatableText? title = null;
        if (o["title"] is JsonObject t && EntityJson.Str(t["en"]) is { } en)
            title = TranslatableText.Of(("en", en), ("fa", EntityJson.Str(t["fa"]) ?? en));
        return new RecordSearchSpec(fields, EntityJson.Str(o["label"]) ?? titleField ?? fields[0], EntityJson.Str(o["subLabel"]), o["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null, url, title);
    }

    /// <summary>The definition check of <c>search</c>; <paramref name="type"/> is the record type parsed from the same payload.</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/search", "wrong-type", "Def_Err_Type", "search is an object { fields, label, subLabel, where, url, title }.")); return; }
        foreach (var p in o)
            if (p.Key is not ("fields" or "label" or "subLabel" or "where" or "url" or "title")) errors.Add(new($"/search/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of search."));
        if (o["fields"] is not JsonArray fields || fields.Count is 0 || fields.Count > MaxFields)
            errors.Add(new("/search/fields", "required", "Def_Err_Required", $"search.fields lists 1 to {MaxFields} text fields that are searched."));
        else
            for (var i = 0; i < fields.Count; i++)
                if (EntityJson.Str(fields[i]) is not { } name || RecordFields.Of(type, name) is not { IsText: true })
                    errors.Add(new($"/search/fields/{i}", "unknown-field", "Def_Err_UnknownField", "A searched field is a text field of the record type."));
        foreach (var k in new[] { "label", "subLabel" })
            if (o[k] is { } n && (EntityJson.Str(n) is not { } name || RecordFields.Of(type, name) is null))
                errors.Add(new($"/search/{k}", "unknown-field", "Def_Err_UnknownField", $"search.{k} is a field of the record type."));
        // SCRUM-1260: a model's hit opens its detail /m/x/{id} when url is left out
        if ((o["url"] is not null || !type.IsModel) && (EntityJson.Str(o["url"]) is not { } url || !url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\') || !url.Contains("{id}", StringComparison.Ordinal) || url.Length > 300))
            errors.Add(new("/search/url", "required", "Def_Err_Required", "search.url is a local address with {id}, for example /p/x-view?id={id}."));
        if (o["title"] is { } title) DataSourceDefinitionKind.CheckLabel(title, "/search/title", errors);
        if (o["where"] is null) return;
        if (o["where"] is not JsonObject where) { errors.Add(new("/search/where", "wrong-type", "Def_Err_Type", "search.where is an object: field to value.")); return; }
        foreach (var (name, value) in where)
        {
            if (RecordFields.Of(type, name) is not { } field) { errors.Add(new($"/search/where/{name}", "unknown-field", "Def_Err_UnknownField", $"'{name}' is not a field of the record type.")); continue; }
            if (value is JsonObject or JsonArray || (value is not null && EntityJson.Str(value) is not "$user" && RecordValues.Convert(field, EntityJson.Str(value) ?? value.ToJsonString(), null) is EntityJson.NotConvertible))
                errors.Add(new($"/search/where/{name}", "wrong-type", "Def_Err_Type", "A value of search.where is a value of the field, \"$user\" or null."));
        }
    }

    /// <summary>The address of a hit: {id} replaced by the row id.</summary>
    public static string Url(RecordSearchSpec spec, int id) => spec.Url.Replace("{id}", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

/// <summary>
/// SCRUM-1014: the rows of every record type that declares <c>search</c>, in the existing global search. The central check lets any signed-in user ask; the provider itself answers only from record
/// types the user may read, with their row access, active rows and fixed filter, so it is never wider than the record grid of the same type.
/// </summary>
public sealed class RecordSearchProvider(IServiceProvider services, ICurrentUserContext currentUser, IHttpContextAccessor? http = null) : ISearchableEntityProvider
{
    private static string T(string fa, string en) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    public string EntityType => "Record";
    public string DisplayName => T("رکوردهای ماژول‌ها", "Module records");
    public SearchAccessRule Access => SearchAccessRule.AnyUser(rowScope: "read permission, rowAccess, active rows and the search.where of each record type");

    public async Task<(List<GlobalSearchResultItemDto> Items, int TotalCount)> SearchAsync(string query, int page, int pageSize, int? projectId)
    {
        var term = query?.Trim() ?? "";
        if (term.Length < 2 || !currentUser.UserId.HasValue) return (new List<GlobalSearchResultItemDto>(), 0);
        var ct = http?.HttpContext?.RequestAborted ?? CancellationToken.None;
        var roles = currentUser.Roles;
        var userName = http?.HttpContext?.User.Identity?.Name;
        var culture = CultureInfo.CurrentUICulture.Name;
        var db = services.GetRequiredService<PEMSDbContext>();
        var hits = new List<GlobalSearchResultItemDto>();

        var registry = services.GetRequiredService<RecordTypeRegistry>();
        foreach (var type in (await registry.AllAsync(ct)).Concat(await registry.ModelsAsync(ct)))   // SCRUM-1260: the models [m].[x] that declare search too
        {
            if (type.Search is not { } spec) continue;
            if (!await RecordAccess.CanReadAsync(services, type, roles, ct)) continue;
            try
            {
                // SCRUM-1263: a field the reader may not read is not searched and shows nothing
                var hidden = type.HiddenFrom(roles);
                var searched = spec.Fields.Where(f => !hidden.Contains(f) && RecordFields.Of(type, f) is { IsText: true }).ToList();
                if (searched.Count == 0) continue;
                var parameters = new List<object?>();
                var filter = new RecordFilter(type, parameters);
                RecordRowAccess.Apply(filter, await RecordRowAccess.BindAsync(services, type, roles, ct), roles, userName);   // SCRUM-1005; SCRUM-1324 (G-RA): bound to the reader (permission rules, entity memberships, grant)
                filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
                filter.Fixed(spec.Where, userName);
                filter.Search(term, searched);
                string Shown(string? name) => name is null || hidden.Contains(name) ? "NULL" : RecordFields.Shown(type, name, culture);
                var label = Shown(spec.Label ?? spec.Fields[0]);
                var sub = Shown(spec.SubLabel);
                var idColumn = RecordSql.Sys(type, "id");
                var sql = $"SELECT TOP ({RecordSearch.MaxRowsPerType}) {idColumn}, {label}, {sub} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {idColumn} DESC;";
                var rows = await RecordDb.RowsAsync(db, sql, parameters, ["id", "label", "sub"], ct);
                var group = spec.Title?.Resolve(CultureInfo.CurrentUICulture);
                foreach (var row in rows)
                {
                    var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
                    var text = EntityJson.Show(row["label"]);
                    var subText = EntityJson.Show(row["sub"]);
                    var score = SearchScoring.ComputeWeightedScore(term, (text, 1.0), (subText, 0.6));
                    hits.Add(new GlobalSearchResultItemDto
                    {
                        EntityType = EntityType,
                        Id = id,
                        Label = text,
                        HighlightedLabel = SearchScoring.Highlight(text, term),
                        SubLabel = string.Join(" · ", new[] { group, subText }.Where(s => !string.IsNullOrWhiteSpace(s))),
                        Url = RecordSearch.Url(spec, id),
                        Score = Math.Max(score, 1),   // matched in a searched field that is not the label
                    });
                }
            }
            catch (Exception ex) when (ex is GridQueryException or System.Data.Common.DbException)
            {
                // a record type whose table or fields are not set up yet answers nothing; the start-up log already names it
            }
        }

        var ordered = hits.OrderByDescending(h => h.Score).ThenBy(h => h.Label, StringComparer.CurrentCulture).ToList();
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        return (ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), ordered.Count);
    }
}
