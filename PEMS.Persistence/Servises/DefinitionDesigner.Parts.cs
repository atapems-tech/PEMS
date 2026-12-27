using System.Text.Json;
using PEMS.Application.Common;
using PEMS.Application.Definitions;
using static PEMS.Shared.Localization.CurrentText;

namespace PEMS.Persistence.Services;

/// <summary>SCRUM-1268: one part of a definition written from the inputs of a form.</summary>
public sealed partial class DefinitionDesigner
{
    public async Task<OperationAnswer> SavePartAsync(string reference, string pointer, string valuesJson, string actor)
    {
        if (await ServedDefinitions.FindAsync(definitions, reference) is not { } served) return (false, ServedDefinitions.Missing(reference));
        var posted = JsonSerializer.Deserialize<Dictionary<string, string?>>(valuesJson) ?? [];
        OperationAnswer? refused = null;
        OperationAnswer saved = await EditAsync(reference, actor, "Designer: part " + pointer, root =>
        {
            if (root is not System.Text.Json.Nodes.JsonObject document) return T("پیش‌نویس یک شیء JSON نیست.", "The draft is not a JSON object.");
            DefinitionParts.Grow(served.Summary.Kind, document, pointer);
            refused = DefinitionParts.Write(document, pointer, posted, DefinitionParts.ShortOf(served.Summary.Kind, document, pointer));
            return refused?.Error;
        });
        return refused ?? saved;
    }
}
