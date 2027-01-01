using PEMS.Licensing.Formats;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Migration;

/// <summary>Whether modules and core fit each other (docs/guidelines/17). Everything that brings a part to an installation asks here: a package, the installer
/// and the updater.</summary>
public static class CoreFit
{
    public static bool Fits(CoreRange range, string core)
        => MigrationPackage.CompareVersions(core, range.From) >= 0 && (range.To is null || MigrationPackage.CompareVersions(core, range.To) <= 0);

    /// <summary>The first module that does not work with this core, in words: its name, the versions it fits and the core. Null when all fit.</summary>
    public static TranslatableText? Problem(IEnumerable<ListPart> parts, string core)
        => parts.FirstOrDefault(p => p.Fits is { } range && !Fits(range, core)) is not { Fits: { } fits } part ? null
            : fits.To is null ? DefaultTexts.Format("version.doesNotFit", part.Name, part.Version, fits.From, core)
            : DefaultTexts.Format("version.doesNotFitRange", part.Name, part.Version, fits.From, fits.To, core);

    /// <summary>The same for what a package brings: its modules meet the core it brings itself, else the one that is installed.</summary>
    public static TranslatableText? Problem(ProductList package, string installedCore)
        => Problem(package.Parts, package.Parts.FirstOrDefault(p => p.Kind == ListPart.Core)?.Version
            ?? (package.Kind is PackageKind.Feed or PackageKind.Definitions ? installedCore : package.Product));

    /// <summary>The versions an installation with these parts can go to next, the newest first: newer, reached from its version in one step, and right for
    /// every module, also for one the version does not bring.</summary>
    public static IReadOnlyList<ProductList> Next(IReadOnlyCollection<ListPart> installed, IEnumerable<ProductList> versions)
    {
        var core = installed.First(p => p.Kind == ListPart.Core).Version;
        return versions.Where(v => MigrationPackage.CompareVersions(v.Product, core) > 0
                && (v.OldestOrigin is null || MigrationPackage.CompareVersions(core, v.OldestOrigin) >= 0)
                && Problem(v.Parts.Concat(installed.Where(p => p.Kind != ListPart.Core && v.Parts.All(n => n.Name != p.Name))), v.Product) is null)
            .OrderByDescending(v => v.Product, Comparer<string>.Create(MigrationPackage.CompareVersions)).ToList();
    }
}
