using PEMS.Application.Definitions;
using PEMS.Persistence.Definitions;
using PEMS.Persistence.Seed;
using PEMS.Tests.Definitions;
using PEMS.UI.Manifest;
using PEMS.UI.Rendering;

namespace PEMS.Tests.TestSupport;

/// <summary>The shipped package as the file store serves it, read and checked once for the whole run: the files do not change while the tests run, and no test changes the store.</summary>
internal static class ShippedFiles
{
    private static readonly Lazy<FileDefinitionStore> Read = new(() =>
    {
        var registry = new PemsComponentRegistry();
        return new(ShippedKinds.Build(registry, new ComponentManifestCatalog(registry)), new DefinitionLimits(),
            new DefinitionFileOptions { Folder = Path.Combine(AppContext.BaseDirectory, SystemDefinitionSeeder.FolderName), Watch = false });
    });

    public static FileDefinitionStore Store => Read.Value;
}
