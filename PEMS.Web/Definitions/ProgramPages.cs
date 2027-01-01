using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Definitions;

/// <summary>The pages the program shows itself (sign-in, recovery, errors), with their layouts: the screens and layouts of a module marked <c>program</c>. They
/// are seeds like every other definition and read from the database at a start, always as they were installed, so an error page opens while the database does
/// not answer, and nothing a user stores or posts can stand in the place of one.</summary>
public sealed class ProgramPages : IDefinitionStore
{
    public Task<PublishedDefinition?> GetPublishedAsync(string kind, string key, string appKey = "core", CancellationToken ct = default)
        => Task.FromResult(InstalledSeeds.Find(kind, key) is { Program: true } seed
            ? new PublishedDefinition(kind, key, appKey, 1, seed.PayloadJson, DefinitionSectionIndex.Hash(seed.PayloadJson), seed.Envelope["title"]?.ToJsonString()) : null);
}
