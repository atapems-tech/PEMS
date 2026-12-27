using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

/// <summary>
/// سایدبار داده‌محور. منو برای همه‌ی کاربران یکسان است (قاعده‌ی نمایش برای هر کاربر جدا در Web ارزیابی می‌شود)، پس یک کش سراسری
/// کافی است و با هر تغییر مدیر باطل می‌شود. همگام‌سازی کاتالوگ کد فقط افزایشی است و فیلدهای مدیر را بازنویسی نمی‌کند.
/// </summary>
public class NavigationMenuService : INavigationMenuService
{
    public const string CacheKey = "nav-menu:v1";
    public const string CustomKeyPrefix = "custom.";

    // آیکون Bootstrap Icons: فقط حروف کوچک/رقم/خط تیره (از تزریق کلاس/HTML جلوگیری می‌کند)
    private static readonly Regex IconPattern = new(@"^bi-[a-z0-9-]{1,50}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PermissionPattern = new(@"^[A-Za-z][A-Za-z0-9]{0,79}\.[A-Za-z][A-Za-z0-9]{0,39}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex RoutePart = new(@"^[A-Za-z][A-Za-z0-9]{0,99}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly PEMSDbContext _ctx;
    private readonly IMemoryCache _cache;
    private readonly PEMS.Application.Definitions.HydrationCache? _hydration;
    private readonly TimeProvider _clock;

    public NavigationMenuService(PEMSDbContext ctx, IMemoryCache cache, PEMS.Application.Definitions.HydrationCache? hydration = null,
        TimeProvider? clock = null)
    {
        _ctx = ctx;
        _cache = cache;
        _hydration = hydration;   // SCRUM-575: the visible-menu results of every permission set are dropped when the menu changes
        _clock = clock ?? TimeProvider.System;
    }

    public static bool IsValidIcon(string? icon) => string.IsNullOrEmpty(icon) || IconPattern.IsMatch(icon);

    public async Task<IReadOnlyList<NavigationMenuItemDto>> GetMenuAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(CacheKey, out IReadOnlyList<NavigationMenuItemDto>? cached) && cached != null) return cached;

        var items = await _ctx.NavigationMenuItems.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.NavigationMenuItemId)
            .ToListAsync(ct);
        var result = items.Select(Map).ToList();
        _cache.Set(CacheKey, (IReadOnlyList<NavigationMenuItemDto>)result, TimeSpan.FromMinutes(10));
        return result;
    }

    public async Task<IReadOnlyList<NavigationMenuItemDto>> GetAllForAdminAsync(CancellationToken ct = default)
        => (await _ctx.NavigationMenuItems.AsNoTracking()
                .OrderBy(x => x.SortOrder).ThenBy(x => x.NavigationMenuItemId)
                .ToListAsync(ct))
            .Select(Map).ToList();

    public async Task<int> SyncDefaultsAsync(IReadOnlyList<NavigationMenuItemDefinition> definitions, CancellationToken ct = default, bool whole = false,
        IReadOnlyList<NavigationMenuItemDefinition>? before = null)
    {
        var existing = await _ctx.NavigationMenuItems.ToDictionaryAsync(x => x.Key, StringComparer.OrdinalIgnoreCase, ct);
        var changed = 0;
        // SCRUM-767: ModifiedDate is the administrator's mark. The order is one thing for all children of a parent, so one moved row keeps the order of its
        // siblings too.
        var earlier = (before ?? []).ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var ordered = existing.Values.Where(x => x.ModifiedDate is not null).Select(x => x.ParentKey ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var d in definitions)
        {
            if (!existing.TryGetValue(d.Key, out var row))
            {
                _ctx.NavigationMenuItems.Add(NewItem(d));
                changed++;
                continue;
            }

            if (!row.IsSystem) continue;   // کلید سفارشی هم‌نام هرگز تصاحب نمی‌شود

            if (TakeShipped(row, d, earlier.GetValueOrDefault(d.Key), ordered)) changed++;   // no ModifiedDate: the sync is not an administrator
        }

        // SCRUM-1387: a system row no definition names any more has no rule, so nobody sees it; the row and what an administrator changed on it stay
        var named = definitions.Select(d => d.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var old in existing.Values.Where(x => whole && x.IsSystem && x.VisibilityRule.Length > 0 && !named.Contains(x.Key)))
        {
            old.VisibilityRule = "";
            changed++;
        }

        if (changed > 0)
        {
            await _ctx.SaveChangesAsync(ct);
            _cache.Remove(CacheKey);
            _hydration?.Clear();
        }
        return changed;
    }

    private static NavigationMenuItem NewItem(NavigationMenuItemDefinition d) => new()
    {
        Key = d.Key, ParentKey = d.ParentKey, Kind = d.Kind, SortOrder = d.SortOrder, TitleKey = d.TitleKey, Icon = d.Icon,
        VisibilityRule = d.VisibilityRule, Area = d.Area, Controller = d.Controller, Action = d.Action, ExternalPath = d.ExternalPath,
        OpenInNewTab = d.OpenInNewTab, IsDefaultForController = d.IsDefaultForController,
        ExtraActiveControllers = d.ExtraActiveControllers, ActiveArea = d.ActiveArea, BadgeKey = d.BadgeKey,
        TitleEn = d.TitleEn, TitleFa = d.TitleFa,   // the titles a menu definition ships; an administrator's later change is never overwritten
        IsActive = !d.HiddenByDefault, IsSystem = true
    };

    /// <summary>Gives a system row what the product ships for it and answers whether anything changed; <paramref name="ordered"/> names the parents whose
    /// order an administrator chose.</summary>
    private static bool TakeShipped(NavigationMenuItem row, NavigationMenuItemDefinition d, NavigationMenuItemDefinition? was, HashSet<string> ordered)
    {
        // فقط فیلدهای مالکیت کد؛ ترتیب/والد/آیکون/عنوان/نمایان‌بودن/شمارنده‌ی مدیر دست نمی‌خورد
        // SCRUM-767: a row no administrator changed (no ModifiedDate) also takes the shipped parent, order, icon and titles, so an old database shows the
        // sidebar of a new one. What a publish changed (was: the item before it) is taken by every row, also IsActive and the badge
        var dirty = false;
        var free = row.ModifiedDate is null;
        bool Edited<T>(Func<NavigationMenuItemDefinition, T> field) => was is not null && !EqualityComparer<T>.Default.Equals(field(was), field(d));
        void Set<T>(T current, T value, Action<T> apply) { if (!EqualityComparer<T>.Default.Equals(current, value)) { apply(value); dirty = true; } }
        Set(row.Kind, d.Kind, v => row.Kind = v);
        Set(row.TitleKey, d.TitleKey, v => row.TitleKey = v);
        Set(row.VisibilityRule, d.VisibilityRule, v => row.VisibilityRule = v);
        Set(row.Area, d.Area, v => row.Area = v);
        Set(row.Controller, d.Controller, v => row.Controller = v);
        Set(row.Action, d.Action, v => row.Action = v);
        Set(row.ExternalPath, d.ExternalPath, v => row.ExternalPath = v);
        Set(row.OpenInNewTab, d.OpenInNewTab, v => row.OpenInNewTab = v);
        Set(row.IsDefaultForController, d.IsDefaultForController, v => row.IsDefaultForController = v);
        Set(row.ExtraActiveControllers, d.ExtraActiveControllers, v => row.ExtraActiveControllers = v);
        Set(row.ActiveArea, d.ActiveArea, v => row.ActiveArea = v);
        if (Edited(x => x.SortOrder) || (free && !ordered.Contains(d.ParentKey ?? "") && !ordered.Contains(row.ParentKey ?? "")))
            Set(row.SortOrder, d.SortOrder, v => row.SortOrder = v);
        if (free || Edited(x => x.ParentKey)) Set(row.ParentKey, d.ParentKey, v => row.ParentKey = v);
        if (free || Edited(x => x.Icon)) Set(row.Icon, d.Icon, v => row.Icon = v);
        if (Edited(x => x.BadgeKey)) Set(row.BadgeKey, d.BadgeKey, v => row.BadgeKey = v);
        if (Edited(x => x.HiddenByDefault)) Set(row.IsActive, !d.HiddenByDefault, v => row.IsActive = v);
        // SCRUM-1387: a title an administrator left empty is the definition's
        if (free || row.TitleEn is null || Edited(x => x.TitleEn)) Set(row.TitleEn, d.TitleEn, v => row.TitleEn = v);
        if (free || row.TitleFa is null || Edited(x => x.TitleFa)) Set(row.TitleFa, d.TitleFa, v => row.TitleFa = v);
        return dirty;
    }

    public async Task<NavigationMenuResult> UpdateAsync(NavigationMenuItemEditInput input, CancellationToken ct = default)
    {
        var row = await _ctx.NavigationMenuItems.FirstOrDefaultAsync(x => x.Key == input.Key, ct);
        if (row == null) return NavigationMenuResult.Fail("Nav_Err_NotFound");
        if (!IsValidIcon(input.Icon)) return NavigationMenuResult.Fail("Nav_Err_Icon");
        if (Trim(input.TitleEn)?.Length > 200 || Trim(input.TitleFa)?.Length > 200) return NavigationMenuResult.Fail("Nav_Err_TitleTooLong");

        var parentCheck = await ValidateParentAsync(row, input.ParentKey, ct);
        if (parentCheck != null) return parentCheck;

        if (!string.IsNullOrEmpty(input.RowVersion))
            _ctx.Entry(row).Property(x => x.RowVersion).OriginalValue = Convert.FromBase64String(input.RowVersion);

        if (!string.Equals(row.ParentKey, Trim(input.ParentKey), StringComparison.Ordinal))
        {
            row.ParentKey = Trim(input.ParentKey);
            row.SortOrder = await NextSortOrderAsync(row.ParentKey, ct);   // انتقال به انتهای والد تازه
        }
        row.TitleEn = Trim(input.TitleEn);
        row.TitleFa = Trim(input.TitleFa);
        row.Icon = Trim(input.Icon);
        row.BadgeKey = Trim(input.BadgeKey);
        row.IsActive = input.IsActive;
        row.ModifiedDate = _clock.GetLocalNow().LocalDateTime;

        return await SaveAsync(ct);
    }

    public async Task<NavigationMenuResult> MoveAsync(string key, bool up, CancellationToken ct = default)
    {
        var row = await _ctx.NavigationMenuItems.FirstOrDefaultAsync(x => x.Key == key, ct);
        if (row == null) return NavigationMenuResult.Fail("Nav_Err_NotFound");

        var siblings = await _ctx.NavigationMenuItems.Where(x => x.ParentKey == row.ParentKey)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.NavigationMenuItemId).ToListAsync(ct);
        var index = siblings.FindIndex(x => x.NavigationMenuItemId == row.NavigationMenuItemId);
        var target = up ? index - 1 : index + 1;
        if (target < 0 || target >= siblings.Count) return NavigationMenuResult.Ok();   // ابتدای/انتهای فهرست: بدون تغییر

        // شماره‌گذاری دوباره‌ی هم‌والدها (ترتیب‌های تکراری قدیمی هم یکتا می‌شوند)، سپس جابه‌جایی
        (siblings[index], siblings[target]) = (siblings[target], siblings[index]);
        for (var i = 0; i < siblings.Count; i++)
        {
            var order = (i + 1) * 10;
            if (siblings[i].SortOrder != order) { siblings[i].SortOrder = order; siblings[i].ModifiedDate = _clock.GetLocalNow().LocalDateTime; }
        }
        return await SaveAsync(ct);
    }

    public async Task<NavigationMenuResult> AddCustomLinkAsync(NavigationMenuCustomLinkInput input,
        Func<string, Task<bool>> permissionExists, Func<string?, string, string, bool> routeExists, CancellationToken ct = default)
    {
        var titleEn = Trim(input.TitleEn);
        var titleFa = Trim(input.TitleFa);
        if (titleEn == null || titleFa == null) return NavigationMenuResult.Fail("Nav_Err_TitleRequired");
        if (titleEn.Length > 200 || titleFa.Length > 200) return NavigationMenuResult.Fail("Nav_Err_TitleTooLong");
        if (!IsValidIcon(Trim(input.Icon))) return NavigationMenuResult.Fail("Nav_Err_Icon");

        var area = Trim(input.Area);
        var controller = Trim(input.Controller);
        var action = Trim(input.Action) ?? "Index";
        if (controller == null || !RoutePart.IsMatch(controller) || !RoutePart.IsMatch(action) || (area != null && !RoutePart.IsMatch(area))
            || !routeExists(area, controller, action))
            return NavigationMenuResult.Fail("Nav_Err_Route");

        var rule = NavigationVisibilityRules.Always;
        var permission = Trim(input.RequiredPermission);
        if (permission != null)
        {
            if (!PermissionPattern.IsMatch(permission) || !await permissionExists(permission)) return NavigationMenuResult.Fail("Nav_Err_Permission");
            rule = "Perm:" + permission;
        }

        var parent = await _ctx.NavigationMenuItems.FirstOrDefaultAsync(x => x.Key == input.ParentKey, ct);
        if (parent == null || parent.Kind == NavigationMenuItemKinds.Link) return NavigationMenuResult.Fail("Nav_Err_Parent");

        _ctx.NavigationMenuItems.Add(new NavigationMenuItem
        {
            Key = CustomKeyPrefix + Guid.NewGuid().ToString("N")[..12],
            ParentKey = parent.Key,
            Kind = NavigationMenuItemKinds.Link,
            SortOrder = await NextSortOrderAsync(parent.Key, ct),
            TitleKey = titleEn,
            TitleEn = titleEn,
            TitleFa = titleFa,
            Icon = Trim(input.Icon) ?? "bi-link-45deg",
            Area = area,
            Controller = controller,
            Action = action,
            VisibilityRule = rule,
            IsActive = true,
            IsSystem = false
        });
        return await SaveAsync(ct);
    }

    public async Task<NavigationMenuResult> DeleteCustomAsync(string key, CancellationToken ct = default)
    {
        var row = await _ctx.NavigationMenuItems.FirstOrDefaultAsync(x => x.Key == key, ct);
        if (row == null) return NavigationMenuResult.Fail("Nav_Err_NotFound");
        if (row.IsSystem) return NavigationMenuResult.Fail("Nav_Err_SystemItem");
        _ctx.NavigationMenuItems.Remove(row);
        return await SaveAsync(ct);
    }

    public async Task<IReadOnlyList<string>> GetViewPermissionNamesAsync(CancellationToken ct = default)
        => await _ctx.Permissions.AsNoTracking()
            .Where(p => p.IsActive && p.ActionName == "View")
            .Select(p => p.ResourceName + ".View")
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct);

    private async Task<NavigationMenuResult?> ValidateParentAsync(NavigationMenuItem row, string? parentKey, CancellationToken ct)
    {
        parentKey = Trim(parentKey);
        if (parentKey == null)
            // سطح بالا: بخش‌ها و پیوندها مجازند؛ زیرتیتر فقط داخل بخش معنا دارد
            return row.Kind == NavigationMenuItemKinds.Subheading ? NavigationMenuResult.Fail("Nav_Err_Parent") : null;

        if (string.Equals(parentKey, row.Key, StringComparison.OrdinalIgnoreCase)) return NavigationMenuResult.Fail("Nav_Err_Parent");
        var parent = await _ctx.NavigationMenuItems.AsNoTracking().FirstOrDefaultAsync(x => x.Key == parentKey, ct);
        if (parent == null) return NavigationMenuResult.Fail("Nav_Err_Parent");

        // بخش فقط سطح بالا؛ زیرتیتر فقط زیر بخش؛ پیوند زیر بخش یا زیرتیتر
        var ok = row.Kind switch
        {
            NavigationMenuItemKinds.Section => false,
            NavigationMenuItemKinds.Subheading => parent.Kind == NavigationMenuItemKinds.Section,
            _ => parent.Kind is NavigationMenuItemKinds.Section or NavigationMenuItemKinds.Subheading
        };
        return ok ? null : NavigationMenuResult.Fail("Nav_Err_Parent");
    }

    private async Task<int> NextSortOrderAsync(string? parentKey, CancellationToken ct)
        => (await _ctx.NavigationMenuItems.Where(x => x.ParentKey == parentKey).MaxAsync(x => (int?)x.SortOrder, ct) ?? 0) + 10;

    private async Task<NavigationMenuResult> SaveAsync(CancellationToken ct)
    {
        try
        {
            await _ctx.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _ctx.ChangeTracker.Clear();
            return NavigationMenuResult.Fail("Nav_Err_Concurrency");
        }
        _cache.Remove(CacheKey);
        _hydration?.Clear();
        return NavigationMenuResult.Ok();
    }

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static NavigationMenuItemDto Map(NavigationMenuItem x) => new()
    {
        Id = x.NavigationMenuItemId, Key = x.Key, ParentKey = x.ParentKey, Kind = x.Kind, SortOrder = x.SortOrder, TitleKey = x.TitleKey,
        TitleEn = x.TitleEn, TitleFa = x.TitleFa, Icon = x.Icon, Area = x.Area, Controller = x.Controller, Action = x.Action,
        ExternalPath = x.ExternalPath, OpenInNewTab = x.OpenInNewTab, VisibilityRule = x.VisibilityRule,
        IsDefaultForController = x.IsDefaultForController, ExtraActiveControllers = x.ExtraActiveControllers, ActiveArea = x.ActiveArea,
        BadgeKey = x.BadgeKey, IsActive = x.IsActive, IsSystem = x.IsSystem,
        RowVersion = x.RowVersion is { Length: > 0 } ? Convert.ToBase64String(x.RowVersion) : null
    };
}
