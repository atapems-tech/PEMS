using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Tests.Web;
using PEMS.Web.Controllers;
using PEMS.Web.Navigation;
using PEMS.Web.Security;

namespace PEMS.Tests.Cartable;

/// <summary>What the shell and the style sheet of the cartable keep: the retired menu row, the page without a header of its own, and the theme tokens.</summary>
public class CartableShellTests
{
    private static string Web(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Environment.GetEnvironmentVariable("PEMS_REPO_ROOT") ?? FindRoot(), "PEMS.Web" }.Concat(parts).ToArray()));
    private static string FindRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "PEMS.Web"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("repo root not found; set PEMS_REPO_ROOT");
    }

    [Fact]
    public void TagsLink_IsGoneFromBothSidebars_AndItsStoredRowIsRetiredNotDeleted()
    {
        Assert.DoesNotContain(NavigationMenuDefaults.All, d => d.Key == "proj.tags");
        Assert.Contains("proj.tags", NavigationMenuDefaults.RetiredKeys);
        Assert.DoesNotContain(NavigationMenuDefaults.All, d => d.Controller == "Tag");   // B12 (SCRUM-1142): the former sidebar view is gone; the definition is the only sidebar
    }

    [Fact]
    public async Task SyncDefaults_DeactivatesRetiredKeys_WithoutDeletingThem_AndIsIdempotent()
    {
        var ctx = PemsDbContextFactory.CreateInMemory("RetiredNav_" + Guid.NewGuid());
        var menu = new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions()));
        ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = "proj.tags", Kind = "Link", TitleKey = "Tags", Icon = "bi-tags", Controller = "Tag", Action = "Index", IsActive = true, IsSystem = true });
        ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = "custom.tags", Kind = "Link", TitleKey = "Mine", Icon = "bi-tags", IsActive = true, IsSystem = false });
        await ctx.SaveChangesAsync();

        await menu.SyncDefaultsAsync(NavigationMenuDefaults.All, default, NavigationMenuDefaults.RetiredKeys);
        Assert.False(ctx.NavigationMenuItems.Single(x => x.Key == "proj.tags").IsActive);
        Assert.True(ctx.NavigationMenuItems.Single(x => x.Key == "custom.tags").IsActive);   // custom rows are never touched

        var count = ctx.NavigationMenuItems.Count();
        Assert.Equal(0, await menu.SyncDefaultsAsync(NavigationMenuDefaults.All, default, NavigationMenuDefaults.RetiredKeys));
        Assert.Equal(count, ctx.NavigationMenuItems.Count());
    }

    [Fact]
    public void TheGlobalLayout_RendersNoPageHeader()
    {
        var layout = Web("Views", "Shared", "_Layout.cshtml");
        Assert.DoesNotContain("_PageHeader", layout);
        Assert.DoesNotContain("pems-page-head", layout);
    }

    [Fact]
    public void Stylesheet_UsesThemeTokens_AndOverridesThemesWithRootDataTheme()
    {
        var css = Web("wwwroot", "css", "pems-cartable.css");
        Assert.Contains(":root[data-theme=\"dark\"]", css);
        Assert.Contains(":root[data-theme=\"turquoise\"]", css);
        Assert.Contains("var(--pems-surface)", css);
        Assert.DoesNotContain("backdrop-filter", css);                    // would trap dropdowns inside their parent (see the theme cascade note)
        Assert.DoesNotContain(".ct-count.alert", css);                    // Bootstrap's .alert would restyle it
        Assert.Contains("prefers-reduced-motion", css);
        Assert.Contains("@media (max-width: 991.98px)", css);
    }
}
