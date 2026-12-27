using System.Globalization;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The slug addresses of a model and its screens, mapped onto the generic hosts. Only a published model or screen is mapped, so every address that
/// works today keeps working; the first segment is never one of the reserved names (<c>p f d a preview api account admin...</c>,
/// <see cref="Slug.ReservedModules"/>).</summary>
public static class ModelAddresses
{
    /// <summary>The segments of a slug address (lower-case slugs, an id of digits, <c>new</c> or <c>edit</c>); null for any other path, a reserved first
    /// segment, or more than four segments.</summary>
    public static string[]? Segments(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 200 || path[0] != '/') return null;
        var segments = path.TrimEnd('/').Split('/', StringSplitOptions.None).Skip(1).ToArray();
        if (segments.Length is < 2 or > 4 || segments.Any(s => s.Length == 0)) return null;
        if (!Slug.IsValid(segments[0]) || Slug.IsReserved(SlugKinds.Module, segments[0]) || !Slug.IsValid(segments[1])
            || Slug.IsReserved(SlugKinds.Model, segments[1])) return null;
        return segments;
    }

    public static async Task<string?> RewriteAsync(string[] segments, Func<string, Task<bool>> modelExists,
        Func<string, Task<(bool Exists, bool IsForm)>> screenOf, string? query = null,
        Func<string, Task<(bool Singleton, int? Row)>>? singleton = null, Func<string, Task<string?>>? detailPage = null)
    {
        var (m, x) = (segments[0], segments[1]);
        var key = Slug.Address(m, x);
        if (await modelExists(key))
        {
            if (segments.Length == 2 && singleton is not null && await singleton(key) is (true, var row))
                return "/f/" + key + (row is int r ? "/" + r.ToString(CultureInfo.InvariantCulture) : "") + query;
            // the fixed addresses of the model (OfModel): the shape of the segments picks the row, the id fills it
            var id = segments.Length >= 3 ? Id(segments[2]) : null;
            var shape = segments.Length switch
            {
                2 => "",
                3 when segments[2] == "new" => "/new",
                3 when id is not null => "/" + IdSlot,
                4 when id is not null && segments[3] == "edit" => "/" + IdSlot + "/edit",
                _ => null,
            };
            // a model that names its detail page (detailPage / detail.page, a path with {id}) opens it at /m/x/{id}, as My Work and the search do
            if (shape == "/" + IdSlot && detailPage is not null && await detailPage(key) is { Length: > 0 } page)
            {
                var named = page.Replace(IdSlot, id!, StringComparison.Ordinal);
                return string.IsNullOrEmpty(query) ? named : named + (named.Contains('?') ? "&" + query.TrimStart('?') : query);
            }
            if (shape is not null)
            {
                var host = OfModel(m, x).First(a => a.Slug == "/" + m + "/" + x + shape).Host.Replace(IdSlot, id ?? "", StringComparison.Ordinal);
                return string.IsNullOrEmpty(query) ? host : host + (host.Contains('?') ? "&" + query.TrimStart('?') : query);
            }
            if (segments.Length == 3 && Slug.IsValid(segments[2]) && !Slug.IsReserved(SlugKinds.Screen, segments[2]))
            {
                var screen = Slug.Address(m, x, segments[2]);
                var (exists, isForm) = await screenOf(screen);
                return exists ? OfScreen(screen, isForm).Host + query : null;
            }
            return null;
        }
        if (segments.Length != 2) return null;
        var (moduleScreen, form) = await screenOf(key);   // a module screen m.s
        return moduleScreen ? OfScreen(key, form).Host + query : null;
    }

    /// <summary>Where the id of a record goes in <see cref="OfModel"/>.</summary>
    public const string IdSlot = "{id}";

    /// <summary>The slug addresses of the model <c>m.x</c> and the host address each maps to, with <see cref="IdSlot"/> where the record id goes: the one table
    /// <see cref="RewriteAsync"/> reads.</summary>
    public static IReadOnlyList<(string Slug, string Host)> OfModel(string m, string x)
    {
        var key = Slug.Address(m, x);
        var slug = "/" + m + "/" + x;
        return
        [
            (slug, "/p/" + key),
            (slug + "/new", "/f/" + key),
            (slug + "/" + IdSlot, "/p/" + key + "." + ModelDefaults.DetailSuffix + "?id=" + IdSlot),
            (slug + "/" + IdSlot + "/edit", "/f/" + key + "/" + IdSlot),
        ];
    }

    /// <summary>The slug address of a screen <c>m.x.s</c> or a module screen <c>m.s</c> and its host: the form host for a form screen, else the page
    /// host.</summary>
    public static (string Slug, string Host) OfScreen(string screenKey, bool isForm)
        => ("/" + screenKey.Replace('.', '/'), (isForm ? "/f/" : "/p/") + screenKey);

    private static string? Id(string segment)
        => segment.Length <= 10 && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id.ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>Whether a screen payload is shown as a form: its purpose is form, or it holds its own form and no page.</summary>
    public static bool IsForm(string? payloadJson)
    {
        try
        {
            return JsonNode.Parse(payloadJson ?? "") is JsonObject o
                && (Str(o["purpose"]) == "form" || o["form"] is JsonObject && o["page"] is null);
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    public static string? DetailPageOf(string? payloadJson)
    {
        try { return JsonNode.Parse(payloadJson ?? "") is JsonObject o ? Str(o["detailPage"]) : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>The host address a slug address of a published model or screen is served by (<see cref="RewriteAsync"/> over the published definitions); null
    /// for any other path.</summary>
    public static async Task<string?> HostOfAsync(IServiceProvider services, string? path, string? query = null, CancellationToken ct = default)
    {
        if (Segments(path) is not { } segments) return null;
        var store = services.GetRequiredService<IDefinitionStore>();
        return await RewriteAsync(segments,
            async key => await store.GetPublishedAsync(SlugKinds.Model, key, "core", ct) is not null,
            async key => await store.GetPublishedAsync(SlugKinds.Screen, key, "core", ct) is { } s ? (true, IsForm(s.PayloadJson)) : (false, false),
            query, key => ModelSingletons.NewestAsync(services, key, ct),
            async key => await store.GetPublishedAsync(SlugKinds.Model, key, "core", ct) is { } model ? DetailPageOf(model.PayloadJson) : null);
    }

    /// <summary>The middleware, before routing: a GET or HEAD of a slug address of a published model or screen is served by the generic host it maps to (the
    /// address in the browser stays the slug address).</summary>
    public static IApplicationBuilder UseModelAddresses(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && await HostOfAsync(context.RequestServices, request.Path.Value, request.QueryString.Value, context.RequestAborted) is { } target)
        {
            var at = target.IndexOf('?');
            request.Path = at < 0 ? target : target[..at];
            request.QueryString = at < 0 ? QueryString.Empty : new QueryString(target[at..]);
        }
        await next();
    });
}
