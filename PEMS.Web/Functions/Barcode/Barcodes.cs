using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Barcode;

/// <summary>One barcode identity (recent list, verification head).</summary>
public sealed record BarcodeRow(int BarcodeIdentityId, string Code, string Symbology, string TargetType, int TargetId, string Label, string Status, DateTime CreatedDate, int PrintCount);

/// <summary>The outcome of resolving (or verifying) a scanned code; Mismatch is true when an expected target was given and the code belongs to another.</summary>
public sealed record BarcodeResolutionRow(bool Success, string ErrorCode, string ErrorMessage, string TargetType, int? TargetId, string Label, string Status, bool Mismatch, string TargetUrl);

/// <summary>One equipment a bulk generation may cover, with whether it already has an active barcode.</summary>
public sealed record BarcodeCandidateRow(int EquipmentId, string TagNumber, string Name, string EquipmentType, bool AlreadyBarcoded);

/// <summary>SCRUM-839: one label of the label PDF (the layout is the definition barcode-label-pdf): the code, the lines and the symbol as SVG.</summary>
public sealed record BarcodeLabelRow(string Code, bool IsQr, bool IsLinear, string TitleLine, string SubtitleLine, string MetaLine, string Svg);

/// <summary>The answer of a command that leads on to a file: NewId is the value for the redirect (the id, or the ids separated by commas).</summary>
public sealed record BarcodeCommandResult(bool Success, string? Error, string NewId);


// The enterprise barcode (SCRUM-671) as operations: the reads and the machine answers of BarcodeController (the SVG, PNG and PDF label of a barcode, the label sheet of several, the resolution as JSON for the scan fields of
// other pages) are read operations served by the file host (GET /x/{key}); generating, printing (it records the print and downloads the label), bulk generation (it creates the barcodes and downloads the label sheet),
// disabling, revoking and replacing are commands. The permissions are the old ones (Barcode.View, Create, Approve, Delete).
/// <summary>SCRUM-671: what BarcodeController showed, answered and did, as operations over IBarcodeService and IBarcodeRenderingService.</summary>
public sealed class Barcodes(IBarcodeService barcodes, IBarcodeRenderingService rendering, PEMSDbContext context)
{
    private static BarcodeFileResult Refused(string error) => new(false, error, [], "", "text/plain");

    private static string TargetUrl(string? type, int? id) => type switch
    {
        "Equipment" => "/Equipment/Details/" + id, "MaterialItem" => "/p/material-item-details?id=" + id, "Warehouse" or "StorageLocation" => "/p/inventory-master-data", _ => ""
    };

    private static BarcodeLabelContent Label(BarcodeIdentityDto b)
        => new() { Code = b.Code, Symbology = b.Symbology, TitleLine = b.TargetDisplayLabel ?? $"{b.TargetType} #{b.TargetId}", SubtitleLine = b.TargetType, MetaLine = $"Generated {b.CreatedDate:yyyy-MM-dd}" };

    [PEMS.Application.Common.PemsOperation("Barcode", "Recent", "Barcode.View")]
    public async Task<List<BarcodeRow>> RecentAsync()
        => (await context.BarcodeIdentities.AsNoTracking().OrderByDescending(x => x.CreatedDate).Take(50).Select(x => new { x.BarcodeIdentityId, x.Code, x.Symbology, x.TargetType, x.TargetId, x.Status, x.CreatedDate, x.PrintCount }).ToListAsync())
            .Select(x => new BarcodeRow(x.BarcodeIdentityId, x.Code, x.Symbology, x.TargetType, x.TargetId, "", x.Status, x.CreatedDate, x.PrintCount)).ToList();

    /// <summary>The active barcode for a target record (e.g. Equipment + id), or null when none is active.</summary>
    [PEMS.Application.Common.PemsOperation("Barcode", "Active", "Barcode.View")]
    public async Task<BarcodeRow?> ActiveAsync(string targetType, int targetId)
        => await barcodes.GetActiveByTargetAsync(targetType, targetId) is { } b
            ? new BarcodeRow(b.BarcodeIdentityId, b.Code, b.Symbology, b.TargetType, b.TargetId, b.TargetDisplayLabel ?? "", b.Status, b.CreatedDate, b.PrintCount)
            : null;

    [PEMS.Application.Common.PemsOperation("Barcode", "Resolve", "Barcode.View")]
    public async Task<List<BarcodeResolutionRow>> ResolveAsync(string code, string? expectedTargetType = null, int? expectedTargetId = null)
    {
        var r = await barcodes.ResolveAsync(code);
        var mismatch = r.Success && expectedTargetType != null && expectedTargetId.HasValue
            && (!string.Equals(r.TargetType, expectedTargetType, StringComparison.OrdinalIgnoreCase) || r.TargetId != expectedTargetId);
        var barcode = r.BarcodeIdentityId.HasValue ? await barcodes.GetByIdAsync(r.BarcodeIdentityId.Value) : null;
        return [new BarcodeResolutionRow(r.Success, r.ErrorCode ?? "", r.ErrorMessage ?? "", r.TargetType ?? "", r.TargetId, barcode?.TargetDisplayLabel ?? "", r.Status ?? "", mismatch, r.Success ? TargetUrl(r.TargetType, r.TargetId) : "")];
    }

    /// <summary>The same resolution as one object (success, targetType, targetId, label) for the scan fields of other pages.</summary>
    [PEMS.Application.Common.PemsOperation("Barcode", "ResolveJson", "Barcode.View")]
    public async Task<object> ResolveJsonAsync(string code)
    {
        var r = await barcodes.ResolveAsync(code);
        if (!r.Success) return new { success = false, errorCode = r.ErrorCode, errorMessage = r.ErrorMessage };
        var barcode = await barcodes.GetByIdAsync(r.BarcodeIdentityId!.Value);
        return new { success = true, targetType = r.TargetType, targetId = r.TargetId, label = barcode?.TargetDisplayLabel };
    }

    [PEMS.Application.Common.PemsOperation("Barcode", "Svg", "Barcode.View")]
    public async Task<BarcodeFileResult> SvgAsync(int id)
        => await barcodes.GetByIdAsync(id) is { } b ? new(true, null, Encoding.UTF8.GetBytes(rendering.RenderSvg(b.Code, b.Symbology)), $"{b.Code}.svg", "image/svg+xml") : Refused("Barcode not found.");

    [PEMS.Application.Common.PemsOperation("Barcode", "Png", "Barcode.View")]
    public async Task<BarcodeFileResult> PngAsync(int id)
        => await barcodes.GetByIdAsync(id) is { } b ? new(true, null, rendering.RenderPng(b.Code, b.Symbology), $"{b.Code}.png", "image/png") : Refused("Barcode not found.");

    private static BarcodeLabelRow LabelRow(BarcodeLabelContent c, string svg)
        => new(c.Code, c.Symbology == "QR", c.Symbology != "QR", c.TitleLine, c.SubtitleLine ?? "", c.MetaLine ?? "", svg);

    [PEMS.Application.Common.PemsOperation("Barcode", "LabelPdf", "Barcode.View")]
    public async Task<List<BarcodeLabelRow>> LabelPdfAsync(int id)
        => await barcodes.GetByIdAsync(id) is { } b ? [LabelRow(Label(b), rendering.RenderSvg(b.Code, b.Symbology))] : [];

    private static List<int> Ids(string? text) => (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();

    [PEMS.Application.Common.PemsOperation("Barcode", "LabelSheet", "Barcode.View")]
    public async Task<List<BarcodeLabelRow>> LabelSheetAsync(string targetType, string ids)
    {
        var labels = new List<BarcodeLabelRow>();
        foreach (var id in Ids(ids))
        {
            if (await barcodes.GetByIdAsync(id) is not { } b) continue;
            labels.Add(LabelRow(Label(b), rendering.RenderSvg(b.Code, b.Symbology)));
            await barcodes.RecordPrintAsync(id);
        }
        return labels;
    }

    [PEMS.Application.Common.PemsOperation("Barcode", "Candidates", "Barcode.Approve")]
    public async Task<List<BarcodeCandidateRow>> CandidatesAsync(int? disciplineId = null, string? equipmentType = null, string? tagSearch = null)
    {
        if (disciplineId is null && string.IsNullOrWhiteSpace(equipmentType) && string.IsNullOrWhiteSpace(tagSearch)) return [];   // a filter is needed (the old page showed nothing without one)
        var query = context.Equipments.AsNoTracking().Where(x => x.IsActive);
        if (disciplineId.HasValue) query = query.Where(x => x.DisciplineId == disciplineId.Value);
        if (!string.IsNullOrWhiteSpace(equipmentType)) query = query.Where(x => x.EquipmentType == equipmentType);
        if (!string.IsNullOrWhiteSpace(tagSearch)) query = query.Where(x => x.TagNumber.Contains(tagSearch.Trim()));
        var list = await query.OrderBy(x => x.TagNumber).Take(200).Select(x => new { x.EquipmentId, x.TagNumber, x.Name, x.EquipmentType }).ToListAsync();
        var ids = list.Select(x => x.EquipmentId).ToList();
        var barcoded = (await context.BarcodeIdentities.AsNoTracking().Where(x => x.TargetType == "Equipment" && ids.Contains(x.TargetId) && x.Status == "Active").Select(x => x.TargetId).ToListAsync()).ToHashSet();
        return list.Select(x => new BarcodeCandidateRow(x.EquipmentId, x.TagNumber, x.Name ?? "", x.EquipmentType ?? "", barcoded.Contains(x.EquipmentId))).ToList();
    }

    [PEMS.Application.Common.PemsOperation("Barcode", "Disciplines", "Barcode.Approve")]
    public async Task<List<ReportChoiceRow>> DisciplinesAsync()
        => (await context.Disciplines.AsNoTracking().Where(x => x.IsActive).Select(x => new { x.DisciplineId, x.Name }).ToListAsync()).Select(x => new ReportChoiceRow(x.DisciplineId.ToString(CultureInfo.InvariantCulture), x.Name)).ToList();

    [PEMS.Application.Common.PemsOperation("Barcode", "EquipmentTypes", "Barcode.Approve")]
    public async Task<List<ReportChoiceRow>> EquipmentTypesAsync()
        => (await context.Equipments.AsNoTracking().Where(x => x.IsActive && x.EquipmentType != "").Select(x => x.EquipmentType).Distinct().OrderBy(x => x).ToListAsync()).Select(x => new ReportChoiceRow(x, x)).ToList();

    [PEMS.Application.Common.PemsOperation("Barcode", "Generate", "Barcode.Create")]
    public async Task<(bool Success, string? Error)> GenerateAsync(string targetType, int targetId, string symbology, int? employeeId)
    {
        try
        {
            await barcodes.GenerateAsync(targetType, targetId, string.IsNullOrWhiteSpace(symbology) ? "Code128" : symbology, employeeId);
            return (true, null);
        }
        catch (InvalidOperationException ex) { return (false, ex.Message); }
    }

    /// <summary>Records the print and leads on to the label PDF (the action redirects to the file host).</summary>
    [PEMS.Application.Common.PemsOperation("Barcode", "Print", "Barcode.Create")]
    public async Task<BarcodeCommandResult> PrintAsync(int id)
    {
        var (success, error) = await barcodes.RecordPrintAsync(id);
        return new(success, success ? null : error ?? "Barcode not found.", id.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Creates the barcodes of the chosen equipment (ids separated by commas) and leads on to their label sheet (the action redirects to the file host).</summary>
    [PEMS.Application.Common.PemsOperation("Barcode", "BulkGenerate", "Barcode.Approve")]
    public async Task<BarcodeCommandResult> BulkGenerateAsync(string equipmentIds, string symbology, int? employeeId)
    {
        var ids = Ids(equipmentIds);
        if (ids.Count == 0) return new(false, "Choose at least one equipment.", "");
        var result = await barcodes.BulkGenerateAsync("Equipment", ids, string.IsNullOrWhiteSpace(symbology) ? "Code128" : symbology, employeeId);
        return new(true, null, string.Join(",", result.BarcodeIdentityIds));
    }

    [PEMS.Application.Common.PemsOperation("Barcode", "Disable", "Barcode.Delete")]
    public Task<(bool Success, string? Error)> DisableAsync(int id, string? reason, int? employeeId) => barcodes.DisableAsync(id, reason, employeeId);
    [PEMS.Application.Common.PemsOperation("Barcode", "Revoke", "Barcode.Delete")]
    public Task<(bool Success, string? Error)> RevokeAsync(int id, string? reason, int? employeeId) => barcodes.RevokeAsync(id, reason, employeeId);

    [PEMS.Application.Common.PemsOperation("Barcode", "Replace", "Barcode.Delete")]
    public async Task<(bool Success, string? Error)> ReplaceAsync(int id, string symbology, int? employeeId)
    {
        var (barcode, error) = await barcodes.ReplaceAsync(id, string.IsNullOrWhiteSpace(symbology) ? "Code128" : symbology, employeeId);
        return barcode is not null ? (true, null) : (false, error);
    }
}
