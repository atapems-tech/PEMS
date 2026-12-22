using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>The one write of the transmittal that stays in code: making it with the snapshot of the official file of each document and the recipient lines. Everything else is the model documents.transmittal and its flow.</summary>
public interface ITransmittalService
{
    Task<int> CreateAsync(string transmittalNo, int projectId, string from, string to,
        string purpose, string? description, List<int> documentIds,
        bool responseRequired, List<TransmittalRecipientInput> recipients);
}
