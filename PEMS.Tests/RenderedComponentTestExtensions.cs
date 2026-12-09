using System.Text.Json.Nodes;
using PEMS.UI.Abstractions;

namespace PEMS.Tests;

/// <summary>SCRUM-1217: the options of a rendered component in a definition (its settings, then its inputs) as one object, for tests that read shipped pages.</summary>
public static class RenderedComponentTestExtensions
{
    public static JsonObject Opts(this JsonNode? instance) => ComponentSettings.Options(instance!.AsObject());
}
