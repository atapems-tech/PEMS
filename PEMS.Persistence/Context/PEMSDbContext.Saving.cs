using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PEMS.Application.Common;
using PEMS.Domain.Common;
using PEMS.Domain.Entities;

namespace PEMS.Persistence.Context;

/// <summary>What every save does besides the rows of its caller: append-only records stay as they are, who and when is stamped, and each changed row gets a
/// row in the audit log.</summary>
public partial class PEMSDbContext
{
    // این دو مقدار توسط یک Middleware ساده در PEMS.Web ابتدای هر Request از روی کاربر لاگین‌شده پر می‌شوند (نه از طریق IHttpContextAccessor داخل خود
    // Persistence، تا وابستگی اضافه به پکیج‌های ASP.NET Core در این لایه اضافه نشود).
    public int? CurrentUserId { get; set; }
    public string? CurrentUserName { get; set; }

    public override int SaveChanges()
    {
        var pending = BeforeSave();
        var result = base.SaveChanges();
        if (pending.Count > 0)
        {
            FinalizeAuditEntries(pending);
            base.SaveChanges();
        }
        return result;
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var pending = BeforeSave();
        var result = await base.SaveChangesAsync(cancellationToken);
        if (pending.Count > 0)
        {
            FinalizeAuditEntries(pending);
            await base.SaveChangesAsync(cancellationToken);
        }
        return result;
    }

    // public, the record engine (RecordAudit) leaves out the same properties in its audit rows
    public static readonly IReadOnlySet<string> NeverAuditedProperties = new HashSet<string>(StringComparer.Ordinal) { "SecurityStamp", "ConcurrencyStamp",
        "RowVersion", "PayloadJson" };
    private static readonly HashSet<string> SecuritySensitiveEntities = new(StringComparer.Ordinal) { "ApplicationUser", "IdentityUserRole`1", "RoleAssignment",
        "RolePermissionGrant", "ApplicationRole" };

    /// <summary>An audit row in the making. <c>AfterSave</c>: a changed foreign key that points at a row inserted in the same save holds EF's temporary key
    /// until the save, so its new value is read after it (name, old value). The key and the values of an inserted row likewise.</summary>
    private sealed record PendingAudit(EntityEntry Entry, string Action, string? Summary, string? Key, List<(string Name, string Old)> AfterSave);

    private List<PendingAudit> BeforeSave()
    {
        EnforceSecurityEventAppendOnly();
        ApplyCreatedDate();
        return PrepareAuditEntries();
    }

    /// <summary>SecurityEvent فقط‌افزودنی است: ویرایش یا حذف رد می‌شود. تنها فیلد قابل تغییر ForwardedToSiemAt است (علامت تحویل به SIEM).</summary>
    private void EnforceSecurityEventAppendOnly()
    {
        foreach (var entry in ChangeTracker.Entries<SecurityEvent>())
        {
            if (entry.State == EntityState.Deleted)
                throw new InvalidOperationException("SecurityEvent records are append-only and cannot be deleted.");

            if (entry.State == EntityState.Modified &&
                entry.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(SecurityEvent.ForwardedToSiemAt)))
                throw new InvalidOperationException("SecurityEvent records are append-only and cannot be modified.");
        }

        // کد بازیابی حذف نمی‌شود و هش/نمک/مالک آن عوض نمی‌شود؛ فقط مصرف یا ابطال (یک بار، از null) ثبت می‌شود.
        foreach (var entry in ChangeTracker.Entries<AdminRecoveryCode>())
        {
            if (entry.State == EntityState.Deleted)
                throw new InvalidOperationException("Recovery code records are append-only and cannot be deleted.");

            if (entry.State == EntityState.Modified && entry.Properties.Any(p => p.IsModified &&
                    (p.Metadata.Name is not (nameof(AdminRecoveryCode.UsedAtUtc) or nameof(AdminRecoveryCode.RevokedAtUtc)) || p.OriginalValue != null)))
                throw new InvalidOperationException("Recovery code records can only be marked used or revoked once.");
        }
    }

    private void ApplyCreatedDate()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added && entry.Entity.GetType().GetProperty("CreatedDate")?.PropertyType == typeof(DateTime))
                entry.Property("CreatedDate").CurrentValue = Clock.Now;

            if (entry.Entity is BaseEntity)
            {
                if (entry.State == EntityState.Added)
                    entry.Property("CreatedBy").CurrentValue = ActorName.Resolve(CurrentUserName);

                if (entry.State is EntityState.Added or EntityState.Modified)
                    entry.Property("ModifiedBy").CurrentValue = ActorName.Resolve(CurrentUserName);
            }
        }
    }

    private List<PendingAudit> PrepareAuditEntries()
    {
        var pending = new List<PendingAudit>();
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is AuditLog) continue;
            switch (entry.State)
            {
                case EntityState.Added:
                    pending.Add(new(entry, "Insert", null, null, []));
                    break;
                case EntityState.Modified:
                    var (changes, afterSave) = Changes(entry);
                    if (changes.Count + afterSave.Count > 0)   // چیزی واقعاً تغییر نکرده، نیازی به ثبت نیست
                    {
                        // whose right it is: the role and the permission of a grant that is switched on or off
                        if (IsSensitive(entry)) changes.AddRange(References(entry));
                        pending.Add(new(entry, "Update", changes.Count == 0 ? null : string.Join(" | ", changes), KeyOf(entry), afterSave));
                    }
                    break;
                case EntityState.Deleted:
                    pending.Add(new(entry, "Delete", IsSensitive(entry) ? Values(entry, p => p.OriginalValue) : null, KeyOf(entry), []));
                    break;
            }
        }
        return pending;
    }

    private void FinalizeAuditEntries(List<PendingAudit> pending)
    {
        foreach (var p in pending)
        {
            var changes = p.AfterSave.Select(d => $"{d.Name}: {d.Old} -> {p.Entry.Property(d.Name).CurrentValue?.ToString() ?? "null"}");
            var summary = p.AfterSave.Count == 0 ? p.Summary : string.Join(" | ", p.Summary is null ? changes : changes.Prepend(p.Summary));
            AuditLogs.Add(new AuditLog
            {
                EntityName = p.Entry.Entity.GetType().Name,
                EntityKeyValue = p.Key ?? KeyOf(p.Entry) ?? "",
                Action = p.Action,
                ChangedFieldsSummary = p.Action == "Insert" && IsSensitive(p.Entry) ? Values(p.Entry, v => v.CurrentValue) : summary,
                UserId = CurrentUserId,
                UserName = ActorName.Resolve(CurrentUserName),
                Timestamp = Clock.Now
            });
        }
    }

    /// <summary>The changed fields of an updated row as "Name: old -> new", and those whose new value is known only after the save.</summary>
    private static (List<string> Changes, List<(string Name, string Old)> AfterSave) Changes(EntityEntry entry)
    {
        var changes = new List<string>();
        var afterSave = new List<(string Name, string Old)>();
        // E24: مقادیر محرمانه/فنی هرگز در ممیزی ذخیره نمی‌شوند (قبلاً هش رمز قبل→بعد در ChangedFieldsSummary می‌ماند)
        foreach (var property in entry.Properties.Where(p => p.IsModified && !NeverAuditedProperties.Contains(p.Metadata.Name)))
        {
            var name = property.Metadata.Name;
            var before = property.OriginalValue?.ToString() ?? "null";
            var after = property.CurrentValue?.ToString() ?? "null";
            if (property.IsTemporary) afterSave.Add((name, before));
            else if (before != after) changes.Add(property.Metadata.IsSecret() ? $"{name}: [changed]" : $"{name}: {before} -> {after}");
        }
        return (changes, afterSave);
    }

    // E24: ایجاد/حذف موجودیت‌های امنیتی (کاربر، نقش کاربر، تخصیص نقش، مجوز نقش) مقدار فیلدهای غیرمحرمانه را هم ثبت می‌کند (چه کسی/چه چیزی/چه زمانی)
    private static bool IsSensitive(EntityEntry entry) => IsSensitive(entry.Entity.GetType().Name);

    /// <summary>Whether the audit log says the values of a new row of this entity, and whose right a change of it is.</summary>
    internal static bool IsSensitive(string entity) => SecuritySensitiveEntities.Contains(entity);

    /// <summary>A record that only grows is changed by the services that write it, never through its table.</summary>
    internal static void RefuseAppendOnly(string entity)
    {
        if (entity is nameof(SecurityEvent) or nameof(AdminRecoveryCode))
            throw new InvalidOperationException($"{entity} records are append-only and cannot be modified.");
    }

    private static string Values(EntityEntry entry, Func<PropertyEntry, object?> value)
    {
        var text = string.Join("; ", entry.Properties
            .Where(p => IsPlain(p.Metadata.ClrType) && !NeverAuditedProperties.Contains(p.Metadata.Name) && !p.Metadata.IsSecret())
            .Select(p => $"{p.Metadata.Name}={value(p)}"));
        return text.Length > 1000 ? text[..1000] : text;
    }

    private static IEnumerable<string> References(EntityEntry entry)
        => entry.Metadata.GetForeignKeys().SelectMany(key => key.Properties).Distinct().Select(p => entry.Property(p)).Where(p => !p.IsModified)
            .Select(p => $"{p.Metadata.Name}={p.CurrentValue}");

    private static bool IsPlain(Type type)
        => type.IsPrimitive || type == typeof(string) || type == typeof(int?) || type == typeof(bool?) || type == typeof(DateTime) || type == typeof(DateTime?);

    private static string? KeyOf(EntityEntry entry)
        => entry.Metadata.FindPrimaryKey() is { Properties: [var first, ..] } ? entry.Property(first.Name).CurrentValue?.ToString() : null;
}
