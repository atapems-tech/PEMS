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

        services.AddSingleton<IFileStorageService>(_ => new LocalFileStorageProvider(Path.Combine(Directory.GetCurrentDirectory(), "filestore")));
        // wwwroot is only read, for pictures that were uploaded before the file store kept them
        services.AddSingleton<IProtectedImageStore>(sp => new ProtectedImageStore(
            sp.GetRequiredService<IFileStorageService>(),
            builder.Environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")));

        services.AddDataProtection();
        services.AddSingleton<ICredentialProtector, CredentialProtector>();
        services.AddScoped<IStorageProviderClientFactory, StorageProviderClientFactory>();
        services.AddScoped<IStorageRouteResolver, StorageRouteResolver>();
        services.AddScoped<IEnterpriseFileStorageService, EnterpriseFileStorageService>();
        services.AddScoped<IStorageProviderService, StorageProviderService>();
        services.AddScoped<IStorageRouteService, StorageRouteService>();
        services.AddScoped<IPermissionService, PermissionService>();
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
