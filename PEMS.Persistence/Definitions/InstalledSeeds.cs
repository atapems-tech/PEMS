using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.Definitions;
using PEMS.Domain.Entities.Definitions;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Definitions;

/// <summary>What the installer stored of the seeds (the definition files), read from the database once at a start and kept in memory: the parts the platform
/// stands on, as they were installed and whatever was published since. Until then they come from the files (<see cref="Take"/>): for the page of the start,
/// and for the installer while it fills the database.</summary>
public static class InstalledSeeds
{
    // what every model brings to the basics, and with it the write rights and the lists; the licence a module needs; of everything else only what the program itself shows
    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal) { DefinitionSections.Model, DefinitionSections.Module, "permission-set", "reference-data" };
    private static volatile Lazy<IReadOnlyList<ShippedFileDefinition>>? _held;

    /// <summary>Changes with the seeds: what <see cref="OfSeeds{T}"/> compares.</summary>
    internal static object Now => _held ?? throw new InvalidOperationException("The seeds are not read: the installer runs before anything asks for them.");

    private static IReadOnlyList<ShippedFileDefinition> Held => ((Lazy<IReadOnlyList<ShippedFileDefinition>>)Now).Value;

    public static IEnumerable<ShippedFileDefinition> OfKind(string kind, string appKey = "core") => Held.Where(d => d.Kind == kind && d.AppKey == appKey);

    public static ShippedFileDefinition? Find(string kind, string key) => OfKind(kind).FirstOrDefault(d => d.Key == key);

    /// <summary>A page the program itself shows (sign-in, recovery, errors); nobody opens it by the address of a page.</summary>
    public static bool IsProgramPage(string key) => Find("page", key) is not null;

    public static void Take(Func<IEnumerable<ShippedFileDefinition>> parts)
        => _held = new(() => parts().Where(d => d.Program || Kinds.Contains(d.Kind)).ToList());

    /// <summary>Every start, after the install.</summary>
    public static async Task ReadAsync(PEMSDbContext db, CancellationToken ct = default)
    {
        var rows = await db.Definitions.AsNoTracking()
            .Where(d => DefinitionSections.ContainerKinds.Contains(d.Kind) && d.Origin == DefinitionOrigin.System && d.PublishedVersionId != null)
            .SelectMany(d => d.Versions.Where(v => v.DefinitionVersionId == d.ShippedVersionId), (d, v) => new { d.Kind, d.Key, d.AppKey, d.TitleJson, v.PayloadJson })
            .ToListAsync(ct);
        var envelopes = rows.Select(r => new JsonObject
        {
            ["kind"] = r.Kind, ["key"] = r.Key, ["appKey"] = r.AppKey, ["title"] = JsonNode.Parse(r.TitleJson), ["payload"] = JsonNode.Parse(r.PayloadJson),
        }).ToList();
        var pieces = new ModulePieces();
        foreach (var module in envelopes.Where(e => (string?)e["kind"] == DefinitionSections.Module)) pieces.Add((string)module["key"]!, module["payload"]!.AsObject());
        pieces.Ship();
        Take(() => envelopes.SelectMany(e => ShippedDefinitionFiles.Parts("", e, pieces)));
    }
}

/// <summary>What is worked out from the seeds: once, and again when they were read again.</summary>
public sealed class OfSeeds<T>(Func<T> read)
{
    private volatile Tuple<object, T>? _made;

    public T Value
    {
        get
        {
            var now = InstalledSeeds.Now;
            if (_made is not { } made || !ReferenceEquals(made.Item1, now)) _made = made = Tuple.Create(now, read());
            return made.Item2;
        }
    }
}
