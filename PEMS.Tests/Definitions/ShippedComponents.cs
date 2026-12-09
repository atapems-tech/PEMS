using System.Text.Json.Nodes;

namespace PEMS.Tests.Definitions;

/// <summary>The payload of a component definition that ships with the product (read from the system package the test project copies), for tests that put it in front of a renderer.</summary>
internal static class ShippedComponents
{
    // SCRUM-1245: the templates are registered in code (RegisteredDefinitions), no longer shipped as files
    public static string Payload(string key)
        => PEMS.Application.Definitions.RegisteredDefinitions.Get("component", key)?.PayloadJson ?? throw new InvalidOperationException("No registered component template " + key);
}
