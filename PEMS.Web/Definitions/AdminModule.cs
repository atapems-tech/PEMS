using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Seed;

namespace PEMS.Web.Definitions;

/// <summary>
/// SCRUM-1252 (design §3.4c): <c>admin</c> is a module like any other. Its models are shipped definitions (<c>model/core/admin.*.json</c>: module, model, screen, workflow, definition-version,
/// definition-reference, definition-grant, change-set, schema-ledger; SCRUM-1264: workflow-history) and the same <see cref="ModelSchemaApplier"/> that makes every module's tables makes <c>[admin].[...]</c>: no EF migration and
/// no special code for the definition tables. At start the admin module's own models are read from the shipped files (the bootstrap), because the store that reads <c>[admin]</c> needs them first.
/// </summary>
public static class AdminModule
{
    /// <summary>The admin module's own models from the shipped package (<c>definitions-system</c> next to the application); a file the model kind refuses is left out (the seeder reports it).</summary>
    public static IReadOnlyList<PublishedDefinition> ShippedModels(string? folder = null)
    {
        var dir = Path.Combine(folder ?? Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), SlugKinds.Model, "core");
        if (!Directory.Exists(dir)) return [];
        var kind = new ModelDefinitionKind();
        var found = new List<PublishedDefinition>();
        foreach (var file in Directory.EnumerateFiles(dir, Slug.AdminModule + ".*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            JsonObject? root;
            try { root = JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8)) as JsonObject; }
            catch (Exception ex) when (ex is JsonException or IOException) { continue; }
            if (root?["payload"] is not JsonObject payload || KindChecks.Str(root["key"]) is not { } key || KindChecks.Str(root["kind"]) != SlugKinds.Model) continue;
            if (!Slug.TryParseKey(SlugKinds.Model, key, out var module, out _, out _) || module != Slug.AdminModule) continue;
            var payloadJson = payload.ToJsonString();
            if (kind.Validate(payloadJson, new DefinitionLimits()).Count > 0) continue;
            var version = root["version"] is JsonValue v && v.TryGetValue<int>(out var n) && n > 0 ? n : 1;
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
            found.Add(new PublishedDefinition(SlugKinds.Model, key, "core", version, payloadJson, hash, root["title"]?.ToJsonString()));
        }
        return found;
    }
}
