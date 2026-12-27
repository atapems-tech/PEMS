using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>
/// SCRUM-1259 (design §3.1a): the fields a screen names are fields of its model (key <c>m.x.s</c>, the model <c>m.x</c>), each lookup followed to its
/// target; see <see cref="ScreenFields.UnknownAsync"/>. A model is read as it will be published: its open draft, else its published version (so a model
/// draft of the same change set counts).
/// SCRUM-1262: a module screen (<c>m.s</c>) has no model; it holds a whole page or form and arranges no field, and its slug is not one of a model of its
/// module (both live at <c>/m/&lt;slug&gt;</c>); see <see cref="ScreenFields.ModuleScreen"/>. SCRUM-1270: a whole form lists no options of a choice field
/// of the model (<see cref="ScreenFields.RepeatedChoices"/>).
/// SCRUM-1294: the fields of a screen's view are checked with the others; its date, end and parent against their types, and its slug against the model's
/// derived keys (<see cref="ScreenFields.ViewOnModel"/>).
/// </summary>
/// <remarks>
/// SCRUM-1262: the models are read from the definition tables, not through <see cref="IDefinitionService"/>, so the definition service itself can run this
/// check on validate and publish
/// (the REST API, the migrator, the workbench and the change sets) without a circular dependency.
/// </remarks>
public sealed class ScreenFieldsCheck(PEMSDbContext db) : IDefinitionKeyedCheck
{
    public string Kind => SlugKinds.Screen;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (!Slug.TryParseKey(SlugKinds.Screen, key, out var module, out var model, out var slug)) return [];
        JsonObject? screen;
        try { screen = JsonNode.Parse(payloadJson) as JsonObject; } catch (JsonException) { return []; }
        if (screen is null) return [];
        var app = string.IsNullOrWhiteSpace(appKey) ? "core" : appKey.Trim();
        if (model is null)
        {
            var errors = ScreenFields.ModuleScreen(screen).ToList();
            if (await ModelAsync(app, Slug.Address(module, slug), ct) is not null) errors.Add(SlugTaken(module, slug, $"/{module}/{slug}"));
            return errors;
        }
        var problems = (await ScreenFields.UnknownAsync(screen, Slug.Address(module, model), k => ModelAsync(app, k, ct))).ToList();
        if (await ModelAsync(app, Slug.Address(module, model), ct) is { } own)
        {
            problems.AddRange(ScreenFields.RepeatedChoices(screen, own));   // SCRUM-1270: the choices are the model's
            // SCRUM-1294: the view's field types, a self lookup, the screen's slug
            problems.AddRange(ScreenFields.ViewOnModel(screen, slug, Slug.Address(module, model), own));
        }
        // SCRUM-1294 IB6b: the fields a preview names on its file and pin models, each against its own model
        foreach (var group in ScreenFields.PreviewReferences(screen).GroupBy(r => r.ModelKey, StringComparer.Ordinal))
        {
            var refs = group.ToList();
            var named = new JsonObject { ["fields"] = new JsonArray(refs.Select(r => (JsonNode?)r.Path).ToArray()) };
            foreach (var e in await ScreenFields.UnknownAsync(named, group.Key, k => ModelAsync(app, k, ct)))
                problems.Add(e.Pointer.StartsWith("/fields/", StringComparison.Ordinal)
                    && int.TryParse(e.Pointer["/fields/".Length..], out var i) && i < refs.Count
                    ? e with { Pointer = refs[i].Pointer }
                    : e with { Pointer = "/view/" + (refs[0].Pointer.Split('/')[2]) + "/model" });
        }
        return problems;
    }

    private static DefinitionFieldError SlugTaken(string module, string slug, string address)
    {
        var message = $"The module {module} has a model '{slug}': a module screen and a model both live at {address}, so the screen needs another slug.";
        var messageFa = $"ماژول {module} مدل «{slug}» را دارد: صفحه‌ی ماژول و مدل هر دو در نشانی {address} هستند، پس صفحه نام کوتاه دیگری می‌خواهد.";
        return new("", "slug-taken", "Def_Err_UnknownField", message, messageFa);
    }

    /// <summary>The payload of the model <paramref name="key"/>: its open draft, else its published version; null when there is none.</summary>
    private async Task<JsonObject?> ModelAsync(string appKey, string key, CancellationToken ct)
    {
        var found = await db.Definitions.AsNoTracking()
            .Where(d => d.Kind == SlugKinds.Model && d.Key == key && d.AppKey == appKey)
            .Select(d => new
            {
                Draft = d.Versions.Where(v => v.Status == DefinitionStatus.Draft || v.Status == DefinitionStatus.Validated)
                    .Select(v => v.PayloadJson).FirstOrDefault(),
                Published = d.PublishedVersion != null ? d.PublishedVersion.PayloadJson : null,
            })
            .FirstOrDefaultAsync(ct);
        var payload = found?.Draft ?? found?.Published;
        if (payload is not null) payload = DefinitionSections.FlatOf(SlugKinds.Model, key, payload);   // SCRUM-1315: a stored model container gives its model
        if (payload is null) return null;
        try { return JsonNode.Parse(payload) as JsonObject; } catch (JsonException) { return null; }
    }
}
