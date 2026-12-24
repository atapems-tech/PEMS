using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Web.Functions.Ai;

public class TableExtractionImportService : ITableExtractionImportService
{
    private readonly PEMSDbContext _context;

    public TableExtractionImportService(PEMSDbContext context)
    {
        _context = context;
    }

    public async Task<int> StageAsync(int attachmentId, string extractionMethod, List<TableExtractionRowInput> rows, int? createdById)
    {
        var attachment = await _context.DocumentAttachments.FirstOrDefaultAsync(x => x.AttachmentId == attachmentId)
            ?? throw new InvalidOperationException($"پیوست {attachmentId} یافت نشد.");

        // تمام تگ‌های Equipment و Instrument های موجود یک‌بار در حافظه بارگذاری می‌شوند تا
        // برای هر ردیف Query جدا زده نشود (N+1)
        var equipmentByNormalizedTag = await _context.Equipments
            .Select(e => new { e.EquipmentId, e.TagNumber })
            .ToListAsync();
        var normalizedLookup = equipmentByNormalizedTag
            .GroupBy(e => NormalizeTag(e.TagNumber))
            .ToDictionary(g => g.Key, g => g.First().EquipmentId);

        var equipmentIdsWithInstrument = (await _context.Instruments.Select(i => i.EquipmentId).ToListAsync()).ToHashSet();

        var batch = new TableExtractionBatch
        {
            SourceAttachmentId = attachmentId,
            SourceFileName = attachment.FileName,
            ExtractionMethod = extractionMethod,
            TotalRows = rows.Count,
            CreatedById = createdById,
            CreatedDate = DateTime.Now
        };

        foreach (var input in rows)
        {
            int? matchedEquipmentId = null;
            var status = "Unmatched";

            if (!string.IsNullOrWhiteSpace(input.TagNumber))
            {
                var normalized = NormalizeTag(input.TagNumber);
                if (normalizedLookup.TryGetValue(normalized, out var equipmentId))
                {
                    matchedEquipmentId = equipmentId;
                    status = equipmentIdsWithInstrument.Contains(equipmentId) ? "MatchedHasInstrument" : "MatchedNoInstrument";
                }
            }

            batch.Rows.Add(new TableExtractionRow
            {
                TagNumber = input.TagNumber,
                Description = input.Description,
                JunctionBox = input.JunctionBox,
                Terminal = input.Terminal,
                CableNo = input.CableNo,
                MarshallingCabinet = input.MarshallingCabinet,
                MarshallingTerminal = input.MarshallingTerminal,
                SystemCabinet = input.SystemCabinet,
                IoCard = input.IoCard,
                IoChannel = input.IoChannel,
                IoAddress = input.IoAddress,
                DcsTagNo = input.DcsTagNo,
                LoopNo = input.LoopNo,
                System = input.System,
                SignalClass = input.SignalClass,
                SpareOrHotSpare = input.SpareOrHotSpare,
                Remarks = input.Remarks,
                RawExtraJson = input.RawExtra is { Count: > 0 } ? JsonSerializer.Serialize(input.RawExtra) : null,
                MatchedEquipmentId = matchedEquipmentId,
                MatchStatus = status
            });
        }

        await _context.TableExtractionBatches.AddAsync(batch);
        await _context.SaveChangesAsync();
        return batch.TableExtractionBatchId;
    }

    // برای مقایسه‌ی تگ‌ها با نگارش‌های مختلف جداکننده - "80-ZSX-320109" و "80_ZSX_320109" باید یکی
    // تشخیص داده شوند؛ حروف/عدد نگه داشته می‌شود و بقیه حذف می‌شود
    private static string NormalizeTag(string tag) =>
        new string(tag.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
