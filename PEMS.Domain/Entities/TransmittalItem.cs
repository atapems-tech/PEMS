namespace PEMS.Domain.Entities;

public class TransmittalItem
{
    public int TransmittalItemId { get; set; }

    public int TransmittalId { get; set; }
    public Transmittal? Transmittal { get; set; }

    public int DocumentId { get; set; }

    public Document? Document { get; set; }

    public string RevisionNo { get; set; } = "00";

    public string? Remarks { get; set; }

    // پیش از این فقط RevisionNo (رشته) در لحظه‌ی ساخت ذخیره می‌شد - که خودش درست و تغییرناپذیر است (تست موجود CreateAsync_SnapshotsRevisionNoAtTimeOfCreation
    // این را اثبات می‌کند) اما هیچ ارجاعی به خودِ DocumentRevision یا فایل رسمی‌اش نداشت. این فیلدها هم‌زمان با RevisionNo (در همان لحظه‌ی ساخت آیتم، نه
    // دیرتر) پر می‌شوند و دیگر هرگز تغییر نمی‌کنند - even ReissueAsync آن‌ها را عیناً کپی می‌کند، نه این‌که دوباره Resolve کند.

    public int? DocumentRevisionId { get; set; }
    public DocumentRevision? DocumentRevision { get; set; }

    public int? DocumentAttachmentId { get; set; }
    public DocumentAttachment? DocumentAttachment { get; set; }

    public string? SnapshotFileName { get; set; }
    public string? SnapshotFileHash { get; set; }
    public long? SnapshotFileSize { get; set; }
}
