using Microsoft.Extensions.DependencyInjection;
using PEMS.Application.Definitions;
using PEMS.Persistence.Context;
using PEMS.Persistence.Definitions;
using PEMS.Tests.Definitions;
using PEMS.Web.Definitions;

namespace PEMS.Tests.TestSupport;

/// <summary>SCRUM-1138: applies shipped help-article definitions to a test database the way the start does (HelpArticleApplier over the system package), in place of the removed
/// HelpContentSeeder and HelpVisualSeeder. By default only the definitions that replaced those two seeders (keys "help-...") are applied, so the tests keep their counts; pass
/// null to apply every shipped help article.</summary>
public static class ShippedHelpArticles
{
    public static async Task ApplyAsync(PEMSDbContext db, string? keyPrefix = "help-")
    {
        var source = ShippedDefinitions.Copy;
        var folder = Path.Combine(Path.GetTempPath(), "pems-help-articles-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(folder, "help-article", "core");
        Directory.CreateDirectory(target);
        try
        {
            // SCRUM-1313: each help article as its own file, whether it ships as one or is held in a container
            foreach (var article in ShippedDefinitions.All("help-article", source))
                if (keyPrefix is null || article.Key.StartsWith(keyPrefix, StringComparison.Ordinal))
                    File.WriteAllText(Path.Combine(target, article.Key + ".json"), ShippedDefinitionFiles.Text(article));

            IDefinitionKind[] kinds = [new HelpArticleKind()];
            using var store = new FileDefinitionStore(kinds, new DefinitionLimits(),
                new DefinitionFileOptions { Folder = folder, Watch = false, FailOnInvalid = false },
                FilesOwnership.For(kinds));
            var services = new ServiceCollection().AddSingleton(db).AddSingleton<IDefinitionStore>(store).BuildServiceProvider();
            await HelpArticleApplier.ApplyAsync(services);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
