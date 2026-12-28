using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

/// <summary>A file server or folder an administrator registered.</summary>
public interface IStorageProviderClient
{
    /// <summary>Tries the server step by step. It never throws: a failed step is in the result.</summary>
    Task<StorageHealthResultDto> TestConnectionAsync(CancellationToken cancellationToken = default);
}

/// <summary>Makes the client of a provider; the only place its password is decrypted.</summary>
public interface IStorageProviderClientFactory
{
    IStorageProviderClient Create(StorageProvider provider);
}
