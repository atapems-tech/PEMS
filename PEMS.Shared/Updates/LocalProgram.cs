using System.Text.Json;

namespace PEMS.Shared.Updates;

/// <summary>What the program tells this server about itself (<c>/health/ready</c>).</summary>
public sealed record ProgramAnswer(string State, string? Reason, string? Version);

public interface ILocalProgram
{
    /// <summary>Null while it does not answer.</summary>
    Task<ProgramAnswer?> StateAsync(int port, CancellationToken ct);
}

public sealed class LocalProgram : ILocalProgram, IDisposable
{
    // only this server is asked, by its own certificate, which nobody else has to trust
    private readonly HttpClient _here = new(new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri!.IsLoopback
    }) { Timeout = TimeSpan.FromSeconds(10) };

    public void Dispose() => _here.Dispose();

    public async Task<ProgramAnswer?> StateAsync(int port, CancellationToken ct)
    {
        try
        {
            using var answer = await _here.GetAsync($"https://localhost:{port}/health/ready", ct);
            using var told = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(ct));
            string? Told(string name) => told.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
            return new(Told("state") ?? "", Told("reason"), Told("version"));
        }
        // the answer: not yet
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested) { return null; }
    }
}
