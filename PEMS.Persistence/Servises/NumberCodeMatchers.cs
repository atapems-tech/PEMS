using Microsoft.EntityFrameworkCore;
using PEMS.Application.Numbering;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Services;

// SCRUM-1250 (wave 2, P11): the shared code-list matchers as named parts of a number pattern ({code:discipline}, {code:document-type}, {code:typology}). Each wraps the matcher the
// product already has (DisciplineMatcher, DocumentTypeMatcher, VendorDocumentTypologyMatcher), over the active rows of its list, and answers the code of the row it finds.

/// <summary>The discipline whose code or name fits a raw text.</summary>
public sealed class DisciplineNumberCodeMatcher(PEMSDbContext context) : INumberCodeMatcher
{
    public string Key => "discipline";
    public async Task<string?> CodeAsync(string? raw, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(raw) ? null : DisciplineMatcher.Match(await context.Disciplines.AsNoTracking().Where(x => x.IsActive).ToListAsync(ct), raw)?.Code;
}

/// <summary>The official document type code that fits a raw type.</summary>
public sealed class DocumentTypeNumberCodeMatcher(PEMSDbContext context) : INumberCodeMatcher
{
    public string Key => "document-type";
    public async Task<string?> CodeAsync(string? raw, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(raw) ? null : DocumentTypeMatcher.Match(await context.DocumentTypeCodes.AsNoTracking().Where(x => x.IsActive).ToListAsync(ct), raw)?.Code;
}

/// <summary>The vendor document typology code that fits a raw code.</summary>
public sealed class TypologyNumberCodeMatcher(PEMSDbContext context) : INumberCodeMatcher
{
    public string Key => "typology";
    public async Task<string?> CodeAsync(string? raw, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(raw) ? null : VendorDocumentTypologyMatcher.Match(await context.VendorDocumentTypologyCodes.AsNoTracking().Where(x => x.IsActive).ToListAsync(ct), raw)?.Code;
}
