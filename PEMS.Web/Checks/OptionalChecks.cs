using PEMS.Application.Checks;
using PEMS.Infrastructure.Email;

namespace PEMS.Web.Checks;

/// <summary>What the program works without: mail, the reading of scanned texts, and the AI. What is missing is only told.</summary>
public sealed class OptionalChecks : IServerCheckGroup
{
    public string Group => "optional";

    public async Task<IReadOnlyList<ServerCheck>> CheckAsync(CheckInput input, CancellationToken ct)
        => [Mail(input.Settings.GetSection("Email").Get<EmailOptions>()), Scans(input.Settings["OCR:TessDataPath"], input.Settings["OCR:Languages"]), await AiAsync(input.Settings["Ollama:Url"], ct)];

    private ServerCheck Mail(EmailOptions? mail) => mail is { IsUsable: true } ? ServerCheck.Good(Group, "mail", mail.Host, mail.Port) : ServerCheck.Note(Group, "mail");

    /// <summary>One file per language stands in the folder of the reader.</summary>
    public ServerCheck Scans(string? folder, string? languages)
    {
        var missing = (languages ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries).Where(l => !File.Exists(Path.Combine(folder ?? "", l + ".traineddata"))).ToList();
        return missing.Count == 0 && !string.IsNullOrWhiteSpace(languages) ? ServerCheck.Good(Group, "scans", languages) : ServerCheck.Note(Group, "scans", string.Join(", ", missing));
    }

    private async Task<ServerCheck> AiAsync(string? address, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var server)) return ServerCheck.Note(Group, "ai", address ?? "");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var answer = await http.GetAsync(server, ct);
            return answer.IsSuccessStatusCode ? ServerCheck.Good(Group, "ai", address) : ServerCheck.Note(Group, "ai", address);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested) { return ServerCheck.Note(Group, "ai", address); }
    }
}
