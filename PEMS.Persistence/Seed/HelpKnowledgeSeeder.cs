using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Domain.Entities;
using PEMS.Persistence.Context;

namespace PEMS.Persistence.Seed;

/// <summary>
/// SCRUM-1139 (Robust DEC B13): the engineering knowledge layer (17 concepts, 4 discipline guides, 8 standard articles, their categories and links) ships as
/// help-article definitions (help-article/core/help-concepts, help-disciplines, help-standards: one bundle per category since SCRUM-1232), which HelpArticleApplier writes at start, before this seeder.
/// What stays here is the record behind each standard article (HelpStandardReference: identifier, issuing organization, edition, official address, module,
/// applicability, verification and implementation status, evidence), because a definition may not carry an external address; where it goes is the open
/// decision SCRUM-1141. Idempotent: a record is added only when its standard article exists and has none, keyed by identifier.
/// </summary>
public static class HelpKnowledgeSeeder
{
    private sealed record Std(
        string Code, string Identifier, string IssuingOrg, string Edition, string OfficialUrl,
        string RelatedModule, string Applicability, string Verification, string ImplStatus, string? EvidencePath);

    private static readonly Std[] Standards =
    [
        new("standard-iso-14224", "ISO 14224", "International Organization for Standardization (ISO)", "2016", "https://www.iso.org/standard/64076.html", "CMMS / Reliability & Maintenance", "Applicable", "OfficialSourceVerified", "ConceptuallyMapped", "PEMS.Domain/Entities/RcmFmea.cs (FailureMode/FailureCause/FailureMechanism/FailureEffect taxonomy); CLAUDE.md documents WorkOrder as \"aligned with ISO 14224\" (FailureModeCode/FailureCauseCode/RootCause)"),
        new("standard-sae-ja1011", "SAE JA1011", "SAE International", "2024 (most recent per search; earlier editions exist)", "https://www.sae.org/standards/ja1011_202411-evaluation-criteria-reliability-centered-maintenance-rcm-processes", "CMMS / Reliability & Maintenance", "Applicable", "OfficialSourceVerified", "ConceptuallyMapped", "PEMS.Persistence/Servises/RCMService.cs; PEMS.Domain/Entities/RcmFmea.cs (RCMAnalysis/RCMDecision)"),
        new("standard-sae-ja1012", "SAE JA1012", "SAE International", "2011", "https://www.sae.org/standards/ja1012-a-guide-reliability-centered-maintenance-rcm-standard/", "CMMS / Reliability & Maintenance", "ReferenceOnly", "OfficialSourceVerified", "NotVerified", null),
        new("standard-iso-55001", "ISO 55001", "International Organization for Standardization (ISO)", "2014 (2024 edition also exists per ISO)", "https://www.iso.org/standard/55089.html", "CMMS / Reliability & Maintenance", "PotentiallyApplicable", "OfficialSourceVerified", "NotImplemented", null),
        new("standard-iso-9001", "ISO 9001", "International Organization for Standardization (ISO)", "2015 (referenced in code); ISO 9001:2026 is now the current edition per ISO", "https://www.iso.org/standard/62085.html", "CMMS / Quality", "Applicable", "OfficialSourceVerified", "ConceptuallyMapped", "PEMS.Persistence/Definitions/System/flow/core/quality.ncr-critical-approval.json (independent QA manager approval of a Critical NCR, ISO 9001 §8.7)"),
        new("standard-api-510", "API 510", "American Petroleum Institute (API)", "11th Edition, October 2022", "https://www.api.org/products-and-services/standards/important-standards-announcements/standard510", "CMMS / Inspection", "PotentiallyApplicable", "OfficialSourceVerified", "NotImplemented", null),
        new("standard-iec-61508", "IEC 61508", "International Electrotechnical Commission (IEC)", "Current per IEC (multi-part standard)", "https://webstore.iec.ch/en/publication/24241", "CMMS / Instrumentation & Control", "PotentiallyApplicable", "OfficialSourceVerified", "PartiallyRelated", "PEMS.Web/Controllers/InstrumentController.cs (instrument.SIL = form.SIL)"),
        new("standard-iec-61511", "IEC 61511", "International Electrotechnical Commission (IEC)", "2016 (Part 1)", "https://webstore.iec.ch/en/publication/24241", "CMMS / Instrumentation & Control", "PotentiallyApplicable", "OfficialSourceVerified", "NotImplemented", null)
    ];

    public static async Task SeedAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<PEMSDbContext>();

        foreach (var s in Standards)
        {
            if (await db.HelpStandardReferences.AnyAsync(x => x.Identifier == s.Identifier)) continue;
            var article = await db.HelpArticles.FirstOrDefaultAsync(x => x.Code == s.Code);
            if (article == null || await db.HelpStandardReferences.AnyAsync(x => x.HelpArticleId == article.HelpArticleId)) continue;

            db.HelpStandardReferences.Add(new HelpStandardReference
            {
                HelpArticleId = article.HelpArticleId,
                Identifier = s.Identifier,
                IssuingOrganization = s.IssuingOrg,
                EditionOrYear = s.Edition,
                OfficialReferenceUrl = s.OfficialUrl,
                RelatedModule = s.RelatedModule,
                ApplicabilityStatus = s.Applicability,
                VerificationStatus = s.Verification,
                PEMSImplementationStatus = s.ImplStatus,
                EvidencePath = s.EvidencePath,
                CreatedDate = DateTime.Now
            });
            await db.SaveChangesAsync();
        }

        // Increment 3A.1: a record seeded earlier as PublisherMetadataVerified is corrected to the verified status (idempotent; the article is not touched)
        var verification = Standards.ToDictionary(s => s.Identifier, s => s.Verification);
        foreach (var existing in await db.HelpStandardReferences.ToListAsync())
            if (verification.TryGetValue(existing.Identifier, out var status) && existing.VerificationStatus != status)
                existing.VerificationStatus = status;
        await db.SaveChangesAsync();
    }
}
