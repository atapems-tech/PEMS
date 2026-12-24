using PEMS.Application.Interfaces;

namespace PEMS.Web.Functions.Ai;

/// <summary>SCRUM-1349: a link the AI found from a document to another record, as a draft record of the model the module names under the role <c>ai-link</c>; the explorer shows it until a person reviews it.</summary>
internal static class ProposedLinks
{
    public static async Task AddAsync(IRecordRows rows, IRecordCreator creator, int documentId, string targetType, int targetId, string relationshipType, double confidence)
    {
        var made = await creator.CreateAsync(await rows.RecordTypeOfAsync("ai-link"), new Dictionary<string, object?>
        {
            ["source-type"] = "Document", ["source-id"] = documentId, ["target-type"] = targetType, ["target-id"] = targetId,
            ["relationship-type"] = relationshipType, ["confidence"] = (decimal)confidence, ["ai-proposed"] = true,
        });
        if (!made.Ok) throw new InvalidOperationException(made.Refusal);
    }
}
