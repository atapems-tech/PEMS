using PEMS.Application.DTOs;

namespace PEMS.Application.Interfaces;

/// <summary>File storage over several providers: a module knows which file, not where it lies. It stands beside IFileStorageService, which the older
/// controllers keep using. The physical path is always generated, {Module}/{Year}/{EntityId?}/{Guid}{Ext}, never taken from the file name the user
/// sent.</summary>
public interface IEnterpriseFileStorageService
{
    Task<EnterpriseStorageResultDto> SaveAsync(
        string module, string? documentType, int? entityId,
        string originalFileName, Stream content, string? createdBy,
        CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(int storageProviderId, string relativePath, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(int storageProviderId, string relativePath, CancellationToken cancellationToken = default);

    Task DeleteAsync(int storageProviderId, string relativePath, CancellationToken cancellationToken = default);
}
