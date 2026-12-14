namespace PEMS.Web.Functions.Supply;

/// <summary>
/// SCRUM-763: what VendorController showed. SCRUM-1321 (W1-S): moved from VendorOperations into the home of the supply functions; only the qualification history is read by a page
/// (the vendor list and head are entity grids), so only it stays. The named query supply.vendor-qualification-history reads through it.
/// </summary>
public sealed class VendorReads(VendorQualification qualification)
{
    public async Task<List<VendorQualificationHistoryItem>> QualificationHistoryAsync(int id)
    {
        var q = await qualification.GetAsync(id);
        var i = 0;
        return q?.History.Select(h => new VendorQualificationHistoryItem(++i, h.ChangeDate, h.PreviousStatus ?? "", h.NewStatus, h.Category ?? "", h.EffectiveDate, h.ExpiryDate, h.EvidenceReference ?? "", h.Reason ?? "", h.ChangedBy ?? "")).ToList() ?? [];
    }
}

/// <summary>One change of the qualification history (newest first).</summary>
public sealed record VendorQualificationHistoryItem(int Index, DateTime Date, string From, string To, string Category, DateTime? Effective, DateTime? Expiry, string Evidence, string Reason, string By);
