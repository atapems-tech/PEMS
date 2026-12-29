namespace PEMS.Domain.Entities;

public interface IStoredFile
{
    int AttachmentId { get; set; }
    string FileName { get; set; }
    string FileExtension { get; set; }
    string FilePath { get; set; }
    long FileSize { get; set; }
    string? MimeType { get; set; }
    string? FileRole { get; set; }
    string? FileHash { get; set; }
    bool IsOfficial { get; set; }
    int? UploadedById { get; set; }

    /// <summary>The number of the record the file was sent on to, of whatever kind; it says no owner.</summary>
    int? RoutedEntityId { get; set; }

    DateTime UploadDate { get; set; }
    string AIStatus { get; set; }
    bool IsActive { get; set; }
}
