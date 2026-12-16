using PEMS.Web.Navigation;

namespace PEMS.Web.Security;

/// <summary>
/// The catalogue of the visibility keys an administrator overrides per role (navigation visibility page, NavigationVisibilityResolver and NavigationVisibilityTree):
/// the modules, the CmmsIntegration items with the permission resource that gives their default, their labels, their order and the Maintenance Planning subgroup.
/// This class names keys; it decides nothing (NavigationVisibilityResolver decides).
/// B12 (SCRUM-1114, audit G10): the entries are data, the <c>visibility</c> block of the shipped sidebar menu definition (<c>sidebar-menu</c>, registered in code since SCRUM-1246); the members
/// below keep their shape and order. A null resource means the item's controller has no permission gate of its own: no default is computed, the item stays visible unless
/// an administrator overrides it (Equipment stays null on purpose: only MaintenanceEngineer holds Equipment.View, the engineering roles see it through the module gate).
/// </summary>
public static class NavigationCatalog
{
    /// <summary>The module whose items have item-level visibility.</summary>
    public const string ItemModuleKey = "CmmsIntegration";

    private static readonly MenuVisibilityCatalog Catalog = NavigationMenuDefaults.Visibility;
    private static readonly List<MenuVisibilityItem> Items = Catalog.Items.Where(i => i.Module == ItemModuleKey).ToList();

    public static readonly string[] ModuleKeys = Catalog.Modules.Select(m => m.Key).ToArray();

    /// <summary>Each CmmsIntegration item and the permission resource its controller checks (null: no gate of its own).</summary>
    public static readonly IReadOnlyDictionary<string, string?> CmmsIntegrationItemResourceMap = Items.ToDictionary(i => i.Key, i => i.Resource);

    /// <summary>The localizer key of each module: the same key the sidebar shows for it.</summary>
    public static readonly IReadOnlyDictionary<string, string> ModuleDisplayLocalizationKey = Catalog.Modules.ToDictionary(m => m.Key, m => m.TitleKey);

    /// <summary>The localizer key of each CmmsIntegration item: the same key its sidebar link shows.</summary>
    public static readonly IReadOnlyDictionary<string, string> CmmsItemDisplayLocalizationKey = Items.ToDictionary(i => i.Key, i => i.TitleKey);

    /// <summary>The items under the Maintenance Planning subheading of CmmsIntegration, in their order.</summary>
    public static readonly string[] CmmsMaintenancePlanningSubgroupItemKeys = Items.Where(i => i.Subgroup != null).Select(i => i.Key).ToArray();

    /// <summary>The order in which the CmmsIntegration items are shown.</summary>
    public static readonly string[] CmmsIntegrationItemOrder = Items.Select(i => i.Key).ToArray();
}
