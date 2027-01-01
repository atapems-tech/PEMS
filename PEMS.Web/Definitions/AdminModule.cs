using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

/// <summary><c>admin</c> is a module like any other. The tables of its own models (change sets, schema ledger, flow tasks) are
/// made first, from the seeds.</summary>
public static class AdminModule
{
    /// <summary>The admin module's own models as the installer has them; one the model kind refuses is left out (the seeder reports it).</summary>
    public static IReadOnlyList<PublishedDefinition> ShippedModels()
    {
        var kind = new ModelDefinitionKind();
        var found = new List<PublishedDefinition>();
        foreach (var shipped in InstalledSeeds.OfKind(SlugKinds.Model).OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var root = shipped.Envelope;
            if (root["payload"] is not JsonObject payload || shipped.Key is not { } key) continue;
            if (!Slug.TryParseKey(SlugKinds.Model, key, out var module, out _, out _) || module != Slug.AdminModule) continue;
            var payloadJson = payload.ToJsonString();
            if (kind.Validate(payloadJson, new DefinitionLimits()).Count > 0) continue;
            var version = WholeNumber(root["version"]) is { } n and > 0 ? n : 1;
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson))).ToLowerInvariant();
            found.Add(new PublishedDefinition(SlugKinds.Model, key, "core", version, payloadJson, hash, root["title"]?.ToJsonString()));
        }
        return found;
    }
}
