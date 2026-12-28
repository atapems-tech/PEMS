using PEMS.Domain.Common;

namespace PEMS.Domain.Entities;

/// <summary>A place where files are stored (Local, NetworkShare, Ftp, Sftp), set by the system administrator without a change of code or appsettings.json.
/// It stands beside IFileStorageService, which stays as it is. EncryptedPassword is protected by ICredentialProtector and is never shown decrypted in a
/// DTO, view or log.</summary>
public class StorageProvider : BaseEntity
{
    public int StorageProviderId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;

    public string ProviderType { get; set; } = StorageProviderTypes.Local;

    public string? Host { get; set; }
    public int? Port { get; set; }
    public string? Username { get; set; }

    // هرگز متن‌خام - همیشه از طریق ICredentialProtector رمزنگاری/رمزگشایی می‌شود
    [Secret]
    public string? EncryptedPassword { get; set; }

    public string RootPath { get; set; } = string.Empty;

    public string? BaseUrl { get; set; }

    public bool UseSsl { get; set; }
    public bool UsePassiveMode { get; set; } = true;

    public bool AllowRead { get; set; } = true;
    public bool AllowWrite { get; set; } = true;
    public bool AllowDelete { get; set; } = true;

    public bool IsEnabled { get; set; } = true;
    public bool IsDefault { get; set; }

    public DateTime? LastHealthCheckAt { get; set; }
    public string LastHealthStatus { get; set; } = StorageHealthStatuses.Unknown;
    public string? LastHealthMessage { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedDate { get; set; } = DateTime.Now;

    public ICollection<StorageRoute> Routes { get; set; } = new List<StorageRoute>();
}

public static class StorageProviderTypes
{
    public const string Local = "Local";
    public const string NetworkShare = "NetworkShare";
    public const string Ftp = "Ftp";
    public const string Sftp = "Sftp";

    public static readonly string[] All = { Local, NetworkShare, Ftp, Sftp };

    public static bool RequiresNetworkCredentials(string providerType) =>
        providerType is Ftp or Sftp;
}

public static class StorageHealthStatuses
{
    public const string Online = "Online";
    public const string Offline = "Offline";
    public const string AuthenticationFailed = "AuthenticationFailed";
    public const string PermissionDenied = "PermissionDenied";
    public const string Disabled = "Disabled";
    public const string Unknown = "Unknown";
}
