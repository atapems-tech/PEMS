using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>
/// AI Relationship Engine طبق سند AI Engineering Intelligence Redesign (بخش ۹):
/// زنجیره‌ی کامل روابط مهندسی را - در حد امکان از روی FK های موجود (قطعی و بدون خطا) - می‌سازد،
/// به‌علاوه امکان ثبت روابطی که AI کشف کرده ولی FK صریحی برایشان نیست.
/// </summary>
public interface IRelationshipService
{
    Task<RelationshipExplorationDto?> ExploreFromEquipmentAsync(int equipmentId);

    Task<RelationshipExplorationDto?> ExploreFromDocumentAsync(int documentId);

    Task<RelationshipExplorationDto?> ExploreFromVendorAsync(int vendorId);

    // طبق ممیزی نهایی Ownership/Traceability (§16): تا این‌جا کاوشگر فقط از Equipment/Document/Vendor
    // قابل شروع بود - زنجیره‌ی Package→Tender→Bid→Contract→NTP→Kickoff→ITP هیچ نقطه‌ی ورودی
    // مستقلی نداشت (فقط از طریق Vendor به‌صورت جزئی قابل مشاهده بود).
    Task<RelationshipExplorationDto?> ExploreFromProcurementPackageAsync(int procurementPackageId);

    Task<RelationshipExplorationDto?> ExploreFromContractAsync(int contractId);

    // جستجوی یک تگ تجهیز/شماره مدرک/نام Vendor آزاد در متن سوال کاربر - برای Chat Assistant
    Task<RelationshipExplorationDto?> ExploreByFreeTextAsync(string text);

    Task AddAIProposedRelationshipAsync(string sourceType, int sourceId, string targetType, int targetId,
        string relationshipType, double confidence);
}
