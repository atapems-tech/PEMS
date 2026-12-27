using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

public interface IStorageRouteResolver
{
    Task<StorageProvider> ResolveAsync(string module, string? documentType = null, CancellationToken cancellationToken = default);
}
