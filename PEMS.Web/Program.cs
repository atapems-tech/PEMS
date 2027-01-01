using PEMS.Application.Definitions;
using PEMS.UI;
using PEMS.Web.Configuration;
using PEMS.Web.Hubs;
using PEMS.Web.Licensing;

// The start, step by step. Each step stands in PEMS.Web/Configuration/Start*.cs.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);
builder.AddPemsLogging();
builder.Services.AddSingleton(TimeProvider.System);   // the licence keeps its own seal of time; everything else reads Clock

// The texts lie beside their class SharedResource, so no folder is named here: with one, no text would be found
builder.Services.AddLocalization(options => options.ResourcesPath = "");
builder.Services.AddSignalR();
builder.Services.AddScoped<PEMS.Application.Interfaces.INotificationBroadcaster, SignalRNotificationBroadcaster>();
builder.Services.AddPemsDatabaseUpdate(builder.Configuration);
builder.Services.AddPemsLicensing(builder.Configuration);
builder.Services.AddPemsUi();
builder.Services.AddScoped<PEMS.UI.Abstractions.IStoredWords, PEMS.Web.Localization.StoredWords>();
builder.Services.AddScoped<PEMS.UI.Abstractions.IStoredMarkup, PEMS.Web.Localization.StoredMarkup>();
builder.Services.AddPemsRestApi(builder.Configuration);
builder.AddPemsDefinitions();
builder.Services.AddPemsPages(builder.Configuration);
await builder.AddPemsDatabaseAsync();
builder.AddPemsSignIn();
builder.AddPemsServices();
builder.AddPemsFiles();
builder.Services.AddPemsAi(builder.Configuration);

var app = builder.Build();
await app.UpdatePemsDatabaseAsync();
app.UsePemsPipeline();
app.MapPemsAddresses();
app.Run();

/// <summary>Public, so that the tests can start the application.</summary>
public partial class Program { }
