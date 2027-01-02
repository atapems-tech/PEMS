using System.IO.Compression;
using PEMS.Licensing.Crypto;
using PEMS.Licensing.Evaluation;
using PEMS.Licensing.Formats;

namespace PemsVendorTool.Core;

public sealed record IssueOptions(
    string Edition,
    List<string> Modules,
    Dictionary<string, int> Limits,
    string Type,
    DateTimeOffset NotBefore,
    DateTimeOffset? NotAfter,
    DateTimeOffset? UpdatesUntil,
    List<string> AllowedDeployments,
    string? OperatorNote,
    string? CustomerRef = null,
    List<ModuleUpdates>? ModuleUpdates = null,
    bool Test = false);

public sealed record IssueResult(bool Issued, string? FileText, string? LicenceId, ValidationReport Report, string? Error);

/// <summary>Issues a .pemslic (design 9.3). The ledger row, nonce, supersede and audit entry are one transaction with the signature.</summary>
public sealed class LicenseIssuer
{
    private readonly Ledger _ledger;
    private readonly RequestValidator _validator;
    private readonly TimeProvider _time;

    public LicenseIssuer(Ledger ledger, RequestValidator validator, TimeProvider time)
    {
        _ledger = ledger;
        _validator = validator;
        _time = time;
    }

    public IssueResult Issue(string requestText, IssueOptions options, VendorSigner signer, string operatorName)
    {
        var now = _time.GetUtcNow();
        var report = _validator.Validate(requestText, now, options.CustomerRef, options.Test);   // never trust what the UI showed earlier: validate again at issue time
        if (report.HasFailures || report.Payload is null) return new IssueResult(false, null, null, report, "The request has failing checks.");
        if (report.HasWarnings && string.IsNullOrWhiteSpace(options.OperatorNote))
            return new IssueResult(false, null, null, report, "The request has warnings: an operator note is required.");
        var error = ValidateOptions(options);
        if (error is not null) return new IssueResult(false, null, null, report, error);

        var req = report.Payload;
        if (_ledger.GetCustomer(req.Customer.CustomerRef) is not { } customer) return new IssueResult(false, null, null, report, "Choose the client.");
        using var c = _ledger.Open();
        using var t = c.BeginTransaction();
        var seq = _ledger.NextIssueSeq(c, t);
        var licenceId = $"LIC-{seq:000000}";

        var previous = req.PreviousLicenceId is null ? null : _ledger.GetLicence(req.PreviousLicenceId);
        if (options.Test && previous is { Test: false }) previous = null;   // the licence of the client's own server goes on beside its test installation
        var transferCount = (previous?.TransferCount ?? 0) + (req.RequestType == RequestTypes.Transfer && !options.Test ? 1 : 0);

        var payload = new LicensePayload(
            licenceId, seq, now, signer.KeyId, req.Nonce, LicenseVerifier.Hash(report.PayloadBytes!),
            new LicenceCustomer(customer.CustomerRef, customer.Name),
            new BindingInfo(req.Install.InstallId, InstallKeyVerifier.PublicKeyHash(req.Install.InstallPub), req.Fingerprint,
                new DeploymentInfo(req.Fingerprint.Platform, req.Fingerprint.Virtualization, options.AllowedDeployments)),
            new GrantInfo(options.Edition, options.Modules, options.Limits),
            options.Type, new ValidityInfo(options.NotBefore, options.NotAfter), new MaintenanceInfo(options.UpdatesUntil, options.ModuleUpdates),
            transferCount, previous?.LicenceId, new List<string>());

        var text = SignedFileCodec.Create(FileFormats.Licence, LicenseJson.ToBytes(payload), FileFormats.AlgVendor, signer.KeyId, signer.Sign);

        _ledger.InsertLicence(c, t, new LedgerRow(seq, licenceId, customer.CustomerRef, req.Install.InstallId, req.Fingerprint.FpHash, signer.KeyId,
            options.Edition, string.Join(",", options.Modules), options.Type, options.NotBefore, options.NotAfter, options.UpdatesUntil, "active", now,
            req.Nonce, req.RequestType, transferCount, req.Seal.Counter, req.Seal.AuditHead, options.OperatorNote, false, options.Test), text);
        if (previous is not null && previous.Status == "active") _ledger.SetStatus(c, t, previous.LicenceId, "superseded");
        _ledger.RegisterNonce(c, t, req.Nonce, req.Install.InstallId, req.RequestType, now, req.Seal.Counter, req.Seal.AuditHead, customer.CustomerRef);
        _ledger.Audit(c, t, operatorName, "issue", licenceId,
            $"customer={customer.CustomerRef};install={req.Install.InstallId};type={options.Type};request={req.RequestType};test={options.Test};warnings={report.HasWarnings};note={options.OperatorNote}", now);
        t.Commit();
        return new IssueResult(true, text, licenceId, report, null);
    }

    /// <summary>The licence a request was answered with before; null when it has none or is not signed by its installation.</summary>
    public LedgerRow? GivenFor(ValidationReport report)
        => report.Payload is { } request && !report.Items.Any(i => i is { Name: "signature", Status: CheckStatus.Fail }) ? _ledger.AnswerTo(request.Nonce) : null;

    /// <summary>The same signed file once more, for a client that lost it. No second licence is made.</summary>
    public string GiveAgain(LedgerRow given, string operatorName)
    {
        _ledger.Record(operatorName, "give_again", given.LicenceId, "request=" + given.RequestNonce, _time.GetUtcNow());
        return _ledger.GetLicenceText(given.LicenceId)!;
    }

    public void Revoke(string licenceId, string reason, string operatorName)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        var row = _ledger.GetLicence(licenceId) ?? throw new InvalidOperationException("Unknown licence id.");
        _ledger.Record(operatorName, "revoke", licenceId, "reason=" + reason, _time.GetUtcNow(), (c, t) => _ledger.SetStatus(c, t, row.LicenceId, "revoked"));
    }

    /// <summary>Imports a licence issued before the ledger existed (plan #341): signature verified with a vendor public key, owner confirms the customer.</summary>
    /// <remarks>Without a <paramref name="customerRef"/> the licence belongs to the customer it names.</remarks>
    public (bool Ok, string Message) Import(string licenceText, string? customerRef, TrustedKeySet keys, string operatorName)
    {
        var opened = keys.Open(licenceText, FileFormats.Licence);
        if (!opened.Ok)
            return (false, opened.Failure is LicenseFailure.UnknownKey or LicenseFailure.BadSignature or LicenseFailure.UnknownAlgorithm
                ? "Rejected: the signature does not verify with any vendor key."
                : $"Rejected: {opened.Failure}");
        var p = LicenseJson.FromBytes<LicensePayload>(opened.Value!.File.PayloadBytes);
        if (p is null) return (false, "Rejected: payload unreadable.");
        if (_ledger.GetLicence(p.LicenceId) is not null) return (false, "This licence is already in the ledger.");
        if (_ledger.Licences().Any(l => l.IssueSeq == p.IssueSeq)) return (false, $"Another licence has the number {p.IssueSeq} in the ledger.");
        customerRef ??= p.Customer.CustomerRef;
        if (_ledger.GetCustomer(customerRef) is null) return (false, $"Unknown customer reference {customerRef}.");

        _ledger.Record(operatorName, "import", p.LicenceId, $"customer={customerRef};install={p.Binding.InstallId}", _time.GetUtcNow(),
            (c, t) => _ledger.InsertLicence(c, t, new LedgerRow(p.IssueSeq, p.LicenceId, customerRef, p.Binding.InstallId, p.Binding.Fingerprint.FpHash,
                p.SigningKeyId, p.Grant.Edition, string.Join(",", p.Grant.Modules), p.Type, p.Validity.NotBefore, p.Validity.NotAfter,
                p.Maintenance.UpdatesUntil, "active", p.IssuedUtc, p.RequestNonce, "import", p.TransferCount, 0, "", "imported", true), licenceText));
        return (true, "Imported.");
    }

    /// <summary>Imports one licence file, or every <c>.pemslic</c> of a zip: each for itself, so a wrong one does not stop the others.</summary>
    public IReadOnlyList<(string File, bool Ok, string Message)> ImportFile(string name, Stream content, string? customerRef, TrustedKeySet keys,
        string operatorName)
    {
        (string, bool, string) One(string file, Stream stream)
        {
            if (TextOf(stream) is not { } text) return (file, false, "Rejected: the file is too large for a licence.");
            var (ok, message) = Import(text, customerRef, keys, operatorName);
            return (file, ok, message);
        }
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return [One(name, content)];
        using var zip = new ZipArchive(content, ZipArchiveMode.Read);
        var licences = zip.Entries.Where(e => e.Name.EndsWith(".pemslic", StringComparison.OrdinalIgnoreCase)).ToList();
        if (licences.Count is 0 or > MaxLicences) throw new InvalidOperationException($"The zip holds {licences.Count} .pemslic files; 1 to {MaxLicences} are taken.");
        return licences.Select(entry =>
        {
            using var stream = entry.Open();
            return One(entry.FullName, stream);
        }).ToList();
    }

    private const int MaxLicences = 1000, MaxLicenceBytes = 64 * 1024;

    /// <summary>The text of a licence file; null when it is longer than a licence can be, whatever the zip says about its size.</summary>
    private static string? TextOf(Stream stream)
    {
        var bytes = new byte[MaxLicenceBytes + 1];
        var read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (read > MaxLicenceBytes) return null;
        using var reader = new StreamReader(new MemoryStream(bytes, 0, read));
        return reader.ReadToEnd();
    }

    /// <summary>Changes what the ledger itself says about a licence: its customer and its note. The signed file stays as it is.</summary>
    public void Change(string licenceId, string customerRef, string? note, string operatorName)
    {
        var row = _ledger.GetLicence(licenceId) ?? throw new InvalidOperationException("Unknown licence id.");
        if (_ledger.GetCustomer(customerRef) is null) throw new InvalidOperationException("Unknown customer reference.");
        _ledger.Record(operatorName, "licence_change", licenceId,
            $"before=customer {row.CustomerRef}, note {row.Note};after=customer {customerRef}, note {note}", _time.GetUtcNow(),
            (c, t) => _ledger.SetCustomerAndNote(c, t, licenceId, customerRef, note));
    }

    private static string? ValidateOptions(IssueOptions o)
    {
        if (!LicenseTypes.All.Contains(o.Type)) return "Unknown licence type.";
        if (string.IsNullOrWhiteSpace(o.Edition)) return "Edition is required.";
        if (o.AllowedDeployments.Count == 0 || o.AllowedDeployments.Any(d => d is not ("physical" or "vm" or "container"))) return "Choose at least one deployment kind (physical, vm, container).";
        if (o.Limits.ContainsKey("users")) return "There is no user limit in PEMS licences (decision C3).";
        if (LicenseTypes.IsTimeLimited(o.Type) && o.NotAfter is null) return "A term, trial or demo licence needs an end date.";
        if (o.Type == LicenseTypes.Lifetime && o.NotAfter is not null) return "A lifetime licence has no end date.";
        if (o.NotAfter is { } end && end <= o.NotBefore) return "The end date must be after the start date.";
        return o.Modules.Contains("*") ? null : o.ModuleUpdates?.FirstOrDefault(u => !o.Modules.Contains(u.Module)) is { } stray ? $"The licence does not hold the module {stray.Module}." : null;
    }
}
