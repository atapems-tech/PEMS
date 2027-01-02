using System.Text.Json;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>The newest report of a site.</summary>
public sealed record SiteReport(string CustomerRef, string Site, VersionReport Report);

/// <summary>Takes in the reports clients send (<see cref="VersionReportFile"/>): what runs at the site, and what came of the files it got.</summary>
public sealed class ReportLedger
{
    private readonly Ledger _ledger;
    private readonly ClientLedger _clients;
    private readonly TimeProvider _time;

    public ReportLedger(Ledger ledger, ClientLedger clients, TimeProvider time)
    {
        (_ledger, _clients, _time) = (ledger, clients, time);
        using var c = ledger.Open();
        Ledger.Exec(c, null, """
            CREATE TABLE IF NOT EXISTS reports(customer_ref TEXT NOT NULL, site TEXT NOT NULL, content TEXT NOT NULL, PRIMARY KEY(customer_ref, site));
            CREATE TABLE IF NOT EXISTS decisions(customer_ref TEXT NOT NULL, site TEXT NOT NULL, place TEXT NOT NULL, content TEXT NOT NULL,
                PRIMARY KEY(customer_ref, site, place));
            """);
    }

    public IReadOnlyList<SiteReport> Newest()
        => _ledger.Read("SELECT customer_ref,site,content FROM reports ORDER BY customer_ref, site", r => new SiteReport(
            r.GetString(0), r.GetString(1), JsonSerializer.Deserialize<VersionReport>(r.GetString(2), LicenseJson.Options)!));

    public SiteReport? Of(string customerRef, string site) => Newest().FirstOrDefault(r => r.CustomerRef == customerRef && r.Site == site);

    /// <summary>What was chosen for the conflicts of the newest report of a site; a choice for another part of the client does not count any more.</summary>
    public IReadOnlyList<ConflictDecision> Decisions(string customerRef, string site)
    {
        if (Of(customerRef, site)?.Report.Attempt is not { } attempt) return [];
        var made = _ledger.Read("SELECT content,customer_ref,site FROM decisions ORDER BY place", r => (Customer: r.GetString(1), Site: r.GetString(2),
            Decision: JsonSerializer.Deserialize<ConflictDecision>(r.GetString(0), LicenseJson.Options)!));
        var chosen = made.Where(d => d.Customer == customerRef && d.Site == site).Select(d => d.Decision).ToList();
        // those of the file before were applied there on the copy only, so the next file brings them again
        return [.. chosen.Where(d => attempt.Conflicts.Any(d.IsFor)), .. attempt.Applied.Where(a => attempt.Conflicts.All(c => c.Place != a.Place))];
    }

    /// <summary>The conflicts of a site nobody chose for yet: no update file is made before.</summary>
    public IReadOnlyList<UpdateConflict> Undecided(string customerRef, string site)
    {
        var made = Decisions(customerRef, site);
        return Of(customerRef, site)?.Report.Attempt is { } attempt && attempt.Result != "Done" ? attempt.Conflicts.Where(c => !made.Any(d => d.IsFor(c))).ToList() : [];
    }

    /// <summary>Enters a choice for a conflict of the newest report.</summary>
    public void Decide(string customerRef, string site, ConflictDecision decision, string operatorName)
    {
        if (Of(customerRef, site)?.Report.Attempt?.Conflicts.Any(decision.IsFor) != true) throw new InvalidOperationException("The newest report of this site has no such conflict.");
        if (decision.Choice == ConflictChoice.Edited)
            try { using var _ = JsonDocument.Parse(decision.Content!); }
            catch (JsonException e) { throw new InvalidOperationException($"The edited part is not right: {e.Message}"); }
        _ledger.Record(operatorName, "decide", customerRef, $"site={site};place={decision.Place};choice={decision.Choice}", _time.GetUtcNow(),
            (c, t) => Ledger.Exec(c, t, "INSERT OR REPLACE INTO decisions(customer_ref,site,place,content) VALUES($c,$s,$p,$d)",
                ("$c", customerRef), ("$s", site), ("$p", decision.Place), ("$d", JsonSerializer.Serialize(decision, LicenseJson.Options))));
    }

    /// <summary>Enters a report and says what is new by it. Whose it is says its licence; for one without a licence the operator does.</summary>
    public string TakeIn(string text, string? customerRef, string? site, string operatorName)
    {
        var read = VersionReportFile.Read(text);
        if (!read.Ok) throw new InvalidOperationException($"This is no report of an installation, or it was changed on its way ({read.Failure}).");
        var report = read.Value!;
        var customer = CustomerOf(report) ?? Given(customerRef) ?? throw new InvalidOperationException("The report names no licence of this ledger: say which customer sent it.");
        var before = Known(customer, report, Given(site));
        var place = Given(site) ?? before?.Site ?? throw new InvalidOperationException("This installation is not known yet: name its site.");
        if (Newest().Any(r => r.CustomerRef == customer && r.Site == place && r.Report.CreatedUtc > report.CreatedUtc))
            throw new InvalidOperationException("A newer report of this site is here already.");

        var modules = string.Join(", ", report.Modules.Select(m => $"{m.Name} {m.Version}"));
        var runs = report.Attempt?.Result != ReportedAttempt.NotInstalled;   // of an installation that stopped nothing runs
        if (runs) _clients.Deploy(new Deployment(customer, place, report.InstallId ?? before?.InstallId, report.Product, modules, Since(report, before)), operatorName);
        _ledger.Record(operatorName, "report", customer, $"site={place};created={Ledger.Iso(report.CreatedUtc)};version={report.Product}", _time.GetUtcNow(),
            (c, t) => Ledger.Exec(c, t, "INSERT OR REPLACE INTO reports(customer_ref,site,content) VALUES($c,$s,$r)",
                ("$c", customer), ("$s", place), ("$r", JsonSerializer.Serialize(report, LicenseJson.Options))));
        if (!runs) return $"{customer}, {place}: the installation of {report.Product} stopped; what it says stands below.";
        var told = Results(customer, report, operatorName);
        return $"{customer}, {place}: {Difference(before, report.Product, modules)} {told} delivered files have a new result.";
    }

    private static string? Given(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The customer of the licence the report names; refused when another installation signed it.</summary>
    private string? CustomerOf(VersionReport report)
    {
        if (report.LicenceId is null || _ledger.GetLicence(report.LicenceId) is not { } licence) return null;
        var file = SignedFileCodec.Parse(_ledger.GetLicenceText(report.LicenceId), FileFormats.Licence);
        var binding = file.Ok ? LicenseJson.FromBytes<LicensePayload>(file.Value!.PayloadBytes)?.Binding : null;
        if (binding?.InstallPubHash != InstallKeyVerifier.PublicKeyHash(report.InstallPub))
            throw new InvalidOperationException($"The report names the licence {report.LicenceId}, but another installation signed it.");
        return licence.CustomerRef;
    }

    /// <summary>What the ledger knows of the installation: by its id, by the site, or as the only one of the customer, entered without an id.</summary>
    private Deployment? Known(string customer, VersionReport report, string? site)
    {
        var own = _clients.Deployments().Where(d => d.CustomerRef == customer).ToList();
        if (site is not null) return own.FirstOrDefault(d => d.Site == site);
        return own.FirstOrDefault(d => d.InstallId is not null && d.InstallId == report.InstallId) ?? (own is [{ InstallId: null or "" } only] ? only : null);
    }

    private static DateOnly Since(VersionReport report, Deployment? before)
        => before?.Version == report.Product ? before.Since
            : DateOnly.FromDateTime((report.Updates.FirstOrDefault(u => u.From is not null && u.Result == "Done" && u.To == report.Product)?.AtUtc ?? report.CreatedUtc).UtcDateTime);

    private static string Difference(Deployment? before, string version, string modules)
        => before is null ? $"new here, {version}."
            : before.Version != version ? $"{version}; the ledger had {before.Version}."
            : before.Modules != modules ? $"{version} as known; its modules were {before.Modules} and are {modules}." : $"{version} as known.";

    /// <summary>Enters what came of the files the customer got; the newest word about a file counts, and one that was given up still waits.</summary>
    private int Results(string customer, VersionReport report, string operatorName)
    {
        var results = report.Updates.Where(u => u.Fault != "GivenUp").GroupBy(u => u.Sha256)
            .ToDictionary(g => g.Key, g => g.MaxBy(u => u.AtUtc)!.Result == "Done" ? "installed" : "failed");
        var changed = _clients.Deliveries().Where(d => d.CustomerRef == customer && results.TryGetValue(d.Sha256, out var result) && result != d.Result).ToList();
        foreach (var delivery in changed) _clients.SetResult(delivery.Id, results[delivery.Sha256], operatorName);
        return changed.Count;
    }
}
