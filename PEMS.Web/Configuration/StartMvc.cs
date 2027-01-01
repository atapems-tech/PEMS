using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.Mvc.Razor;
using PEMS.UI.Binding;
using PEMS.Web.Api;
using PEMS.Web.Diagnostics;
using PEMS.Web.Resources;
using PEMS.Web.Security;
using PEMS.Web.Security.Uploads;

namespace PEMS.Web.Configuration;

/// <summary>The languages, the REST API and the pages.</summary>
public static class StartMvc
{
    /// <summary>The REST API under /api/v1: permission policies, problem+json, and 401 or 403 in place of a redirect to the sign-in page.</summary>
    public static void AddPemsRestApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddPemsApi();
        services.ConfigureApiAuthenticationResponses();
        services.AddExceptionHandler<PemsExceptionHandler>();
        services.AddSingleton(new IdempotencySettings(configuration.RequiredInt("Api:IdempotencyHours")));
    }

    /// <summary>The job of the REST API: every hour the idempotency keys past their time go.</summary>
    public static void ScheduleApiCleanUp(this IServiceProvider services)
        => services.GetRequiredService<IRecurringJobManager>()
            .AddOrUpdate<IdempotentRequests>("api-expired-idempotency-keys", requests => requests.RemoveExpiredAsync(), Cron.Hourly());

    /// <summary>Every page needs a signed-in user, except the actions marked [AllowAnonymous]. The filters run in the order of the lines.</summary>
    public static void AddPemsPages(this IServiceCollection services, IConfiguration configuration) => services
        .AddControllersWithViews(options =>
        {
            options.Filters.Add(new AuthorizeFilter(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()));
            options.Filters.Add(new PasswordChangeGateFilter(configuration["Fido2:RequireAfterRecovery"] != "false"));   // on every request, not only at the sign-in
            options.Filters.Add<ApiExceptionFilter>();
            options.Filters.Add<UploadGuardFilter>();   // every uploaded file of every action: type, size, content, malware scan

            // Numbers and dates bind the way a browser submits them in every culture, also with Persian digits
            options.AddPemsInputBinding();
            // The default validation messages become resource keys, so they follow the language of the page
            options.ModelMetadataDetailsProviders.Add(new ValidationMessageKeys());
        })
        .AddViewLocalization(LanguageViewLocationExpanderFormat.Suffix)
        .AddDataAnnotationsLocalization(o => o.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));

    /// <summary>The language of a request comes from its cookie. The Persian culture keeps the Gregorian calendar: its own default is the Persian one, and
    /// every date that is written or read without a named culture would change its year without a word.</summary>
    public static void UsePemsLanguages(this WebApplication app)
    {
        var names = app.Configuration.GetSection("Localization:SupportedCultures").Get<string[]>()
            ?? throw new InvalidOperationException(
                "Missing required setting 'Localization:SupportedCultures' (Localization__SupportedCultures__0 in env/<name>.env).");
        var cultures = names.Select(name =>
        {
            var culture = new System.Globalization.CultureInfo(name);
            if (culture.TwoLetterISOLanguageName == "fa")
                culture.DateTimeFormat.Calendar = new System.Globalization.GregorianCalendar();
            return culture;
        }).ToList();

        var defaultName = app.Configuration.Required("Localization:DefaultCulture");
        var defaultCulture = cultures.FirstOrDefault(c => c.Name == defaultName)
            ?? throw new InvalidOperationException($"Localization:DefaultCulture '{defaultName}' is not in Localization:SupportedCultures.");

        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(defaultCulture, defaultCulture),
            SupportedCultures = cultures,
            SupportedUICultures = cultures
        };
        options.RequestCultureProviders.Insert(0, new CookieRequestCultureProvider());
        app.UseRequestLocalization(options);
    }
}
