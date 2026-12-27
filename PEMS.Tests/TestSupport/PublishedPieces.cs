namespace PEMS.Tests.TestSupport;

/// <summary>The program holds the pieces of the published modules once; tests that publish modules and compare what is served run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PublishedPieces
{
    public const string Name = "published pieces";
}
