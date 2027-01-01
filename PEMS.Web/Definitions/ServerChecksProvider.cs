using System.Globalization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using PEMS.Application.Checks;
using PEMS.UI.Abstractions;
using PEMS.Web.Checks;

namespace PEMS.Web.Definitions;

/// <summary><c>server-checks</c>: what the program needs of the server it runs on, looked at when it is asked: <c>id, group, state, found, toDo</c>, in the
/// language of the reader.</summary>
public sealed class ServerChecksProvider(IConfiguration settings, IServer server) : DefinitionHandler("server-checks"), IGridDataProvider
{
    public override IReadOnlyCollection<string>? AllowedRoles => ["SystemAdmin"];

    public async Task<(IReadOnlyList<object> Items, int Total)> QueryAsync(GridDataRequest request, CancellationToken ct)
    {
        var listening = server.Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? [];
        var checks = await ServerChecks.RunAsync(new CheckInput(settings, listening), ct);
        var rows = checks.Select((c, place) => (object)new Dictionary<string, object?>
        {
            ["id"] = place + 1, ["group"] = Word("group." + c.Group), ["state"] = Word("state." + c.State), ["found"] = In(c.Found),
            ["toDo"] = c.ToDo is null ? null : In(c.ToDo),
        }).ToList();
        return (rows.Skip((Math.Max(1, request.Grid.Page) - 1) * request.Grid.PageSize).Take(request.Grid.PageSize).ToList(), rows.Count);
    }

    private static string Word(string key) => In(DefaultTexts.Text(ServerCheck.Prefix + key));
    private static string In(TranslatableText text) => DefaultTexts.In(text, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
}
