using PEMS.Application.Definitions;
using PEMS.Application.DTOs;

namespace PEMS.Web.Navigation;

/// <summary>
/// B12 (SCRUM-1114, audit G10): the sidebar is data. Its sections, subheadings and links are the shipped menu definition <c>menu/core/sidebar-menu.json</c> (the start-up sync
/// installs the published menu definitions into NavigationMenuItems). This class only reads the shipped file for the callers that need the product's own sidebar without a
/// database (tests, the visibility catalogue) and keeps the retired keys the sync switches off.
/// </summary>
public static class NavigationMenuDefaults
{
    /// <summary>
    /// کلیدهای سیستمیِ حذف‌شده از منو. همگام‌سازی پیش‌فرض‌ها ردیف قدیمی آن‌ها را در دیتابیس غیرفعال می‌کند (حذف نمی‌شود).
    /// «برچسب‌ها» از منو رفت: درخت برچسب حالا داخل کارتابل نامه‌نگاری (پنل کناری و تنظیمات) مدیریت می‌شود.
    /// </summary>
    public static readonly IReadOnlyList<string> RetiredKeys = new[]
    {
        "proj.tags",
        // SCRUM-423: تدارکات، قرارداد و انبار زیر بخش واحد «تدارکات و زنجیره‌ی تأمین» (sec.procurement) رفتند. والدِ ردیف موجود را
        // همگام‌سازی عوض نمی‌کند (مالکیت مدیر)، پس کلیدها تازه‌اند و ردیف‌های قدیمی غیرفعال می‌شوند.
        "eng.package", "eng.tender", "eng.mr",
        "sec.contract", "contract.contracts", "contract.vendors", "contract.po", "contract.milestones", "contract.claims",
        "sec.inventory", "wh.dashboard", "wh.material", "wh.irn", "wh.ledger", "wh.sr", "wh.replenishment", "wh.masterdata",
        "wh.partcatalogue", "wh.partcatalogue.admin",
    };

    /// <summary>The key of the shipped menu definition that holds the product sidebar.</summary>
    public const string DefinitionKey = "sidebar-menu";

    private static readonly Lazy<string?> Payload = new(ReadShippedPayload);

    /// <summary>The sidebar items of the shipped definition, as the records the sync takes (empty when the package is not next to the application).</summary>
    public static IReadOnlyList<NavigationMenuItemDefinition> All => _all.Value;
    private static readonly Lazy<IReadOnlyList<NavigationMenuItemDefinition>> _all = new(() => Payload.Value is { } payload
        ? MenuDefinitions.From([new PublishedDefinition("menu", DefinitionKey, "core", 1, payload, "")])
        : []);

    /// <summary>The visibility block of the shipped sidebar definition (the catalogue of NavigationCatalog).</summary>
    public static MenuVisibilityCatalog Visibility => _visibility.Value;
    private static readonly Lazy<MenuVisibilityCatalog> _visibility = new(() => Payload.Value is { } payload ? MenuVisibilityCatalog.From(payload) : MenuVisibilityCatalog.Empty);

    /// <summary>
    /// The payload of <c>menu/core/sidebar-menu.json</c>: from the package next to the application (<c>definitions-system</c>), else from the source tree above it
    /// (<c>PEMS.Persistence/Definitions/System</c>, for a test run from its own folder).
    /// </summary>
    private static string? ReadShippedPayload()
    {
        var relative = Path.Combine("menu", "core", DefinitionKey + ".json");
        var candidates = new List<string> { Path.Combine(AppContext.BaseDirectory, "definitions-system", relative) };
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            candidates.Add(Path.Combine(dir.FullName, "PEMS.Persistence", "Definitions", "System", relative));
        var path = candidates.FirstOrDefault(File.Exists);
        if (path == null) return null;
        return System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))?["payload"]?.ToJsonString();
    }
}
