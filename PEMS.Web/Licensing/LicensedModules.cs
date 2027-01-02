using PEMS.Application.Definitions;
using PEMS.Licensing.Evaluation;
using PEMS.Persistence.Definitions;

namespace PEMS.Web.Licensing;

/// <summary>Which modules the licence leaves out (SCRUM-133). What a module needs is the <c>license</c> of its definition as it was shipped; a module without
/// one, and a module a customer made, needs nothing. <see cref="ModuleSwitch"/> treats a module that is left out like one that is switched off.</summary>
public static class LicensedModules
{
    /// <summary>Stands in a licence for every module, also those of a later version.</summary>
    public const string All = "*";

    private static readonly OfSeeds<IReadOnlyDictionary<string, string>> Needed = new(() => InstalledSeeds.OfKind(ModuleSwitch.Kind)
        .Select(m => (m.Key, Needs: (string?)m.Payload["license"])).Where(m => m.Needs is not null)
        .ToDictionary(m => m.Key, m => m.Needs!, StringComparer.Ordinal));

    /// <summary>None while there is no licence to ask: then nothing is checked, or the gate of the requests is closed for everything.</summary>
    public static IEnumerable<string> Missing(LicenseStatus status)
        => status.State is LicenseState.NotEnforced or LicenseState.ActivationRequired || status.Modules.Contains(All) ? []
            : Needed.Value.Where(m => !status.Modules.Contains(m.Value, StringComparer.OrdinalIgnoreCase)).Select(m => m.Key);
}
