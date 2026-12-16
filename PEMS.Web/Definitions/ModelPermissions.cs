using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1258 (W2-C of SCRUM-1250, design §3.4d): the permissions of a model, named by its slugs: <c>m.x.read</c>, <c>m.x.write</c>, <c>m.x.delete</c> (SCRUM-1270) and one <c>m.x.{transition}</c> per transition of its
/// workflow <c>m.x</c>. They are rows of the permission table (resource <c>m.x</c>, action the last slug), so the roles screen grants them like any other and the access check, the sidebar
/// (<c>Perm:m.x.read</c>) and the derived screens read the same rows. Additive only: a missing permission is added; none is renamed, switched off or removed, and none is granted by default
/// (a system administrator may do everything; anyone else needs a grant).
/// </summary>
public static class ModelPermissions
{
    /// <summary>The longest resource name the permission table keeps.</summary>
    public const int MaxResource = 100;

    /// <summary>One permission of a model: its name, resource, action and description (English, as the permission table keeps it).</summary>
    public sealed record Entry(string Name, string Resource, string Action, string Description);

    /// <summary>The permissions of the model <paramref name="modelKey"/> (<c>m.x</c>) with the title <paramref name="title"/> and its workflow (null for none). Transitions are read by slug.</summary>
    /// <param name="modelPayloadJson">SCRUM-1302 (G-CE): the model, whose <c>rights</c> add <c>m.x.create</c> and <c>m.x.edit</c>.</param>
    public static IReadOnlyList<Entry> Of(string modelKey, string? title, string? workflowPayloadJson, string? modelPayloadJson = null)
    {
        if (!RecordSql.IsModelKey(modelKey, out var module, out var model)) return [];
        var name = string.IsNullOrWhiteSpace(title) ? modelKey : title;
        var list = new List<Entry>
        {
            new(ModelRecords.Permission(module, model, "read"), modelKey, "read", $"Read the rows of {name}"),
            new(ModelRecords.Permission(module, model, "write"), modelKey, "write", $"Add and change the rows of {name}"),
            // SCRUM-1270: delete has its own permission, so a role may add and change rows without deleting them (a model that had only write gets the grants of write once)
            new(ModelRecords.Permission(module, model, "delete"), modelKey, "delete", $"Delete the rows of {name}"),
        };
        JsonObject? root = null;
        try { root = string.IsNullOrWhiteSpace(modelPayloadJson) ? null : JsonNode.Parse(modelPayloadJson) as JsonObject; }
        catch (JsonException) { }
        foreach (var verb in ModelRights.Of(root))   // SCRUM-1302 (G-CE)
            list.Add(new(ModelRecords.Permission(module, model, verb), modelKey, verb, verb == ModelRights.Create ? $"Add rows of {name}" : $"Change the rows of {name}"));
        JsonObject? workflow = null;
        try { workflow = string.IsNullOrWhiteSpace(workflowPayloadJson) ? null : JsonNode.Parse(workflowPayloadJson) as JsonObject; }
        catch (JsonException) { }
        foreach (var t in (workflow?["transitions"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var slug = EntityJson.Str(t["slug"]);
            if (!Slug.IsValid(slug) || list.Any(e => e.Action == slug)) continue;
            var label = t["title"] is JsonObject text ? EntityJson.Str(text["en"]) ?? EntityJson.Str(text["fa"]) ?? slug : slug;
            list.Add(new(ModelRecords.Permission(module, model, slug!), modelKey, slug!, $"{label}: a transition of {name}"));
        }
        return list;
    }

    /// <summary>SCRUM-1270: the permission of a module screen <c>m.s</c> (a screen that is not a model): <c>m.s.read</c>, which its page names to be opened and its menu link to be seen.</summary>
    public static Entry? OfScreen(string screenKey, string? title)
    {
        if (!RecordSql.IsModelKey(screenKey, out var module, out var screen)) return null;
        var name = string.IsNullOrWhiteSpace(title) ? screenKey : title;
        return new(ModelRecords.Permission(module, screen, "read"), screenKey, "read", $"Open the screen {name}");
    }

    /// <summary>The English title of a definition (its title JSON in fa and en, or a plain text); null for none.</summary>
    public static string? TitleEn(string? titleJson)
    {
        if (string.IsNullOrWhiteSpace(titleJson)) return null;
        try { return JsonNode.Parse(titleJson) is JsonObject o ? EntityJson.Str(o["en"]) ?? EntityJson.Str(o["fa"]) : EntityJson.Str(JsonNode.Parse(titleJson)); }
        catch (JsonException) { return titleJson; }
    }

    /// <summary>
    /// Writes the permissions of every published model (or only <paramref name="onlyModel"/>) into the permission table. Runs at start after the permission sets, and when a model or its workflow is
    /// published. Returns the problems (a model whose key is longer than the table keeps).
    /// </summary>
    public static async Task<IReadOnlyList<string>> ApplyAsync(IServiceProvider services, string? onlyModel = null, CancellationToken ct = default)
    {
        var log = services.GetService<ILoggerFactory>()?.CreateLogger("ModelPermissions");
        var store = services.GetRequiredService<IDefinitionStore>();
        var db = services.GetRequiredService<PEMSDbContext>();
        var problems = new List<string>();
        var added = 0;
        IReadOnlyList<PublishedDefinition> models;
        if (onlyModel is null) models = await store.ListPublishedAsync(SlugKinds.Model, "core", ct);
        else models = await store.GetPublishedAsync(SlugKinds.Model, onlyModel, "core", ct) is { } one ? new[] { one } : Array.Empty<PublishedDefinition>();
        var entries = new List<Entry>();
        foreach (var model in models)
        {
            if (!RecordSql.IsModelKey(model.Key, out _, out _)) continue;
            if (model.Key.Length > MaxResource) { problems.Add($"model {model.Key}: the key is longer than {MaxResource} characters; its permissions are not added."); continue; }
            var workflow = await store.GetPublishedAsync(SlugKinds.Workflow, model.Key, "core", ct);
            entries.AddRange(Of(model.Key, TitleEn(model.TitleJson), workflow?.PayloadJson, model.PayloadJson));
        }
        // SCRUM-1270: a module screen m.s (not a model) is opened with m.s.read
        if (onlyModel is null)
        {
            var modelKeys = models.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var screen in await store.ListPublishedAsync(SlugKinds.Screen, "core", ct))
                if (!modelKeys.Contains(screen.Key) && screen.Key.Length <= MaxResource && OfScreen(screen.Key, TitleEn(screen.TitleJson)) is { } entry) entries.Add(entry);
        }
        var copies = new List<(Permission Delete, string Write)>();
        foreach (var entry in entries)
        {
            if (await db.Permissions.AnyAsync(x => x.Name == entry.Name, ct)) continue;
            var row = new Permission
            {
                Name = entry.Name, ResourceName = entry.Resource, ActionName = entry.Action, IsActive = true, CreatedDate = DateTime.Now,
                Description = entry.Description.Length > 500 ? entry.Description[..500] : entry.Description,
            };
            db.Permissions.Add(row);
            if (entry.Action is "delete" or ModelRights.Create or ModelRights.Edit) copies.Add((row, entry.Resource + ".write"));   // SCRUM-1302 (G-CE): create and edit too
            added++;
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        // SCRUM-1270: a delete permission added to a model whose write is already granted takes the grants of write once (before, write also deleted), so no role loses access
        var copied = 0;
        foreach (var (delete, write) in copies)
        {
            var writeId = await db.Permissions.Where(x => x.Name == write).Select(x => (int?)x.PermissionId).FirstOrDefaultAsync(ct);
            if (writeId is null) continue;
            foreach (var roleId in await db.RolePermissionGrants.Where(g => g.PermissionId == writeId && g.IsActive).Select(g => g.RoleId).Distinct().ToListAsync(ct))
            {
                if (await db.RolePermissionGrants.AnyAsync(g => g.PermissionId == delete.PermissionId && g.RoleId == roleId, ct)) continue;
                db.RolePermissionGrants.Add(new RolePermissionGrant { RoleId = roleId, PermissionId = delete.PermissionId, IsActive = true, CreatedDate = DateTime.Now });
                copied++;
            }
        }
        if (copied > 0) await db.SaveChangesAsync(ct);
        log?.LogInformation("Model permissions: {Added} added, {Copied} grants of write given to delete.", added, copied);
        foreach (var p in problems) log?.LogWarning("Model permission problem: {Problem}", p);
        return problems;
    }
}

/// <summary>SCRUM-1258: publishing a model or its workflow adds the permissions it names (<see cref="ModelPermissions"/>); problems are logged, the publish stands.</summary>
public sealed class ModelPermissionsOnPublish(IServiceProvider services) : IDefinitionPublished
{
    public async Task PublishedAsync(string kind, string key, string appKey, string actor, CancellationToken ct = default)
    {
        if (appKey != "core" || kind is not (SlugKinds.Model or SlugKinds.Workflow) || !RecordSql.IsModelKey(key, out _, out _)) return;
        try { await ModelPermissions.ApplyAsync(services, key, ct); }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException or System.Data.Common.DbException)
        {
            services.GetService<ILoggerFactory>()?.CreateLogger("ModelPermissions").LogWarning(ex, "The permissions of {Key} were not added.", key);
        }
    }
}
