namespace PEMS.Application.Interfaces;

public interface IDocumentAIIngestionService
{
    Task ProcessAttachmentAsync(int attachmentId);
}
