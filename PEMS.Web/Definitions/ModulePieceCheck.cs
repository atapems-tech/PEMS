using Microsoft.EntityFrameworkCore;
using System.Text.Json.Nodes;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Web.Definitions;

/// <summary>
/// A module is published only while every container that uses its shared pieces or its access (<see cref="ModulePieces"/>) still says something valid: a piece
/// that is still used stays, and a changed one gives each of them a definition its kind accepts.
/// </summary>
public sealed class ModulePieceCheck(PEMSDbContext db, IEnumerable<IDefinitionKind> kinds, DefinitionLimits limits) : IDefinitionKeyedCheck
{
    public string Kind => SharedPieces.Section;

    public async Task<IReadOnlyList<DefinitionFieldError>> CheckAsync(string appKey, string key, string payloadJson, CancellationToken ct = default)
    {
        if (JsonNode.Parse(payloadJson) is not JsonObject module) return [];
        var start = key + ".";
        var models = ModulePieces.ModelsIn(module).ToList();
        var users = await db.Definitions.AsNoTracking()
            .Where(d => d.PublishedVersionId != null && (d.PublishedVersion!.PayloadJson.Contains("\"" + start)
                || d.Kind == DefinitionSections.Model && models.Contains(d.Key)))
            .Select(d => new { d.Kind, d.Key, d.PublishedVersion!.PayloadJson }).ToListAsync(ct);
        var (byKey, pieces) = (kinds.ToDictionary(k => k.Key), new ModulePieces());
        pieces.Add(key, module);
        var errors = new List<DefinitionFieldError>();
        foreach (var user in users.Where(u => u.Kind != DefinitionSections.Module || u.Key != key))
        {
            var payload = JsonNode.Parse(user.PayloadJson) as JsonObject ?? [];
            var used = SharedPieces.Used(payload)
                .Where(n => n.StartsWith(start, StringComparison.Ordinal)).Select(n => n[start.Length..])
                .Distinct().ToList();
            foreach (var name in used.Where(n => module[Kind]?[n] is null))
                errors.Add(new($"/{Kind}/{name}", "in-use", "Def_Err_Type", $"The {user.Kind} {user.Key} still uses the piece '{name}'."));
            if ((used.Count > 0 || ModulePieces.AccessOf(payload, pieces) is not null) && errors.Count == 0
                && DefinitionMembers.ContainerErrors(user.Kind, user.PayloadJson, byKey, limits, pieces) is [var first, ..])
                errors.Add(first with { Pointer = "/" + (used.Count > 0 ? Kind : ModulePieces.Access),
                    Message = $"The {user.Kind} {user.Key}, which uses these pieces or this access, at {first.Pointer}: {first.Message}" });
        }
        return errors;
    }
}
