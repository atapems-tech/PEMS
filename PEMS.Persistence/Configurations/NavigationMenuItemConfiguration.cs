using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Configurations;

/// <summary>سایدبار داده‌محور: Key یکتا؛ والد با Key (نه FK) تا جابه‌جایی بین بخش‌ها ساده و بدون Cascade بماند.</summary>
public sealed class NavigationMenuItemConfiguration() : Mapping<NavigationMenuItem>(builder =>
{
    builder.HasIndex(x => x.Key).IsUnique();
    builder.HasIndex(x => new { x.ParentKey, x.SortOrder });

    builder.Length(100, x => x.Key, x => x.ParentKey, x => x.Area, x => x.Controller, x => x.Action, x => x.ActiveArea);
    builder.Length(20, x => x.Kind);
    builder.Length(150, x => x.TitleKey);
    builder.Length(200, x => x.TitleEn, x => x.TitleFa, x => x.CreatedBy, x => x.ModifiedBy);
    builder.Length(60, x => x.Icon, x => x.BadgeKey);
    builder.Length(300, x => x.ExternalPath);
    builder.Length(400, x => x.VisibilityRule);
    builder.Length(1000, x => x.ExtraActiveControllers);
});
