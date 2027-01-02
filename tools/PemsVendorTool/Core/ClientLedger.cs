using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

/// <summary>A file of a version that a client got: when, in which way and what came of it.</summary>
public sealed record Delivery(long Id, string CustomerRef, string Version, string File, string Sha256, DateOnly Date, string Way, string Result);

/// <summary>An installation of a client and what runs there. <see cref="Modules"/> names each module with its version.</summary>
public sealed record Deployment(string CustomerRef, string Site, string? InstallId, string Version, string Modules, DateOnly Since);

/// <summary>Who got what and what runs where, in the ledger file (<see cref="Ledger"/>). The audit entry of a change says what stood there before.</summary>
public sealed class ClientLedger
{
    public static readonly IReadOnlyList<string> Results = ["delivered", "installed", "failed"];

    private readonly Ledger _ledger;
    private readonly VersionLedger _versions;
    private readonly TimeProvider _time;

    public ClientLedger(Ledger ledger, VersionLedger versions, TimeProvider time)
    {
        (_ledger, _versions, _time) = (ledger, versions, time);
        using var c = ledger.Open();
        Ledger.Exec(c, null, """
            CREATE TABLE IF NOT EXISTS deliveries(id INTEGER PRIMARY KEY, customer_ref TEXT NOT NULL, version TEXT NOT NULL, file TEXT NOT NULL,
                sha256 TEXT NOT NULL, date TEXT NOT NULL, way TEXT NOT NULL, result TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS deployments(customer_ref TEXT NOT NULL, site TEXT NOT NULL, install_id TEXT, version TEXT NOT NULL, modules TEXT NOT NULL,
                since TEXT NOT NULL, PRIMARY KEY(customer_ref, site));
            """);
    }

    public IReadOnlyList<Delivery> Deliveries()
        => _ledger.Read("SELECT id,customer_ref,version,file,sha256,date,way,result FROM deliveries ORDER BY date DESC, id DESC", r => new Delivery(
            r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), Ledger.DayOr(r, 5)!.Value, r.GetString(6), r.GetString(7)));

    public IReadOnlyList<Deployment> Deployments()
        => _ledger.Read("SELECT customer_ref,site,install_id,version,modules,since FROM deployments ORDER BY customer_ref, site", r => new Deployment(
            r.GetString(0), r.GetString(1), Ledger.Text(r, 2), r.GetString(3), r.GetString(4), Ledger.DayOr(r, 5)!.Value));

    /// <summary>Enters that a client got a file of the library.</summary>
    public void Deliver(string customerRef, string version, string file, DateOnly date, string way, string operatorName)
    {
        var artifact = _versions.Artifacts(version).FirstOrDefault(a => a.Path == file)
            ?? throw new InvalidOperationException($"Version {version} of the library has no file {file}.");
        if (string.IsNullOrWhiteSpace(way)) throw new InvalidOperationException("Say in which way the client got it.");
        DeliverMade(customerRef, version, file, artifact.Sha256, date, way, operatorName);
    }

    /// <summary>Enters a file that was made for the client and is not in the library, as an update file.</summary>
    public void DeliverMade(string customerRef, string version, string file, string sha256, DateOnly date, string way, string operatorName)
    {
        RefuseUnknown(customerRef);
        _ledger.Record(operatorName, "delivery", customerRef, $"version={version};file={file};sha256={sha256};date={Ledger.Day(date)};way={way}",
            _time.GetUtcNow(), (c, t) => Ledger.Exec(c, t,
                "INSERT INTO deliveries(customer_ref,version,file,sha256,date,way,result) VALUES($c,$v,$f,$s,$d,$w,$r)",
                ("$c", customerRef), ("$v", version), ("$f", file), ("$s", sha256), ("$d", Ledger.Day(date)), ("$w", way), ("$r", Results[0])));
    }

    /// <summary>Enters what came of a delivery.</summary>
    public void SetResult(long id, string result, string operatorName)
    {
        var delivery = Deliveries().FirstOrDefault(d => d.Id == id) ?? throw new InvalidOperationException("There is no such delivery.");
        if (!Results.Contains(result)) throw new InvalidOperationException($"The result is one of: {string.Join(", ", Results)}.");
        _ledger.Record(operatorName, "delivery_result", delivery.CustomerRef, $"id={id};before={delivery.Result};after={result}", _time.GetUtcNow(),
            (c, t) => Ledger.Exec(c, t, "UPDATE deliveries SET result=$r WHERE id=$i", ("$r", result), ("$i", id)));
    }

    /// <summary>Enters what runs at a site of a client; the entry of the same site is replaced.</summary>
    public void Deploy(Deployment deployment, string operatorName)
    {
        RefuseUnknown(deployment.CustomerRef);
        if (string.IsNullOrWhiteSpace(deployment.Site)) throw new InvalidOperationException("Name the site.");
        if (!ProductListFile.IsVersion(deployment.Version)) throw new InvalidOperationException($"{deployment.Version} is not a version, for example 2027.1.0.");
        var before = Deployments().FirstOrDefault(d => d.CustomerRef == deployment.CustomerRef && d.Site == deployment.Site);
        _ledger.Record(operatorName, "deployment", deployment.CustomerRef, $"before={Said(before)};after={Said(deployment)}", _time.GetUtcNow(), (c, t) => Ledger.Exec(c, t,
            "INSERT OR REPLACE INTO deployments(customer_ref,site,install_id,version,modules,since) VALUES($c,$s,$i,$v,$m,$d)",
            ("$c", deployment.CustomerRef), ("$s", deployment.Site), ("$i", deployment.InstallId), ("$v", deployment.Version), ("$m", deployment.Modules),
            ("$d", Ledger.Day(deployment.Since))));
    }

    /// <summary>Enters the server a licence was made for, with the version its request names.</summary>
    public void Licensed(LedgerRow licence, string site, string version, string operatorName)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var since = Deployments().FirstOrDefault(d => d.InstallId == licence.InstallId && d.Version == version)?.Since ?? today;
        Deploy(new Deployment(licence.CustomerRef, site.Trim(), licence.InstallId, version, licence.Modules, since), operatorName);
    }

    private static string Said(Deployment? d)
        => d is null ? "none" : $"{d.Site}, {d.Version}, modules {d.Modules}, install id {d.InstallId}, since {Ledger.Day(d.Since)}";

    private void RefuseUnknown(string customerRef)
    {
        if (_ledger.GetCustomer(customerRef) is null) throw new InvalidOperationException($"There is no customer {customerRef}: register the customer first.");
    }
}
