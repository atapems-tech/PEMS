using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using PEMS.Application.Interfaces;
using PEMS.Application.Uploads;
using PEMS.Infrastructure.FileStorage;
using PEMS.Persistence.Services;
using PEMS.UI.Components;

namespace PEMS.Web.Configuration;

/// <summary>Files that come in and where they are kept. Nothing is kept under wwwroot, so no file has a public address.</summary>
public static class StartFiles
{
    public static void AddPemsFiles(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var uploads = UploadSettings(builder.Configuration);
        services.AddUploadGuard(uploads);

        // The server takes what the guard takes, so a file is never cut off before the guard can say why
        builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = uploads.MaxRequestBytes);
        services.AddSingleton<IUploadLimits>(new UploadLimits(uploads.MaxFileSizeMb));
        services.Configure<IISServerOptions>(o => o.MaxRequestBodySize = uploads.MaxRequestBytes);
        services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = uploads.MaxRequestBytes);

        var folders = DataFolders.Of(builder.Configuration);
        var store = StoreOf(builder.Configuration);
        services.AddSingleton<IFileStorageService>(_ => new LocalFileStorageProvider(store));
        // only read, for pictures that were uploaded before the file store kept them: below uploads of wwwroot, or of the data folder once they are moved
        services.AddSingleton<IProtectedImageStore>(sp => new ProtectedImageStore(
            sp.GetRequiredService<IFileStorageService>(),
            folders.Root ?? builder.Environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")));

        services.AddKeyRing(folders.Keys);
        services.AddScoped<IPermissionService, PermissionService>();
    }

    /// <summary>The folder of the settings; left out, uploads of the data folder, or filestore below the program when there is none.</summary>
    public static string StoreOf(IConfiguration configuration)
    {
        var folders = DataFolders.Of(configuration);
        return folders.PathOf(configuration["Uploads:Store"] is { Length: > 0 } folder ? folder : folders.Uploads ?? "filestore", Directory.GetCurrentDirectory());
    }

    /// <summary>The keys that protect the sign-in cookies and the forms. In the data folder they keep one name in every version and every program folder, so an
    /// update signs nobody out, and only this machine can read them (Windows; elsewhere the rights of the folder protect them).</summary>
    private static void AddKeyRing(this IServiceCollection services, string? folder)
    {
        var keys = services.AddDataProtection();
        if (folder is not null) keys.PersistKeysToFileSystem(new DirectoryInfo(folder)).ForThisMachine();
    }

    public static void ForThisMachine(this IDataProtectionBuilder keys)
    {
        keys.SetApplicationName("PEMS");
        if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi(protectToLocalMachine: true);
    }

    private static UploadOptions UploadSettings(IConfiguration configuration)
    {
        var options = new UploadOptions
        {
            MaxFileSizeMb = configuration.RequiredInt("Uploads:MaxFileSizeMb"),
            MaxRequestSizeMb = configuration.RequiredInt("Uploads:MaxRequestSizeMb"),
            MalwareScanMode = configuration.Required("Uploads:MalwareScan:Mode"),
            MalwareScanCommand = configuration["Uploads:MalwareScan:Command"] ?? "",
            MalwareScanArguments = configuration["Uploads:MalwareScan:Arguments"] ?? "",
            MalwareScanTimeoutSeconds = configuration.RequiredInt("Uploads:MalwareScan:TimeoutSeconds"),
            MalwareScanQuarantineFolder = configuration["Uploads:MalwareScan:QuarantineFolder"] ?? "",
        };
        if (options.MaxFileSizeMb <= 0 || options.MaxRequestSizeMb < options.MaxFileSizeMb)
            throw new InvalidOperationException("Setting 'Uploads:MaxFileSizeMb' must be positive and not larger than 'Uploads:MaxRequestSizeMb'.");
        return options;
    }

    private static void AddUploadGuard(this IServiceCollection services, UploadOptions options)
    {
        services.AddSingleton(options);
        if (string.Equals(options.MalwareScanMode, MalwareScanModes.Command, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(options.MalwareScanCommand))
                throw new InvalidOperationException("Setting 'Uploads:MalwareScan:Command' is required when 'Uploads:MalwareScan:Mode' is Command.");
            services.AddSingleton<IMalwareScanner, CommandLineMalwareScanner>();
        }
        else if (string.Equals(options.MalwareScanMode, MalwareScanModes.None, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IMalwareScanner, NoMalwareScanner>();
        else
            throw new InvalidOperationException("Setting 'Uploads:MalwareScan:Mode' must be None or Command.");
        services.AddSingleton<IUploadGuard, UploadGuard>();
    }
}
