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
    public async Task A_link_no_definition_names_any_more_is_shown_to_nobody_and_its_row_stays()
    {
        Assert.DoesNotContain(ShippedMenu.All, d => d.Key == "proj.tags");
        var ctx = PemsDbContextFactory.CreateInMemory("RetiredNav_" + Guid.NewGuid());
        var menu = new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions()));
        ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = "proj.tags", Kind = "Link", TitleKey = "Tags", Icon = "bi-tags", VisibilityRule = "Always", Controller = "Tag", Action = "Index", IsActive = true, IsSystem = true });
        ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = "custom.tags", Kind = "Link", TitleKey = "Mine", Icon = "bi-tags", VisibilityRule = "Always", IsActive = true, IsSystem = false });
        await ctx.SaveChangesAsync();

        await menu.SyncDefaultsAsync(ShippedMenu.All, whole: true);
        Assert.Equal("", ctx.NavigationMenuItems.Single(x => x.Key == "proj.tags").VisibilityRule);
        Assert.Equal("Always", ctx.NavigationMenuItems.Single(x => x.Key == "custom.tags").VisibilityRule);   // custom rows are never touched

        var count = ctx.NavigationMenuItems.Count();
        Assert.Equal(0, await menu.SyncDefaultsAsync(ShippedMenu.All, whole: true));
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
