using Microsoft.Extensions.Hosting.WindowsServices;
using PEMS.Application.Definitions;
using PEMS.UI;
using PEMS.Web.Checks;
using PEMS.Web.Configuration;
using PEMS.Web.Hubs;
using PEMS.Web.Installing;
using PEMS.Web.Licensing;
using PEMS.Web.Updates;

if (args is [CheckCommand.Name, ..] || InstallCommand.Knows(args))   // the checks and the installer's work on this server; nothing is started
{
    // the pages of the installer name their language, and read its letters only as UTF-16
    Console.OutputEncoding = InstallCommand.LanguageOf(args) is null ? System.Text.Encoding.UTF8 : System.Text.Encoding.Unicode;
    return args[0] == CheckCommand.Name ? await CheckCommand.RunAsync(args, Console.Out) : await InstallCommand.RunAsync(args, Console.Out);
}

// The start, step by step. Each step stands in PEMS.Web/Configuration/Start*.cs.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// A Windows service starts in the folder of Windows; its settings and pages lie beside the program
if (WindowsServiceHelpers.IsWindowsService()) Directory.SetCurrentDirectory(AppContext.BaseDirectory);

var builder = WebApplication.CreateBuilder(args);
// Nothing unless Windows started it as a service
builder.Services.AddWindowsService(service =>
    service.ServiceName = Environment.GetEnvironmentVariable(Installation.InstanceVariable) ?? InstallAnswers.DefaultInstance);
builder.AddPemsLogging();
builder.Services.AddSingleton(TimeProvider.System);   // the licence keeps its own seal of time; everything else reads Clock

// The texts lie beside their class SharedResource, so no folder is named here: with one, no text would be found
builder.Services.AddLocalization(options => options.ResourcesPath = "");
builder.Services.AddSignalR();
builder.Services.AddScoped<PEMS.Application.Interfaces.INotificationBroadcaster, SignalRNotificationBroadcaster>();
builder.Services.AddPemsDatabaseUpdate(builder.Configuration);
builder.Services.AddPemsLicensing(builder.Configuration);
builder.Services.AddPemsUpdates(builder.Configuration);
builder.Services.AddPemsUi();
builder.Services.AddScoped<PEMS.UI.Abstractions.IStoredWords, PEMS.Web.Localization.StoredWords>();
builder.Services.AddScoped<PEMS.UI.Abstractions.IStoredMarkup, PEMS.Web.Localization.StoredMarkup>();
builder.Services.AddPemsRestApi(builder.Configuration);
builder.AddPemsDefinitions();
builder.Services.AddPemsPages(builder.Configuration);
builder.AddPemsDatabase();
builder.AddPemsSignIn();
builder.AddPemsServices();
builder.AddPemsFiles();
builder.Services.AddPemsAi(builder.Configuration);
if (TrialCommand.Knows(args)) return await TrialCommand.RunAsync(args, builder);   // a new version on a copy of the database; nothing is started
StartWork.Register(builder.Services);   // last: what was added before it starts after the database is ready

var app = builder.Build();
app.UsePemsPipeline();
app.MapPemsAddresses();
app.Run();
return 0;

/// <summary>Public, so that the tests can start the application.</summary>
public partial class Program { }
