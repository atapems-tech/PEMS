using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

// SCRUM-985 (ADR-0017): help and reference procedures of a module as definitions, instead of the C# HelpContentSeeder. A help-article definition is one article of the Help Center in fa and en (title,
// summary, body, keywords), with its category, type, help key, roles, order and related articles. HelpArticleApplier writes it at start by the rule of the platform lists (ReferenceDataSync.Plan, list
// "help-article", row key = article code): a new article is added; a product article nobody edited is updated; an article the customer edited or wrote is never overwritten (the difference is logged); an
// article the product stopped shipping is unpublished, never deleted. The body is rich text and goes through the same sanitizer as an article written in the Help Center.

/// <summary>The <c>help-article</c> definition kind: <c>{ "code": "TL-PROC-01", "category": "tool-loans", "categoryTitle": { fa, en }, "type": "Workflow", "helpKey": null, "order": 1, "roles": [],
/// "title": { fa, en }, "summary": { fa, en }, "body": { fa, en }, "keywords": { fa, en }, "related": ["TL-PROC-02"] }</c>. SCRUM-1137: optional "categoryOrder" (the order of a category the applier creates) and
/// "visuals" ([ { "type", "order", "sourceModule", "sourceCategory", "definition": { Nodes, Edges }, "caption": { fa, en }, "legend": { fa, en }, "accessibility": { fa, en } } ]). SCRUM-1232: or a bundle of one category, see <see cref="Articles"/>.</summary>
public sealed class HelpArticleKind : IDefinitionKind
{
    public static readonly Regex Code = new("^[A-Za-z0-9]+([._-][A-Za-z0-9]+)*$", RegexOptions.Compiled);
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "Module", "Page", "Field", "Action", "Workflow", "Faq", "Glossary", "Troubleshooting", "RoleGuide", "Concept", "DisciplineGuide", "StandardReference" };
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "$schema", "code", "category", "categoryTitle", "categoryIcon", "type", "helpKey", "order", "roles", "title", "summary", "body", "keywords", "related", "categoryOrder", "visuals", "standard" };
    private static readonly HashSet<string> StandardAllowed = new(StringComparer.Ordinal) { "identifier", "issuer", "edition", "url", "module", "applicability", "verification", "implementation", "evidence" };
    private static readonly HashSet<string> VisualAllowed = new(StringComparer.Ordinal) { "type", "order", "sourceModule", "sourceCategory", "definition", "caption", "legend", "accessibility" };

    public string Key => "help-article";

    /// <summary>SCRUM-1232: the properties of a bundle (one file per category of a module): the category once, then its articles.</summary>
    private static readonly HashSet<string> BundleAllowed = new(StringComparer.Ordinal) { "$schema", "category", "categoryTitle", "categoryIcon", "categoryOrder", "articles" };
    private static readonly string[] BundleShared = ["category", "categoryTitle", "categoryIcon", "categoryOrder"];

    /// <summary>
    /// SCRUM-1232: the articles of a payload. A payload is one article (<c>{ "code", ... }</c>) or a bundle <c>{ "category", "categoryTitle", "categoryIcon", "categoryOrder", "articles": [ { "code", ... } ] }</c>:
    /// each article of a bundle gets the category properties it does not set itself. Both shapes are valid, so a stored one-article definition keeps working.
    /// </summary>
    public static IReadOnlyList<JsonObject> Articles(JsonObject root)
    {
        if (root["articles"] is not JsonArray list) return [root];
        return list.OfType<JsonObject>().Select(item => WithShared(root, item)).ToList();
    }

    private static JsonObject WithShared(JsonObject bundle, JsonObject item)
    {
        var article = (JsonObject)item.DeepClone();
        foreach (var name in BundleShared) if (article[name] is null && bundle[name] is { } shared) article[name] = shared.DeepClone();
        return article;
    }

    /// <summary>True when the payload is a bundle of articles (SCRUM-1232).</summary>
    public static bool IsBundle(JsonObject root) => root["articles"] is JsonArray;

    public IReadOnlyList<DefinitionFieldError> Validate(string payloadJson, DefinitionLimits limits)
    {
        var errors = new List<DefinitionFieldError>();
        if (JsonNode.Parse(payloadJson) is not JsonObject root) return [new("", "wrong-type", "Def_Err_Type", "A help article is an object.")];
        if (!root.ContainsKey("articles")) { ValidateArticle(root, "", errors); return errors; }
        foreach (var p in root) if (!BundleAllowed.Contains(p.Key)) errors.Add(new("/" + p.Key, "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a bundle of help articles."));
        if (root["articles"] is not JsonArray items || items.Count == 0) { errors.Add(new("/articles", "wrong-type", "Def_Err_Type", "articles is a list of help articles (at least one).")); return errors; }
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not JsonObject) { errors.Add(new($"/articles/{i}", "wrong-type", "Def_Err_Type", "A help article is an object.")); continue; }
            var article = WithShared(root, (JsonObject)items[i]!);
            ValidateArticle(article, $"/articles/{i}", errors);
            if (EntityJson.Str(article["code"]) is { } code && !codes.Add(code)) errors.Add(new($"/articles/{i}/code", "duplicate-key", "Def_Err_Key", $"The code '{code}' is used by another article of this bundle."));
        }
        return errors;
    }

    private static void ValidateArticle(JsonObject root, string at0, List<DefinitionFieldError> errors)
    {
        foreach (var p in root) if (!Allowed.Contains(p.Key)) errors.Add(new($"{at0}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a help article."));
        if (EntityJson.Str(root["code"]) is not { } code || !Code.IsMatch(code) || code.Length > 80) errors.Add(new($"{at0}/code", "invalid-key", "Def_Err_Key", "code is the stable key of the article (letters, digits and . _ -, at most 80)."));
        if (EntityJson.Str(root["category"]) is not { } category || !Code.IsMatch(category) || category.Length > 50) errors.Add(new($"{at0}/category", "invalid-key", "Def_Err_Key", "category is the code of a Help Center category."));
        if (!Types.Contains(EntityJson.Str(root["type"]) ?? "")) errors.Add(new($"{at0}/type", "unknown-type", "Def_Err_Type", $"type is one of: {string.Join(", ", Types)}."));
        foreach (var text in new[] { "title", "summary", "body" }) DataSourceDefinitionKind.CheckLabel(root[text], $"{at0}/{text}", errors);
        foreach (var text in new[] { "keywords", "categoryTitle" }) if (root[text] is { } t) DataSourceDefinitionKind.CheckLabel(t, $"{at0}/{text}", errors);
        if (root["order"] is { } o && !(o is JsonValue ov && ov.TryGetValue<int>(out _))) errors.Add(new($"{at0}/order", "wrong-type", "Def_Err_Type", "order is a whole number."));
        if (root["roles"] is { } r && (r is not JsonArray roles || roles.Any(x => string.IsNullOrWhiteSpace(EntityJson.Str(x))))) errors.Add(new($"{at0}/roles", "wrong-type", "Def_Err_Type", "roles is a list of role names."));
        if (root["related"] is { } rel && (rel is not JsonArray related || related.Any(x => !Code.IsMatch(EntityJson.Str(x) ?? "")))) errors.Add(new($"{at0}/related", "wrong-type", "Def_Err_Type", "related is a list of article codes."));
        if (root["categoryOrder"] is { } co && !(co is JsonValue cov && cov.TryGetValue<int>(out _))) errors.Add(new($"{at0}/categoryOrder", "wrong-type", "Def_Err_Type", "categoryOrder is a whole number."));
        if (root["standard"] is { } std)   // SCRUM-1250 (wave 2d): the standard reference record behind a StandardReference article (replaces HelpKnowledgeSeeder)
        {
            if (std is not JsonObject so) errors.Add(new($"{at0}/standard", "wrong-type", "Def_Err_Type", "standard is an object: identifier, issuer, edition, url, module, applicability, verification, implementation, evidence."));
            else
            {
                foreach (var p in so) if (!StandardAllowed.Contains(p.Key)) errors.Add(new($"{at0}/standard/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a standard reference."));
                foreach (var name in new[] { "identifier", "issuer", "edition", "module", "applicability", "verification", "implementation" })
                    if (string.IsNullOrWhiteSpace(EntityJson.Str(so[name]))) errors.Add(new($"{at0}/standard/{name}", "required", "Def_Err_Required", $"{name} is required."));
                if (so["url"] is not null && (EntityJson.Str(so["url"]) is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))) errors.Add(new($"{at0}/standard/url", "wrong-type", "Def_Err_Type", "url, when given, is the official address (http or https)."));
            }
        }
        if (root["visuals"] is { } vs)
        {
            if (vs is not JsonArray visuals) errors.Add(new($"{at0}/visuals", "wrong-type", "Def_Err_Type", "visuals is a list."));
            else for (var i = 0; i < visuals.Count; i++)
            {
                var at = $"{at0}/visuals/{i}";
                if (visuals[i] is not JsonObject v) { errors.Add(new(at, "wrong-type", "Def_Err_Type", "A visual is an object.")); continue; }
                foreach (var p in v) if (!VisualAllowed.Contains(p.Key)) errors.Add(new($"{at}/{p.Key}", "unknown-property", "Def_Err_UnknownProperty", $"'{p.Key}' is not a property of a visual."));
                if (EntityJson.Str(v["type"]) is not { } type || !Code.IsMatch(type) || type.Length > 50) errors.Add(new($"{at}/type", "invalid-key", "Def_Err_Key", "type is the visual type (letters and digits, at most 50)."));
                if (v["order"] is { } vo && !(vo is JsonValue vov && vov.TryGetValue<int>(out _))) errors.Add(new($"{at}/order", "wrong-type", "Def_Err_Type", "order is a whole number."));
                if (v["definition"] is { } d && d is not JsonObject) errors.Add(new($"{at}/definition", "wrong-type", "Def_Err_Type", "definition is the diagram object (Nodes, Edges)."));
                DataSourceDefinitionKind.CheckLabel(v["caption"], $"{at}/caption", errors);
                DataSourceDefinitionKind.CheckLabel(v["accessibility"], $"{at}/accessibility", errors);
                if (v["legend"] is { } legend) DataSourceDefinitionKind.CheckLabel(legend, $"{at}/legend", errors);
            }
        }
    }

    public IReadOnlyList<DefinitionRef> References(string payloadJson)
        => JsonNode.Parse(payloadJson) is JsonObject root ? Articles(root).SelectMany(a => EntityJson.Names(a["related"])).Distinct(StringComparer.Ordinal).Select(c => new DefinitionRef("help-article", c, "related")).ToList() : [];

    /// <summary>The values the applier keeps and compares, by name (texts per language as title.fa, title.en ...).</summary>
    public static SortedDictionary<string, string?> Values(JsonObject root)
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal)
        {
            ["category"] = EntityJson.Str(root["category"]), ["type"] = EntityJson.Str(root["type"]), ["helpKey"] = EntityJson.Str(root["helpKey"]),
            ["order"] = root["order"] is JsonValue o && o.TryGetValue<int>(out var n) ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0",
            ["roles"] = root["roles"] is JsonArray r && r.Count > 0 ? string.Join(",", r.Select(EntityJson.Str).OfType<string>()) : null,
        };
        foreach (var text in new[] { "title", "summary", "body", "keywords" })
            foreach (var language in new[] { "fa", "en" })
                values[$"{text}.{language}"] = (root[text] as JsonObject)?[language] is { } v ? EntityJson.Str(v) : null;
        return values;
    }
}

public static class HelpArticleApplier
{
    public const string ListKey = "help-article";

    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("HelpArticleApplier");
        var db = services.GetRequiredService<PEMSDbContext>();
        var sanitizer = services.GetService<IRichTextSanitizerService>();
        var problems = new List<string>();
        var definitions = (await services.GetRequiredService<IDefinitionStore>().ListPublishedAsync(ListKey, "core", ct))
            .Select(d => JsonNode.Parse(d.PayloadJson) as JsonObject).OfType<JsonObject>()
            .SelectMany(r => HelpArticleKind.Articles(r).Select(a => (Article: a, Bundle: HelpArticleKind.IsBundle(r))))
            .Where(x => EntityJson.Str(x.Article["code"]) is not null).ToList();
        // SCRUM-1232: the shipped articles moved from one file each into bundles; the one-article System definitions already stored are not retired by the shipper,
        // so for the same code the bundle wins (otherwise the first one, as before)
        var byCode = definitions.GroupBy(x => EntityJson.Str(x.Article["code"])!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Bundle).First().Article, StringComparer.Ordinal);
        string? Clean(string? html) => html is null || sanitizer is null ? html : sanitizer.Sanitize(html);

        // the shipped values with the body as it will be stored (sanitized), so an unchanged article compares equal
        var shipped = byCode.Select(kv =>
        {
            var values = HelpArticleKind.Values(kv.Value);
            values["body.fa"] = Clean(values["body.fa"]); values["body.en"] = Clean(values["body.en"]);
            return new ShippedRow(kv.Key, DataOwners.Platform, values);
        }).ToList();
        var states = (await db.ReferenceDataRowStates.Where(s => s.ListKey == ListKey).ToListAsync(ct)).ToDictionary(s => s.RowKey, StringComparer.Ordinal);
        var codes = byCode.Keys.Concat(states.Keys).Distinct(StringComparer.Ordinal).ToList();
        var articles = await db.HelpArticles.Include(a => a.Translations).Include(a => a.Category).Where(a => codes.Contains(a.Code)).ToListAsync(ct);
        var stored = articles.Select(a =>
        {
            states.TryGetValue(a.Code, out var state);
            return new StoredRow(a.Code, state?.Owner ?? DataOwners.Application, StoredValues(a), state?.ShippedHash, a.IsPublished, state is not null);
        }).ToList();

        int added = 0, updated = 0, retired = 0;
        foreach (var step in ReferenceDataSync.Plan(shipped, stored))
        {
            var row = shipped.FirstOrDefault(s => s.Key == step.Key);
            switch (step.Action)
            {
                case RowAction.Insert:
                {
                    var article = new HelpArticle { Code = step.Key, IsPublished = true, CreatedDate = DateTime.Now, CreatedBy = "system" };
                    await WriteAsync(db, article, row!, byCode[step.Key], ct);
                    db.HelpArticles.Add(article);
                    db.ReferenceDataRowStates.Add(new ReferenceDataRowState { ListKey = ListKey, RowKey = step.Key, Owner = DataOwners.Platform, ShippedHash = ReferenceDataSync.Fingerprint(row!.Values), UpdatedAtUtc = DateTime.UtcNow });
                    added++;
                    break;
                }
                case RowAction.Update:
                {
                    var article = articles.First(a => a.Code == step.Key);
                    await WriteAsync(db, article, row!, byCode[step.Key], ct);
                    article.ModifiedDate = DateTime.Now; article.ModifiedBy = "system";
                    var state = states[step.Key];
                    state.ShippedHash = ReferenceDataSync.Fingerprint(row!.Values); state.UpdatedAtUtc = DateTime.UtcNow;
                    updated++;
                    break;
                }
                case RowAction.Unchanged:
                    if (!states.ContainsKey(step.Key)) db.ReferenceDataRowStates.Add(new ReferenceDataRowState { ListKey = ListKey, RowKey = step.Key, Owner = DataOwners.Platform, ShippedHash = ReferenceDataSync.Fingerprint(row!.Values), UpdatedAtUtc = DateTime.UtcNow });
                    break;
                case RowAction.UpstreamChanged:
                    problems.Add($"help-article {step.Key} was changed in the Help Center and is kept ({string.Join(", ", step.ChangedFields)}).");
                    break;
                case RowAction.Retire:
                    articles.First(a => a.Code == step.Key).IsPublished = false;
                    retired++;
                    break;
            }
        }
        await db.SaveChangesAsync(ct);

        // related articles by code: missing links are added, none is removed (an administrator may have linked more)
        var ids = await db.HelpArticles.Where(a => a.Code != null).ToDictionaryAsync(a => a.Code, a => a.HelpArticleId, ct);
        foreach (var (code, root) in byCode)
            foreach (var related in EntityJson.Names(root["related"]))
            {
                if (!ids.TryGetValue(code, out var from) || !ids.TryGetValue(related, out var to)) { problems.Add($"help-article {code}: the related article '{related}' does not exist."); continue; }
                if (!await db.HelpRelatedArticles.AnyAsync(x => x.HelpArticleId == from && x.RelatedHelpArticleId == to, ct)) db.HelpRelatedArticles.Add(new HelpRelatedArticle { HelpArticleId = from, RelatedHelpArticleId = to });
            }
        await db.SaveChangesAsync(ct);

        // SCRUM-1250 (wave 2d): the standard reference of a StandardReference article: a missing one (an article without a record, an identifier not used yet) is added; none is changed (an administrator edits it in the Help Center)
        var standards = 0;
        foreach (var (code, root) in byCode)
        {
            if (root["standard"] is not JsonObject std || !ids.TryGetValue(code, out var standardArticleId) || EntityJson.Str(std["identifier"]) is not { } identifier) continue;
            if (await db.HelpStandardReferences.AnyAsync(x => x.Identifier == identifier || x.HelpArticleId == standardArticleId, ct)) continue;
            db.HelpStandardReferences.Add(new HelpStandardReference
            {
                HelpArticleId = standardArticleId, Identifier = identifier, IssuingOrganization = EntityJson.Str(std["issuer"]) ?? "", EditionOrYear = EntityJson.Str(std["edition"]) ?? "",
                OfficialReferenceUrl = EntityJson.Str(std["url"]) ?? "", RelatedModule = EntityJson.Str(std["module"]) ?? "", ApplicabilityStatus = EntityJson.Str(std["applicability"]) ?? "",
                VerificationStatus = EntityJson.Str(std["verification"]) ?? "", PEMSImplementationStatus = EntityJson.Str(std["implementation"]) ?? "", EvidencePath = EntityJson.Str(std["evidence"]), CreatedDate = DateTime.Now,
            });
            standards++;
        }
        if (standards > 0) await db.SaveChangesAsync(ct);

        // SCRUM-1137: the visuals of an article: a missing one (same article, type and English caption) is added and published; none is changed or removed (an administrator may have edited them)
        var visuals = 0;
        foreach (var (code, root) in byCode)
        {
            if (root["visuals"] is not JsonArray list || !ids.TryGetValue(code, out var articleId)) continue;
            foreach (var v in list.OfType<JsonObject>())
            {
                var type = EntityJson.Str(v["type"]) ?? "WorkflowDiagram";
                var caption = v["caption"] as JsonObject;
                var captionEn = EntityJson.Str(caption?["en"]) ?? "";
                if (await db.HelpVisuals.AnyAsync(x => x.HelpArticleId == articleId && x.VisualType == type && x.CaptionEn == captionEn, ct)) continue;
                var legend = v["legend"] as JsonObject;
                var accessibility = v["accessibility"] as JsonObject;
                db.HelpVisuals.Add(new HelpVisual
                {
                    HelpArticleId = articleId, VisualType = type, IsPublished = true, CreatedDate = DateTime.Now,
                    DisplayOrder = v["order"] is JsonValue o && o.TryGetValue<int>(out var visualOrder) ? visualOrder : 0,
                    SourceWorkflowModule = EntityJson.Str(v["sourceModule"]), SourceWorkflowCategory = EntityJson.Str(v["sourceCategory"]),
                    DefinitionJson = (v["definition"] as JsonObject)?.ToJsonString(),
                    CaptionEn = captionEn, CaptionFa = EntityJson.Str(caption?["fa"]) ?? "",
                    LegendEn = EntityJson.Str(legend?["en"]), LegendFa = EntityJson.Str(legend?["fa"]),
                    AccessibilityDescriptionEn = EntityJson.Str(accessibility?["en"]) ?? "", AccessibilityDescriptionFa = EntityJson.Str(accessibility?["fa"]) ?? "",
                });
                visuals++;
            }
        }
        if (visuals > 0) await db.SaveChangesAsync(ct);
        log?.LogInformation("Help articles: {Added} added, {Updated} updated, {Retired} unpublished, {Visuals} visuals added, {Standards} standard references added.", added, updated, retired, visuals, standards);
        foreach (var p in problems) log?.LogWarning("Help article: {Problem}", p);
        return problems;
    }

    private static SortedDictionary<string, string?> StoredValues(HelpArticle a)
    {
        var values = new SortedDictionary<string, string?>(StringComparer.Ordinal)
        {
            ["category"] = a.Category?.Code, ["type"] = a.ArticleType, ["helpKey"] = a.HelpKey, ["order"] = a.DisplayOrder.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["roles"] = string.IsNullOrWhiteSpace(a.RelevantRoles) ? null : a.RelevantRoles,
        };
        foreach (var language in new[] { "fa", "en" })
        {
            var t = a.Translations.FirstOrDefault(x => x.LanguageCode == language);
            values[$"title.{language}"] = t?.Title; values[$"summary.{language}"] = t?.Summary; values[$"body.{language}"] = t?.Content; values[$"keywords.{language}"] = t?.SearchKeywords;
        }
        return values;
    }

    private static async Task WriteAsync(PEMSDbContext db, HelpArticle article, ShippedRow row, JsonObject root, CancellationToken ct)
    {
        var v = row.Values;
        var categoryCode = v["category"]!;
        var category = await db.HelpCategories.FirstOrDefaultAsync(c => c.Code == categoryCode, ct);
        if (category is null)
        {
            var title = root["categoryTitle"] as JsonObject;
            category = new HelpCategory
            {
                Code = categoryCode, NameEn = EntityJson.Str(title?["en"]) ?? categoryCode, NameFa = EntityJson.Str(title?["fa"]) ?? categoryCode,
                IconCssClass = EntityJson.Str(root["categoryIcon"]) ?? "bi-journal-text", IsActive = true, CreatedBy = "system",
                DisplayOrder = root["categoryOrder"] is JsonValue co && co.TryGetValue<int>(out var categoryOrder) ? categoryOrder : 900,   // SCRUM-1137: 900 without it
            };
            db.HelpCategories.Add(category);
            await db.SaveChangesAsync(ct);
        }
        article.HelpCategoryId = category.HelpCategoryId;
        article.ArticleType = v["type"] ?? "Module";
        article.HelpKey = v["helpKey"];
        article.RelevantRoles = v["roles"];
        article.DisplayOrder = int.TryParse(v["order"], out var order) ? order : 0;
        foreach (var language in new[] { "fa", "en" })
        {
            var t = article.Translations.FirstOrDefault(x => x.LanguageCode == language);
            if (t is null) { t = new HelpArticleTranslation { LanguageCode = language, CreatedBy = "system" }; article.Translations.Add(t); }
            t.Title = v[$"title.{language}"] ?? ""; t.Summary = v[$"summary.{language}"] ?? ""; t.Content = v[$"body.{language}"] ?? ""; t.SearchKeywords = v[$"keywords.{language}"];
        }
    }
}
