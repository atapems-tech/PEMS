using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PEMS.Persistence.Initialization;
using PEMS.Web.Configuration;

namespace PEMS.Tests.Web;

/// <summary>SCRUM-415: what the web server answers until the program is open, and that nothing of the program runs before the database is ready.</summary>
public sealed class StartGateTests
{
    private static ProgramStart.Step Step(Action<ProgramStart> set)
    {
        var start = new ProgramStart();
        set(start);
        return start.Now;
    }

    private static Task<(HttpResponse Response, string Html)> PageAsync(string culture, ProgramStart.Step step, string accept = "text/html")
        => StatusPageTests.AnswerAsync(culture, http => http.Request.Headers.Accept = accept, http => StartGate.AnswerAsync(http, step));

    [Theory]
    [InlineData("en", "The database does not answer yet", "Tables and definitions")]
    [InlineData("fa", "پایگاه داده هنوز پاسخ نمی‌دهد", "جدول‌ها و تعریف‌ها")]
    public async Task A_visitor_sees_how_far_the_start_is_and_no_detail(string culture, string told, string step)
    {
        var (response, html) = await PageAsync(culture, Step(s => s.Waits("server db-01 is away")));
        Assert.Equal((503, "5", "5"), (response.StatusCode, response.Headers.RetryAfter.ToString(), response.Headers["Refresh"].ToString()));
        Assert.Contains(told, html);
        Assert.Contains(step, html);
        Assert.Contains("auth-card", html);
        Assert.DoesNotContain("db-01", html);
    }

    [Fact]
    public async Task Every_reason_of_a_stopped_start_has_a_text_of_its_own()
    {
        var pages = new List<string>();
        foreach (var reason in Enum.GetValues<StopReason>())
        {
            var (_, html) = await PageAsync("en", Step(s => s.Stops(reason, "the secret detail")));
            Assert.Contains("PEMS could not start", html);
            Assert.DoesNotContain("the secret detail", html);
            pages.Add(html);
        }
        Assert.Equal(pages.Count, pages.Distinct().Count());
    }

    [Fact]
    public async Task While_a_backup_comes_back_everybody_sees_that_and_only_the_first_request_counts()
    {
        var start = new ProgramStart();
        start.Opens();
        Assert.True(start.AskRestore("one", "admin"));
        Assert.False(start.AskRestore("two", "admin"));
        Assert.Equal(("one", "admin", null), await start.RestoreAsked);

        start.Restores();
        Assert.False(start.IsReady);
        var (response, html) = await PageAsync("en", start.Now);
        Assert.Equal((503, "30"), (response.StatusCode, response.Headers.RetryAfter.ToString()));
        Assert.Contains("A backup is being restored", html);
    }

    [Fact]
    public async Task A_program_that_asks_gets_the_status_and_when_to_ask_again()
    {
        var (response, body) = await PageAsync("fa", Step(s => s.Updates()), "application/json");
        Assert.Equal((503, "5"), (response.StatusCode, response.Headers.RetryAfter.ToString()));
        Assert.StartsWith("application/problem+json", response.ContentType);
        Assert.Contains("brought to this version", body);
    }

    [Theory]
    [InlineData("127.0.0.1", null, 503)]
    [InlineData("::1", null, 503)]
    [InlineData("10.0.0.7", null, 404)]
    [InlineData("127.0.0.1", "X-Forwarded-Proto", 404)]
    public async Task The_reason_is_only_for_this_server(string from, string? header, int expected)
    {
        var start = new ProgramStart();
        start.Stops(StopReason.Failed, "disk full");
        var (response, body) = await StatusPageTests.AnswerAsync("en", http =>
        {
            http.Connection.RemoteIpAddress = IPAddress.Parse(from);
            if (header is not null) http.Request.Headers[header] = "https";
            http.Request.Path = StartGate.ReadyAddress;
        }, http => StartGate.PassAsync(http, _ => throw new InvalidOperationException("The state needs no database."), start));
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == 503, body.Contains("disk full"));
    }

    private sealed class Job : IHostedService
    {
        public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public void A_background_service_is_started_by_the_start_and_not_by_the_host()
    {
        var services = new ServiceCollection();
        services.AddHostedService<Job>();
        services.AddSingleton<IHostedService>(new Job());
        services.AddTransient<IHostedService, Job>(_ => new Job());
        StartWork.Register(services);
        Assert.Equal(typeof(StartWork), Assert.Single(services, s => s.ServiceType == typeof(IHostedService) && !s.IsKeyedService).ImplementationType);
        Assert.Equal(3, services.Count(s => s.ServiceType == typeof(IHostedService) && s.IsKeyedService));
    }

    [Fact]
    public void The_pauses_before_the_next_try_grow_to_a_minute()
        => Assert.Equal([2, 4, 8, 16, 32, 60, 60], Enumerable.Range(0, 7).Select(i => (int)DatabaseStart.Pause(i).TotalSeconds));
}
