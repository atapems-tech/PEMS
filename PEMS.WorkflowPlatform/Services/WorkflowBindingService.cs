using Microsoft.EntityFrameworkCore;
using PEMS.WorkflowPlatform.Entities;
using PEMS.WorkflowPlatform.Interfaces;

namespace PEMS.WorkflowPlatform.Services;

/// <summary>
/// Binding صریح و قطعی: (Module, EntityType, Context) → Definition [+ نسخه‌ی پین‌شده] در بازه‌ی زمانی مؤثر.
/// «Active» یعنی Binding فعال (IsActive) و در بازه‌ی EffectiveFrom/To. Binding های فعال هم‌پوشان برای یک
/// کلید مجاز نیستند (در ایجاد/فعال‌سازی رد می‌شوند) و اگر به هر دلیلی وجود داشته باشند، Resolve با
/// WorkflowBindingAmbiguousException شکست می‌خورد - هرگز «اولین مورد» انتخاب نمی‌شود.
/// </summary>
public class WorkflowBindingService : IWorkflowBindingService
{
    private static string T(string fa, string en) => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    private readonly IWorkflowDbContext _db;
    public WorkflowBindingService(IWorkflowDbContext db) { _db = db; }

    private static bool Overlaps(DateTime? aFrom, DateTime? aTo, DateTime? bFrom, DateTime? bTo)
        => (aFrom ?? DateTime.MinValue) <= (bTo ?? DateTime.MaxValue) && (bFrom ?? DateTime.MinValue) <= (aTo ?? DateTime.MaxValue);

    private async Task ValidateTargetAsync(int definitionId, int? pinnedVersionId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        if (from.HasValue && to.HasValue && from > to) throw new ArgumentException(T("EffectiveFrom باید قبل از EffectiveTo باشد.", "EffectiveFrom must be before EffectiveTo."));
        var def = await _db.WorkflowDefinitions.AsNoTracking().FirstOrDefaultAsync(d => d.WorkflowDefinitionId == definitionId, ct)
                  ?? throw new InvalidOperationException(T("تعریف یافت نشد.", "Definition not found."));
        if (!def.IsActive) throw new InvalidOperationException(T("تعریف بایگانی/غیرفعال است.", "The definition is archived or inactive."));
        if (pinnedVersionId.HasValue)
        {
            var v = await _db.WorkflowVersions.AsNoTracking().FirstOrDefaultAsync(x => x.WorkflowVersionId == pinnedVersionId, ct)
                    ?? throw new InvalidOperationException(T("نسخه‌ی پین‌شده یافت نشد.", "The pinned version was not found."));
            if (v.WorkflowDefinitionId != definitionId) throw new InvalidOperationException(T("نسخه‌ی پین‌شده متعلق به این تعریف نیست.", "The pinned version does not belong to this definition."));
            if (v.Status != WorkflowVersionStatus.Published) throw new InvalidOperationException(T("فقط نسخه‌ی Published قابل پین شدن است.", "Only a Published version can be pinned."));
        }
        else if (!await _db.WorkflowVersions.AnyAsync(v => v.WorkflowDefinitionId == definitionId && v.Status == WorkflowVersionStatus.Published, ct))
            throw new InvalidOperationException(T("تعریف هیچ نسخه‌ی Published ندارد.", "The definition has no Published version."));
    }

    private async Task EnsureNoOverlapAsync(WorkflowBinding b, CancellationToken ct)
    {
        var others = await _db.WorkflowBindings.AsNoTracking()
            .Where(x => x.IsActive && x.Module == b.Module && x.EntityType == b.EntityType && x.Context == b.Context
                        && x.WorkflowBindingId != b.WorkflowBindingId).ToListAsync(ct);
        if (others.Any(o => Overlaps(o.EffectiveFrom, o.EffectiveTo, b.EffectiveFrom, b.EffectiveTo)))
            throw new WorkflowBindingAmbiguousException(
                T($"Binding فعال هم‌پوشانی برای ({b.Module}, {b.EntityType}, {b.Context}) وجود دارد؛ ابتدا آن را غیرفعال یا بازه را اصلاح کنید.", $"An overlapping active binding exists for ({b.Module}, {b.EntityType}, {b.Context}); deactivate it or correct the date range first."));
    }

    public async Task<WorkflowBinding> CreateAsync(string module, string entityType, string context, int definitionId, int? pinnedVersionId,
        DateTime? effectiveFrom, DateTime? effectiveTo, WorkflowActor actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(module) || string.IsNullOrWhiteSpace(entityType)) throw new ArgumentException(T("Module و EntityType الزامی‌اند.", "Module and EntityType are required."));
        await ValidateTargetAsync(definitionId, pinnedVersionId, effectiveFrom, effectiveTo, ct);

        var b = new WorkflowBinding
        {
            Module = module.Trim(), EntityType = entityType.Trim(), Context = (context ?? "").Trim(), WorkflowDefinitionId = definitionId,
            PinnedVersionId = pinnedVersionId, EffectiveFrom = effectiveFrom, EffectiveTo = effectiveTo, IsActive = true, CreatedById = actor.UserId
        };
        await EnsureNoOverlapAsync(b, ct);
        _db.WorkflowBindings.Add(b);
        await _db.SaveChangesAsync(ct);
        WorkflowConfigAuditWriter.Add(_db, WorkflowConfigAuditActions.BindingCreated, actor, definitionId, pinnedVersionId, b.WorkflowBindingId,
            current: Describe(b));
        WorkflowConfigAuditWriter.Add(_db, WorkflowConfigAuditActions.Activated, actor, definitionId, pinnedVersionId, b.WorkflowBindingId, previous: "Inactive", current: "Active");
        await _db.SaveChangesAsync(ct);
        return b;
    }

    public async Task<WorkflowBinding> ChangeAsync(int bindingId, int? pinnedVersionId, DateTime? effectiveFrom, DateTime? effectiveTo, WorkflowActor actor, CancellationToken ct = default)
    {
        var b = await _db.WorkflowBindings.FirstOrDefaultAsync(x => x.WorkflowBindingId == bindingId, ct) ?? throw new InvalidOperationException(T("Binding یافت نشد.", "Binding not found."));
        var before = Describe(b);
        await ValidateTargetAsync(b.WorkflowDefinitionId, pinnedVersionId, effectiveFrom, effectiveTo, ct);
        b.PinnedVersionId = pinnedVersionId; b.EffectiveFrom = effectiveFrom; b.EffectiveTo = effectiveTo;
        if (b.IsActive) await EnsureNoOverlapAsync(b, ct);
        WorkflowConfigAuditWriter.Add(_db, WorkflowConfigAuditActions.BindingChanged, actor, b.WorkflowDefinitionId, pinnedVersionId, b.WorkflowBindingId, before, Describe(b));
        await _db.SaveChangesAsync(ct);
        return b;
    }

    public async Task DeactivateAsync(int bindingId, WorkflowActor actor, CancellationToken ct = default)
    {
        var b = await _db.WorkflowBindings.FirstOrDefaultAsync(x => x.WorkflowBindingId == bindingId, ct) ?? throw new InvalidOperationException(T("Binding یافت نشد.", "Binding not found."));
        if (!b.IsActive) return;
        b.IsActive = false; b.DeactivatedDate = DateTime.Now;
        WorkflowConfigAuditWriter.Add(_db, WorkflowConfigAuditActions.Deactivated, actor, b.WorkflowDefinitionId, b.PinnedVersionId, b.WorkflowBindingId, "Active", "Inactive");
        await _db.SaveChangesAsync(ct);
    }

    public async Task ActivateAsync(int bindingId, WorkflowActor actor, CancellationToken ct = default)
    {
        var b = await _db.WorkflowBindings.FirstOrDefaultAsync(x => x.WorkflowBindingId == bindingId, ct) ?? throw new InvalidOperationException(T("Binding یافت نشد.", "Binding not found."));
        if (b.IsActive) return;
        await ValidateTargetAsync(b.WorkflowDefinitionId, b.PinnedVersionId, b.EffectiveFrom, b.EffectiveTo, ct);
        b.IsActive = true; b.DeactivatedDate = null;
        await EnsureNoOverlapAsync(b, ct);
        WorkflowConfigAuditWriter.Add(_db, WorkflowConfigAuditActions.Activated, actor, b.WorkflowDefinitionId, b.PinnedVersionId, b.WorkflowBindingId, "Inactive", "Active");
        await _db.SaveChangesAsync(ct);
    }

    public async Task<WorkflowBindingResolution?> ResolveAsync(string module, string entityType, string context, DateTime? at = null, CancellationToken ct = default)
    {
        var now = at ?? DateTime.Now;
        var ctx = context ?? "";
        var matches = (await _db.WorkflowBindings.AsNoTracking()
                .Where(b => b.IsActive && b.Module == module && b.EntityType == entityType && b.Context == ctx).ToListAsync(ct))
            .Where(b => (b.EffectiveFrom ?? DateTime.MinValue) <= now && now <= (b.EffectiveTo ?? DateTime.MaxValue)).ToList();

        if (matches.Count == 0) return null;
        if (matches.Count > 1)
            throw new WorkflowBindingAmbiguousException(
                $"چند Binding فعال برای ({module}, {entityType}, {ctx}) وجود دارد (Id: {string.Join(", ", matches.Select(m => m.WorkflowBindingId))}).");

        var binding = matches[0];
        var def = await _db.WorkflowDefinitions.AsNoTracking().FirstAsync(d => d.WorkflowDefinitionId == binding.WorkflowDefinitionId, ct);
        if (!def.IsActive) throw new InvalidOperationException(T($"تعریف «{def.Name}» غیرفعال است.", $"The definition «{def.Name}» is inactive."));

        WorkflowVersion? version;
        if (binding.PinnedVersionId.HasValue)
        {
            version = await _db.WorkflowVersions.AsNoTracking().FirstOrDefaultAsync(v => v.WorkflowVersionId == binding.PinnedVersionId, ct);
            if (version == null || version.Status != WorkflowVersionStatus.Published)
                throw new InvalidOperationException(T($"نسخه‌ی پین‌شده‌ی Binding {binding.WorkflowBindingId} دیگر Published نیست.", $"The pinned version of binding {binding.WorkflowBindingId} is no longer Published."));
        }
        else
        {
            version = await _db.WorkflowVersions.AsNoTracking()
                .Where(v => v.WorkflowDefinitionId == def.WorkflowDefinitionId && v.Status == WorkflowVersionStatus.Published)
                .OrderByDescending(v => v.VersionNumber).FirstOrDefaultAsync(ct);
            if (version == null) throw new InvalidOperationException(T($"هیچ نسخه‌ی منتشرشده‌ای برای گردش‌کار «{def.Name}» یافت نشد.", $"No published version was found for the workflow «{def.Name}»."));
        }
        return new WorkflowBindingResolution(binding, def, version);
    }

    private static string Describe(WorkflowBinding b)
        => $"{b.Module}|{b.EntityType}|{b.Context} -> def {b.WorkflowDefinitionId} pin {(b.PinnedVersionId?.ToString() ?? "latest")} [{b.EffectiveFrom:yyyy-MM-dd}..{b.EffectiveTo:yyyy-MM-dd}]";
}
