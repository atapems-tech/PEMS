using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.DTOs;
using PEMS.Domain.Entities;
using PEMS.Persistence.Services;
using PEMS.Tests.TestSupport;
using PEMS.Web.Navigation;

namespace PEMS.Tests.Web;

/// <summary>
/// The sidebar from data on a real SQL Server (the throw-away database PEMS_TEST_P03_* with all migrations): the catalog may be synchronised twice, the
/// unique index refuses a second key, and an edit with an old RowVersion is refused.
/// </summary>
public class DynamicSidebarSqlTests
{
    [Fact]
    public async Task Migration_Sync_UniqueKey_AndConcurrency_OnRealSqlServer()
    {
        await using var db = await DisposableSqlDatabase.CreateAsync();

        await using (var ctx = db.NewContext())
        {
            var menu = new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions()));
            Assert.Equal(ShippedMenu.All.Count, await menu.SyncDefaultsAsync(ShippedMenu.All));
            Assert.Equal(0, await menu.SyncDefaultsAsync(ShippedMenu.All));
        }

        Assert.Equal(ShippedMenu.All.Count, await db.ScalarIntAsync("SELECT COUNT(*) FROM NavigationMenuItems"));

        // the unique index of Key in the database itself
        await using (var ctx = db.NewContext())
        {
            ctx.NavigationMenuItems.Add(new NavigationMenuItem { Key = "eng.transmittal", Kind = NavigationMenuItemKinds.Link, TitleKey = "Transmittal", VisibilityRule = "Always" });
            await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
        }

        // an edit with an old RowVersion is refused and the first edit stays
        string stale;
        await using (var ctx = db.NewContext())
            stale = Convert.ToBase64String((await new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions())).GetAllForAdminAsync()).Single(i => i.Key == "eng.transmittal").RowVersion!);

        await using (var ctx = db.NewContext())
        {
            var first = await new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions())).UpdateAsync(
                new NavigationMenuItemEditInput { Key = "eng.transmittal", ParentKey = "sec.eng", TitleEn = "First", IsActive = true, Icon = "bi-send", RowVersion = stale });
            Assert.True(first.Success);
        }
        await using (var ctx = db.NewContext())
        {
            var second = await new NavigationMenuService(ctx, new MemoryCache(new MemoryCacheOptions())).UpdateAsync(
                new NavigationMenuItemEditInput { Key = "eng.transmittal", ParentKey = "sec.eng", TitleEn = "Second", IsActive = true, Icon = "bi-send", RowVersion = stale });
            Assert.Equal("Nav_Err_Concurrency", second.Error);
        }

        var title = await db.QueryAsync("SELECT TitleEn FROM NavigationMenuItems WHERE [Key] = 'eng.transmittal'", r => r.GetString(0));
        Assert.Equal("First", Assert.Single(title));
    }
}
