using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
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
        var package = folder ?? Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName);
        if (!Directory.Exists(package)) return [];
        var kind = new ModelDefinitionKind();
        var found = new List<PublishedDefinition>();
        // SCRUM-1313: a model file of today's flat shape, or a sectioned model container flattened by the same reader as the loader's
        foreach (var shipped in ShippedDefinitionFiles.OfKind(package, SlugKinds.Model).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var root = shipped.Envelope;
            if (root["payload"] is not JsonObject payload || shipped.Key is not { } key) continue;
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
