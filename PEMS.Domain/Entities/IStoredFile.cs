namespace PEMS.Domain.Entities;

/// <summary>
/// SCRUM-1382: what the engines know of a stored file: its name, its place in the storage and who stored it. One table keeps every business file; its class says so with this flag, so no engine
/// names the class or its table.
/// </summary>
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
    DateTime UploadDate { get; set; }
    string AIStatus { get; set; }
    bool IsActive { get; set; }
}
