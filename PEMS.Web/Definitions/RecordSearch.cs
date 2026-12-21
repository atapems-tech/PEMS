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

// SCRUM-1250 (E11 of the MOC pilot): a search may also name the field the search's project narrows by ("project": "project", a lookup or number field: with a project chosen only its rows are
// found) and several sub-label fields ("subLabel": ["title", "risk-level", "status"]: their texts joined by " — ", a choice or status shown by its title), so a module's own search provider is
// no longer needed.

/// <summary>The search input of a record type: the text fields searched, the label and sub-label of a hit, a fixed filter, the local page a hit opens ({id}) and the group title.</summary>
public sealed record RecordSearchSpec(IReadOnlyList<string> Fields, string? Label, string? SubLabel, JsonObject? Where, string Url, TranslatableText? Title)
{
    /// <summary>SCRUM-1250 (E11): the sub-label fields of the list form of <c>subLabel</c>, in order (null for one field or none, <see cref="SubLabel"/>).</summary>
    public IReadOnlyList<string>? SubLabels { get; init; }

    /// <summary>SCRUM-1250 (E11): the field the project of a search narrows by (a lookup or number field); null = the project is not used.</summary>
    public string? Project { get; init; }

    /// <summary>SCRUM-1250: the weight of each searched field in the score of a hit (the same order as <see cref="Fields"/>); null = the score comes from the label and the sub-label only.</summary>
    public IReadOnlyList<double>? Weights { get; init; }

    /// <summary>SCRUM-1250: the label field by language (<c>"label": { "fa": "title-fa", "en": "title" }</c>), for a model that keeps one column per language; null = <see cref="Label"/> in every language.</summary>
    public IReadOnlyDictionary<string, string>? LabelBy { get; init; }

    /// <summary>SCRUM-1250: the sub-label field by language (the object form of <c>subLabel</c>); null = <see cref="SubLabel"/> in every language.</summary>
    public IReadOnlyDictionary<string, string>? SubLabelBy { get; init; }

    /// <summary>SCRUM-1250: the icon (a bootstrap-icons class) shown beside the hits of this record type; null = the icon of the record group.</summary>
    public string? Icon { get; init; }

    /// <summary>SCRUM-1250: the label field of <paramref name="language"/> (fa, en).</summary>
    public string? LabelIn(string language) => LabelBy is { } by && by.TryGetValue(language, out var f) ? f : Label;

    /// <summary>SCRUM-1250: the sub-label field of <paramref name="language"/> when the sub-label is one field.</summary>
    public string? SubLabelIn(string language) => SubLabelBy is { } by && by.TryGetValue(language, out var f) ? f : SubLabel;
}

public static class RecordSearch
{
    public const int MaxFields = 10;

    /// <summary>SCRUM-1250 (E11): the most fields of the list form of <c>subLabel</c>, and the text that joins their values.</summary>
    public const int MaxSubLabels = 5;
    public const string SubLabelJoin = " — ";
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
        var subLabels = o["subLabel"] is JsonArray subList ? subList.Select(EntityJson.Str).OfType<string>().ToList() : null;   // SCRUM-1250 (E11)
        var labelBy = ByLanguage(o["label"]);
        var subLabelBy = ByLanguage(o["subLabel"]);
        return new RecordSearchSpec(fields, (labelBy is null ? EntityJson.Str(o["label"]) : labelBy.GetValueOrDefault("en") ?? labelBy.Values.First()) ?? titleField ?? fields[0], subLabels is null ? (subLabelBy is null ? EntityJson.Str(o["subLabel"]) : subLabelBy.GetValueOrDefault("en") ?? subLabelBy.Values.First()) : subLabels.FirstOrDefault(), o["where"] is JsonObject w ? (JsonObject)w.DeepClone() : null, url, title)
        {
            SubLabels = subLabels is { Count: > 0 } ? subLabels : null,
            Project = EntityJson.Str(o["project"]),
            LabelBy = labelBy,
            SubLabelBy = subLabelBy,
            Icon = EntityJson.Str(o["icon"]),
            Weights = o["weights"] is JsonArray w8 && w8.Count == fields.Count ? w8.Select(n => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : 0).ToList() : null,
        };
    }

    /// <summary>SCRUM-1250: the object form <c>{ "fa": field, "en": field }</c> of <c>label</c> / <c>subLabel</c>; null for the one-field form.</summary>
    private static IReadOnlyDictionary<string, string>? ByLanguage(JsonNode? node)
        => node is JsonObject o ? o.Select(p => (p.Key, Field: EntityJson.Str(p.Value))).Where(p => p.Field is not null).ToDictionary(p => p.Key, p => p.Field!, StringComparer.Ordinal) is { Count: > 0 } d ? d : null : null;

    private static readonly System.Text.RegularExpressions.Regex Slot = new(@"\{([A-Za-z][A-Za-z0-9-]*)(\|url)?\}", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>SCRUM-1250: the fields a hit address names besides {id}: <c>{field}</c> (the row's value) and <c>{field|url}</c> (the value escaped for an address).</summary>
    public static IReadOnlyList<string> UrlFields(string url) => Slot.Matches(url).Select(m => m.Groups[1].Value).Where(n => n != "id").Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The definition check of <c>search</c>; <paramref name="type"/> is the record type parsed from the same payload.</summary>
    public static void Validate(JsonNode? node, RecordType type, List<DefinitionFieldError> errors)
    {
        if (node is null) return;
        if (node is not JsonObject o) { errors.Add(new("/search", "wrong-type", "Def_Err_Type", "search is an object { fields, label, subLabel, where, url, title, project, weights }.")); return; }
        foreach (var p in o)
            if (p.Key is not ("fields" or "label" or "subLabel" or "where" or "url" or "title" or "project" or "weights" or "icon")) errors.Add(new($"/search/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of search."));
        // SCRUM-1250 (E11): subLabel may list 1 to MaxSubLabels fields; project names a lookup or number field
        if (o["subLabel"] is JsonArray subLabels)
        {
            if (subLabels.Count is 0 or > MaxSubLabels) errors.Add(new("/search/subLabel", "wrong-type", "Def_Err_Type", $"search.subLabel is a field or a list of 1 to {MaxSubLabels} fields."));
            for (var i = 0; i < subLabels.Count; i++)
                if (EntityJson.Str(subLabels[i]) is not { } subName || !(RecordFields.Of(type, subName) is not null || (RecordGridProvider.LabelSort(subName) is { } subVia && RecordFields.Of(type, subVia.Lookup) is { Type: "lookup" })))
                    errors.Add(new($"/search/subLabel/{i}", "unknown-field", "Def_Err_UnknownField", "search.subLabel lists fields of the record type, or lookup.property."));
        }
        if (o["project"] is { } projectNode && (EntityJson.Str(projectNode) is not { } projectName || RecordFields.Of(type, projectName) is not { Type: "lookup" or "number" }))
            errors.Add(new("/search/project", "unknown-field", "Def_Err_UnknownField", "search.project is a lookup or number field of the record type: the project a search is narrowed by."));
        if (o["fields"] is not JsonArray fields || fields.Count is 0 || fields.Count > MaxFields)
            errors.Add(new("/search/fields", "required", "Def_Err_Required", $"search.fields lists 1 to {MaxFields} text fields that are searched."));
        else
            for (var i = 0; i < fields.Count; i++)
                if (EntityJson.Str(fields[i]) is not { } name || !(RecordFields.Of(type, name) is { IsText: true } || (RecordGridProvider.LabelSort(name) is { } via && RecordFields.Of(type, via.Lookup) is { Type: "lookup" })))
                    errors.Add(new($"/search/fields/{i}", "unknown-field", "Def_Err_UnknownField", "A searched field is a text field of the record type, or lookup.property: a property of the row a lookup field points to."));
        // SCRUM-1250: weights = one positive number per searched field, in the order of fields
        if (o["weights"] is { } weights && !(weights is JsonArray list && o["fields"] is JsonArray searchedFields && list.Count == searchedFields.Count && list.All(n => n is JsonValue v && v.TryGetValue<double>(out var d) && d is > 0 and <= 10)))
            errors.Add(new("/search/weights", "wrong-type", "Def_Err_Type", "search.weights lists one number above 0 (up to 10) for each field of search.fields, in the same order."));
        // SCRUM-1250: label and subLabel may name one field per language ({ "fa": field, "en": field })
        foreach (var k in new[] { "label", "subLabel" })
            if (o[k] is JsonObject byLanguage)
            {
                foreach (var (lang, fieldNode) in byLanguage)
                    if (lang is not ("fa" or "en") || EntityJson.Str(fieldNode) is not { } langField || RecordFields.Of(type, langField) is null)
                        errors.Add(new($"/search/{k}/{lang}", "unknown-field", "Def_Err_UnknownField", $"search.{k} by language names a field of the record type for fa and en."));
            }
        if (o["icon"] is { } iconNode && (EntityJson.Str(iconNode) is not { } icon || !System.Text.RegularExpressions.Regex.IsMatch(icon, "^bi-[a-z0-9-]{1,60}$")))
            errors.Add(new("/search/icon", "wrong-type", "Def_Err_Type", "search.icon is a bootstrap-icons class, for example bi-life-preserver."));
        foreach (var k in new[] { "label", "subLabel" })
            if (o[k] is { } n && n is not JsonArray && n is not JsonObject && (EntityJson.Str(n) is not { } name || RecordFields.Of(type, name) is null))
                errors.Add(new($"/search/{k}", "unknown-field", "Def_Err_UnknownField", $"search.{k} is a field of the record type."));
        // SCRUM-1260: a model's hit opens its detail /m/x/{id} when url is left out
        if ((o["url"] is not null || !type.IsModel) && (EntityJson.Str(o["url"]) is not { } url || !url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.Contains('\\') || System.Text.RegularExpressions.Regex.IsMatch(url, @"^/\{(?!id\})[^|}]*\}") || !(url.Contains("{id}", StringComparison.Ordinal) || UrlFields(url).Any(f => RecordFields.Of(type, f) is not null)) || UrlFields(url).Any(f => RecordFields.Of(type, f) is null) || url.Length > 300))
            errors.Add(new("/search/url", "required", "Def_Err_Required", "search.url is a local address with {id} or {field} of the record type ({field|url} escaped; a raw {field} may not be the first part of the address, where a value could turn it into //host), for example /p/x-view?id={id}."));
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

    /// <summary>
    /// SCRUM-1250 (E11): the titles a sub-label field shows for its values, by field: a choice's own choices and a status's workflow statuses (the model's flow <c>m.x</c>), in
    /// <paramref name="culture"/>; other fields are not listed and show their value.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> SubLabelTitlesAsync(IServiceProvider services, RecordType type, IReadOnlyList<string> fields, string culture, CancellationToken ct)
    {
        var titles = new Dictionary<string, IReadOnlyDictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var name in fields.Distinct(StringComparer.Ordinal))
        {
            if (type.Field(name) is not { } field) continue;
            if (field.Type == "choice" && field.Choices is { } choices)
                titles[name] = choices.GroupBy(c => c.Slug, StringComparer.Ordinal).ToDictionary(g => g.Key, g => (object?)g.First().Title(culture), StringComparer.Ordinal);
            else if (field.Type == "status" && type.IsModel)
                titles[name] = RecordLookups.StatusLabels((await services.GetRequiredService<IDefinitionStore>().GetPublishedAsync("workflow", type.Key, "core", ct))?.PayloadJson, culture);
        }
        return titles;
    }

    /// <summary>SCRUM-1250 (E11): the sub-label of a hit: the shown text of each field's value (its title when <paramref name="titles"/> has one), the empty ones left out, joined by <see cref="SubLabelJoin"/>.</summary>
    public static string SubLabelText(IReadOnlyList<string> fields, IReadOnlyList<object?> values, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>> titles)
    {
        var parts = new List<string>();
        for (var i = 0; i < fields.Count && i < values.Count; i++)
        {
            var shown = titles.TryGetValue(fields[i], out var byValue) ? RecordLookups.Labelled(values[i], byValue) : values[i];
            if (EntityJson.Show(shown) is { Length: > 0 } text && !string.IsNullOrWhiteSpace(text)) parts.Add(text);
        }
        return string.Join(SubLabelJoin, parts);
    }

    /// <summary>The address of a hit: {id} replaced by the row id.</summary>
    public static string Url(RecordSearchSpec spec, int id) => spec.Url.Replace("{id}", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>SCRUM-1250: the address of a hit whose address also names fields: <paramref name="values"/> holds the row's text of each field of <see cref="UrlFields"/>.</summary>
    public static string Url(RecordSearchSpec spec, int id, IReadOnlyDictionary<string, string> values)
        => Slot.Replace(Url(spec, id), m => values.TryGetValue(m.Groups[1].Value, out var v) ? (m.Groups[2].Success ? Uri.EscapeDataString(v) : v) : m.Value);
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
        var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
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
                // SCRUM-1250: "lookup.property" searches a property of the row a lookup field points to (as a grid's quick search does); the SQL value of each searched field is kept for the weights
                var searchedVia = new List<string>();
                var valueOf = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var name in spec.Fields)
                {
                    if (RecordGridProvider.LabelSort(name) is { } via && !hidden.Contains(via.Lookup) && await RecordGridProvider.SearchViaSqlAsync(services, type, via.Lookup, via.Field, roles, ct) is { } viaSql) { searchedVia.Add(viaSql); valueOf[name] = viaSql; }
                    else if (searched.Contains(name)) valueOf[name] = RecordSql.Column(type, name);
                }
                if (searched.Count + searchedVia.Count == 0) continue;
                var parameters = new List<object?>();
                var filter = new RecordFilter(type, parameters);
                RecordRowAccess.Apply(filter, await RecordRowAccess.BindAsync(services, type, roles, ct), roles, userName);   // SCRUM-1005; SCRUM-1324 (G-RA): bound to the reader (permission rules, entity memberships, grant)
                filter.Add(RecordSql.Sys(type, "isActive") + " = 1");
                filter.Fixed(spec.Where, userName);
                filter.Search(term, searched, searchedVia);
                // SCRUM-1250 (E11): the project of the search narrows the rows by the field the search names (as the module providers did); without one the project is not used
                if (projectId.HasValue && spec.Project is { } projectField && RecordFields.Of(type, projectField) is not null)
                    filter.Add($"{RecordSql.Column(type, projectField)} = {filter.Param(projectId.Value)}");
                // SCRUM-1250: a sub-label may be "lookup.property" (a property of the row a lookup field points to)
                var viaShown = new Dictionary<string, string>(StringComparer.Ordinal);
                var labelName = spec.LabelIn(language);   // SCRUM-1250: the field of the reader's language
                var subLabelName = spec.SubLabelIn(language);
                var urlFields = RecordSearch.UrlFields(spec.Url);
                foreach (var name in (spec.SubLabels ?? [subLabelName]).Append(labelName).OfType<string>())
                    if (RecordGridProvider.LabelSort(name) is { } subVia && !hidden.Contains(subVia.Lookup) && await RecordGridProvider.SearchViaSqlAsync(services, type, subVia.Lookup, subVia.Field, roles, ct) is { } subSql) viaShown[name] = subSql;
                string Shown(string? name) => name is null || hidden.Contains(name) ? "NULL" : viaShown.GetValueOrDefault(name) ?? (RecordGridProvider.LabelSort(name) is null ? RecordFields.Shown(type, name, culture) : "NULL");
                var label = Shown(labelName ?? spec.Fields[0]);
                var subs = new List<string?>();
                if (spec.SubLabels is { } many) subs.AddRange(many); else subs.Add(subLabelName);
                var subNames = subs.Select((_, i) => "sub" + i.ToString(CultureInfo.InvariantCulture)).ToList();
                var idColumn = RecordSql.Sys(type, "id");
                // SCRUM-1250: with weights each searched field is read too, so the score counts where the text was found
                var weighted = spec.Weights is { } weights ? spec.Fields.Select((f, i) => (Name: f, Weight: weights[i], Sql: valueOf.GetValueOrDefault(f))).Where(w => w.Sql is not null).ToList() : null;
                var weightNames = weighted?.Select((_, i) => "w" + i.ToString(CultureInfo.InvariantCulture)).ToList() ?? [];
                var weightColumns = weighted is null ? "" : ", " + string.Join(", ", weighted.Select(w => w.Sql));
                var urlNames = urlFields.Select((_, i) => "u" + i.ToString(CultureInfo.InvariantCulture)).ToList();   // SCRUM-1250: the fields the address names
                var urlColumns = urlFields.Count == 0 ? "" : ", " + string.Join(", ", urlFields.Select(Shown));
                var sql = $"SELECT TOP ({RecordSearch.MaxRowsPerType}) {idColumn}, {label}, {string.Join(", ", subs.Select(Shown))}{weightColumns}{urlColumns} FROM {RecordSql.Quoted(type.Key)}{filter.Sql} ORDER BY {idColumn} DESC;";
                var rows = await RecordDb.RowsAsync(db, sql, parameters, ["id", "label", .. subNames, .. weightNames, .. urlNames], ct);
                var group = spec.Title?.Resolve(CultureInfo.CurrentUICulture);
                var titles = spec.SubLabels is null ? null : await RecordSearch.SubLabelTitlesAsync(services, type, spec.SubLabels, culture, ct);
                foreach (var row in rows)
                {
                    var id = Convert.ToInt32(row["id"], CultureInfo.InvariantCulture);
                    var text = EntityJson.Show(row["label"]);
                    var subText = titles is null ? EntityJson.Show(row[subNames[0]]) : RecordSearch.SubLabelText(spec.SubLabels!, subNames.Select(n => row[n]).ToList(), titles);
                    var score = weighted is null ? SearchScoring.ComputeWeightedScore(term, (text, 1.0), (subText, 0.6))
                        : SearchScoring.ComputeWeightedScore(term, weighted.Select((w, i) => (EntityJson.Show(row[weightNames[i]]), w.Weight)).ToArray());
                    hits.Add(new GlobalSearchResultItemDto
                    {
                        EntityType = EntityType,
                        Id = id,
                        Label = text,
                        HighlightedLabel = SearchScoring.Highlight(text, term),
                        SubLabel = string.Join(" · ", new[] { group, subText }.Where(s => !string.IsNullOrWhiteSpace(s))),
                        Url = urlFields.Count == 0 ? RecordSearch.Url(spec, id) : RecordSearch.Url(spec, id, urlFields.Select((f, i) => (f, v: EntityJson.Show(row[urlNames[i]]))).ToDictionary(x => x.f, x => x.v, StringComparer.Ordinal)),
                        Icon = spec.Icon,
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
