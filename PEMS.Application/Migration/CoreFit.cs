using PEMS.Licensing.Formats;
using PEMS.UI.Abstractions;

namespace PEMS.Application.Migration;

/// <summary>Whether modules and core fit each other (docs/guidelines/17), in words for the reader; <see cref="VersionOrder"/> compares.</summary>
public static class CoreFit
{
    /// <summary>The first module that does not work with this core, in words: its name, the versions it fits and the core. Null when all fit.</summary>
    public static TranslatableText? Problem(IEnumerable<ListPart> parts, string core)
        => VersionOrder.Misfit(parts, core) is not { Fits: { } fits } part ? null
            : fits.To is null ? DefaultTexts.Format("version.doesNotFit", part.Name, part.Version, fits.From, core)
            : DefaultTexts.Format("version.doesNotFitRange", part.Name, part.Version, fits.From, fits.To, core);

    /// <summary>The same for what a package brings: its modules meet the core it brings itself, else the one that is installed.</summary>
    public static TranslatableText? Problem(ProductList package, string installedCore)
        => Problem(package.Parts, package.Parts.FirstOrDefault(p => p.Kind == ListPart.Core)?.Version
            ?? (package.Kind is PackageKind.Feed or PackageKind.Definitions ? installedCore : package.Product));
}
