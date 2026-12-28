using PEMS.Application.DTOs;
using PEMS.Domain.Entities;

namespace PEMS.Application.Interfaces;

/// <summary>ماژول‌های کسب‌وکاری هرگز این Interface را مستقیم نمی‌بینند - فقط از طریق IEnterpriseFileStorageService. relativePath همیشه نسبت به RootPath همان
/// Provider است، نه یک مسیر مطلق.</summary>
public interface IStorageProviderClient
{
    Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default);

    Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default);

    Task DeleteAsync(string relativePath, CancellationToken cancellationToken = default);

    // طبق بند ۱۵: هرگز Exception خام از این متد بیرون نمی‌آید - همیشه یک نتیجه‌ی گام‌به‌گام
    Task<StorageHealthResultDto> TestConnectionAsync(CancellationToken cancellationToken = default);
}

/// <summary>رمزگشایی EncryptedPassword هم همین‌جا (نه در Domain/DTO) انجام می‌شود.</summary>
public interface IStorageProviderClientFactory
{
    IStorageProviderClient Create(StorageProvider provider);
}
