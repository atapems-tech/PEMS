using PEMS.Licensing.Crypto;
using PEMS.Licensing.Evaluation;
using PEMS.Licensing.Fingerprint;
using PEMS.Licensing.Formats;
using PEMS.Licensing.Seal;

namespace PEMS.Licensing;

public enum CheckReason { Startup, Periodic, OnDemand }

public sealed record ApplyOutcome(bool Applied, LicenseFailure Failure, string? Detail, LicenseStatus? Status);

/// <summary>
/// The single licensing engine of the product (guideline: engines once). Startup, periodic job, middleware refresh,
/// sensitive-operation guard and the licence page all go through here. When <c>Enforce</c> is false it still builds
/// requests and verifies uploads (so the flow can be tried) but never changes state on its own and blocks nothing.
/// </summary>
public sealed class LicenseManager
{
    private readonly LicensingSettings _settings;
    private readonly SealService _seal;
    private readonly IInstallKeyStore _keys;
    private readonly Func<ISignalSource> _signals;
    private readonly TrustedKeySet _trusted;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LicenseManager(LicensingSettings settings, SealService seal, IInstallKeyStore keys, Func<ISignalSource> signals, TrustedKeySet trusted)
    {
        _settings = settings;
        _seal = seal;
        _keys = keys;
        _signals = signals;
        _trusted = trusted;
    }

    public LicensingSettings Settings => _settings;

    /// <summary>Full check (design 7.1 V1/V3). Startup and heartbeat raise the counter; a check never throws for licensing reasons.</summary>
    public async Task<LicenseStatus> CheckAsync(CheckReason reason, CancellationToken ct = default)
    {
        if (!_settings.Enforce) return LicenseStatus.NotEnforced;
        await _gate.WaitAsync(ct);
        try { return await CheckCoreAsync(reason, ct); }
        finally { _gate.Release(); }
    }

    /// <summary>The status without enforcement short-circuit: used by the licence page to show real evidence even when Enforce is false.</summary>
    public async Task<LicenseStatus> InspectAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await CheckCoreAsync(CheckReason.OnDemand, ct, mutate: false); }
        finally { _gate.Release(); }
    }

    /// <summary>The own page restores a backup now. The seal is told before, so the older database raises no alarm at the next start (design 4.4); a seal that
    /// is not in order stays as it is.</summary>
    public async Task ExpectRestoreAsync(string backup, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (await _seal.LoadAsync(ct) is { Record: { } record, Status: SealStatus.Ok or SealStatus.Repaired } check)
                await _seal.UpdateAsync(record, r => r with { RestoreExpected = true }, check.Licence, "restore_by_page", backup, ct);
        }
        finally { _gate.Release(); }
    }

    private async Task<LicenseStatus> CheckCoreAsync(CheckReason reason, CancellationToken ct, bool mutate = true)
    {
        var fingerprint = FingerprintCollector.Collect(_signals());
        var check = await _seal.LoadAsync(ct);
        var now = _seal.UtcNow;

        if (check.Record is null || check.Status is SealStatus.Invalid)
        {
            var empty = LicenseEvaluator.Evaluate(
                new EvaluationInput(null, check, null, new ClockEvaluation(now, false), FingerprintCollector.ShortForm(fingerprint.FpHash)),
                EvalSettings());
            return empty;
        }

        var record = check.Record;
        var newestEvent = (await _seal.LastEventAsync(ct))?.Utc;
        var clock = ClockGuard.Evaluate(now, record.LastSeenUtc, newestEvent, _settings.ClockTolerance);

        VerifiedLicence? verified = null;
        if (check.Licence is not null)
        {
            var result = LicenseVerifier.VerifyBinding(check.Licence,
                new VerificationContext(_trusted, record.InstallId, record.InstallPub, fingerprint));
            if (result.Ok) verified = result.Value;
        }

        if (mutate)
        {
            if (check.Status == SealStatus.RestoreSuspected && !record.RestoreSuspected)
                record = await _seal.UpdateAsync(record, r => r with
                {
                    RestoreSuspected = true, RestoreDetectedUtc = now, Counter = r.Counter + 1, LastSeenUtc = clock.EffectiveNow,
                }, check.Licence, "restore_suspected", string.Join(",", check.Notes), ct);
            else if (clock.BackwardJump)
                record = await _seal.UpdateAsync(record, r => r with { LastSeenUtc = clock.EffectiveNow }, check.Licence,
                    "clock_backward", $"system={now:O};floor={record.LastSeenUtc:O}", ct);
            else if (reason == CheckReason.Startup || now - record.LastSeenUtc >= _settings.Heartbeat)
                record = await _seal.RecordStartAsync(record, clock.EffectiveNow, check.Licence, reason == CheckReason.Startup ? "start" : "heartbeat", ct);

            if (verified is { Match.Result: not FingerprintResult.Match } v)
                await TryEventAsync(record, check.Licence, "fingerprint_" + v.Match.Result.ToString().ToLowerInvariant(),
                    string.Join(",", v.Match.ChangedSignals), ct);
        }

        var evaluated = LicenseEvaluator.Evaluate(
            new EvaluationInput(verified?.Payload, check with { Record = record }, verified?.Match, clock, FingerprintCollector.ShortForm(fingerprint.FpHash)),
            EvalSettings());

        if (verified is null && check.Licence is not null)
            evaluated = evaluated with { Reasons = evaluated.Reasons.Append(LicenseReasons.LicenceUnverifiable).ToList() };
        return evaluated;
    }

    /// <summary>The request of this installation as it stands: the one that waits for its licence, or a new one of the kind the state asks for.</summary>
    public async Task<BuiltRequest> CurrentRequestAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var fingerprint = FingerprintCollector.Collect(_signals());
            var check = await _seal.LoadAsync(ct);
            var kind = KindFor(check, fingerprint);
            return Waiting(check, fingerprint, kind, _seal.UtcNow.AddDays(-FileFormats.RequestDays)) ?? await NewRequestAsync(check, fingerprint, kind, ct);
        }
        finally { _gate.Release(); }
    }

    /// <summary>What a request of this state asks the vendor for.</summary>
    private string KindFor(SealCheck check, FingerprintInfo fingerprint)
    {
        if (check.Record is not { LicenceId: not null } record) return RequestTypes.Activation;
        if (check.Status == SealStatus.Invalid) return RequestTypes.Transfer;
        if (check.Status == SealStatus.RestoreSuspected || record.RestoreSuspected) return RequestTypes.Restore;
        var licence = LicenseVerifier.VerifyBinding(check.Licence, new VerificationContext(_trusted, record.InstallId, record.InstallPub, fingerprint));
        return licence.Value?.Match.Result switch
        {
            FingerprintResult.Invalid => RequestTypes.Transfer,
            FingerprintResult.Degraded or FingerprintResult.Tolerated => RequestTypes.Refresh,
            _ => RequestTypes.Renewal,
        };
    }

    /// <summary>The request that already waits on this machine and is not too old; before the first licence of a seal its kind is the one it was made with.</summary>
    private static BuiltRequest? Waiting(SealCheck check, FingerprintInfo fingerprint, string kind, DateTimeOffset oldest)
        => check is not { Record: { } record, Status: not SealStatus.Invalid } ? null
            : record.PendingRequests.AsEnumerable().Reverse().Select(RequestBuilder.Read)
                .FirstOrDefault(r => r?.Payload.Fingerprint.FpHash == fingerprint.FpHash && r.Payload.CreatedUtc > oldest
                    && (record.LicenceId is null || r.Payload.RequestType == kind));

    private async Task<BuiltRequest> NewRequestAsync(SealCheck check, FingerprintInfo fingerprint, string requestType, CancellationToken ct)
    {
        var usable = check.Record is not null && check.Status != SealStatus.Invalid;
        var previousLicence = usable ? null : check.Record?.LicenceId;   // from a moved image: the vendor sees what it replaces
        var record = usable ? check.Record! : await _seal.CreateAsync(fingerprint, ct);

        using var signer = _keys.Load() ?? throw new InvalidOperationException("The install key is missing.");
        var built = RequestBuilder.Build(requestType, record, fingerprint, signer, _seal.UtcNow, previousLicence, _settings.ProductVersion, _settings.BuildDate);

        // The last 8 requests can be answered. The write makes the stores equal, so what was seen between them is kept in the record.
        var restored = check.Status == SealStatus.RestoreSuspected;
        await _seal.UpdateAsync(record, r => r with
        {
            RestoreSuspected = r.RestoreSuspected || restored,
            RestoreDetectedUtc = r.RestoreDetectedUtc ?? (restored ? _seal.UtcNow : null),
            PendingRequests = r.PendingRequests.Append(built.Pending).TakeLast(8).ToList(),
        }, usable ? check.Licence : null, "request_created", requestType + ":" + built.Pending.Nonce, ct);
        return built;
    }

    /// <summary>The licence texts of an uploaded file or archive, or why it is refused.</summary>
    private static (List<string>? Texts, ApplyOutcome? Refused) TextsOf(byte[] data)
    {
        if (LicenceArchive.LooksLikeZip(data))
        {
            var extracted = LicenceArchive.Extract(data);
            return extracted.Ok ? (extracted.Value!, null) : (null, new ApplyOutcome(false, extracted.Failure, extracted.Detail, null));
        }
        return data.Length > FileFormats.MaxLicenceBytes ? (null, new ApplyOutcome(false, LicenseFailure.TooLarge, null, null))
            : ([System.Text.Encoding.UTF8.GetString(data)], null);
    }

    /// <summary>The valid licence with the highest issue number; without one, why the first text was refused.</summary>
    private static (VerifiedLicence? Chosen, string? Text, LicenseFailure Failure,
        string? Detail) Newest(List<string> texts, Func<string, LicenseResult<VerifiedLicence>> verify)
    {
        var (failure, detail) = (LicenseFailure.None, (string?)null);
        VerifiedLicence? chosen = null;
        string? chosenText = null;
        foreach (var text in texts)
        {
            var r = verify(text);
            if (!r.Ok) { if (failure == LicenseFailure.None) (failure, detail) = (r.Failure, r.Detail); }
            else if (chosen is null || r.Value!.Payload.IssueSeq > chosen.Payload.IssueSeq) (chosen, chosenText) = (r.Value, text);
        }
        return (chosen, chosenText, failure, detail);
    }

    /// <summary>Verifies and activates an uploaded .pemslic or .pemslic.zip (design 6 upload pipeline, V5).</summary>
    public async Task<ApplyOutcome> ApplyLicenceAsync(byte[] data, CancellationToken ct = default)
    {
        var (texts, refused) = TextsOf(data);
        if (texts is null) return refused!;

        await _gate.WaitAsync(ct);
        try
        {
            var check = await _seal.LoadAsync(ct);
            if (check.Record is null || check.Status == SealStatus.Invalid)
                return new ApplyOutcome(false, LicenseFailure.SealInvalid, null, null);

            var record = check.Record;
            var fingerprint = FingerprintCollector.Collect(_signals());
            var ctx = new VerificationContext(_trusted, record.InstallId, record.InstallPub, fingerprint);
            LicensePayload? current = null;
            if (check.Licence is not null && LicenseVerifier.VerifyBinding(check.Licence, ctx) is { Ok: true } cur) current = cur.Value!.Payload;

            var newestEvent = (await _seal.LastEventAsync(ct))?.Utc;
            var clock = ClockGuard.Evaluate(_seal.UtcNow, record.LastSeenUtc, newestEvent, _settings.ClockTolerance);

            var (chosen, chosenText, failure, detail) = Newest(texts,
                text => LicenseVerifier.VerifyForUpload(text, ctx, record.PendingRequests, current, clock.EffectiveNow));
            if (chosen is null) return new ApplyOutcome(false, failure, detail, null);

            var answered = record.PendingRequests.First(p => p.Nonce == chosen.Payload.RequestNonce);
            var clears = answered.RequestType is RequestTypes.Restore or RequestTypes.Transfer or RequestTypes.Activation
                or RequestTypes.Refresh or RequestTypes.Renewal;
            var next = await _seal.UpdateAsync(record, r => r with
            {
                Counter = r.Counter + 1,
                LastSeenUtc = clock.EffectiveNow,
                LicenceId = chosen.Payload.LicenceId,
                LicenceHash = chosen.Hash,
                FpEnrol = chosen.Payload.Binding.Fingerprint,
                State = "Active",
                RestoreSuspected = clears ? false : r.RestoreSuspected,
                RestoreDetectedUtc = clears ? null : r.RestoreDetectedUtc,
                PendingRequests = r.PendingRequests.Where(p => p.Nonce != answered.Nonce).ToList(),
            }, chosenText, "licence_applied", chosen.Payload.LicenceId + ":" + answered.RequestType, ct);

            var status = LicenseEvaluator.Evaluate(
                new EvaluationInput(chosen.Payload, check with { Record = next, Status = SealStatus.Ok }, chosen.Match, clock,
                    FingerprintCollector.ShortForm(fingerprint.FpHash)),
                EvalSettings());
            return new ApplyOutcome(true, LicenseFailure.None, null, status);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Update packages are allowed only for builds released up to <c>updates_until</c> (perpetual licence plus maintenance, C2): the one of
    /// <paramref name="module"/> for the package of a module, else the one of the product.</summary>
    public async Task<bool> IsBuildEntitledAsync(DateTimeOffset buildDate, string? module = null, CancellationToken ct = default)
    {
        if (!_settings.Enforce) return true;
        var status = await CheckAsync(CheckReason.OnDemand, ct);
        return status.State is LicenseState.Active or LicenseState.ActiveWarning
            && (status.UpdatesUntilOf(module) is not { } until || buildDate <= until);
    }

    /// <summary>May this version or package be installed? A free one always. A package that brings only modules asks for the end of updates of each of them;
    /// everything else asks for the one of the product.</summary>
    public async Task<bool> MayInstallAsync(ProductList list, CancellationToken ct = default)
    {
        if (list is { Free: true } or { BuildDate: null }) return true;
        var built = new DateTimeOffset(list.BuildDate.Value, TimeOnly.MinValue, TimeSpan.Zero);
        var modulesOnly = list.Parts.Count > 0 && list.Parts.All(p => p.Kind == ListPart.Module);
        foreach (var module in modulesOnly ? list.Parts.Select(p => p.Name) : new string?[] { null })
            if (!await IsBuildEntitledAsync(built, module, ct)) return false;
        return true;
    }

    private async Task TryEventAsync(SealRecord record, string? licence, string type, string data, CancellationToken ct)
    {
        // Drift events are evidence, not state; a failed write must not break a check, and a repeat of the last event is not logged again.
        try
        {
            var last = await _seal.LastEventAsync(ct);
            if (last is not null && last.Type == type
                && last.DataHash == Base64Url.Encode(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)))) return;
            await _seal.UpdateAsync(record, r => r, licence, type, data, ct);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
    }

    private EvaluationSettings EvalSettings() => new(_settings.WarningDays, _settings.RestoreGrace);
}
