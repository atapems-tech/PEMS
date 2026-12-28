using PEMS.Web.Definitions;
using Xunit;

namespace PEMS.Tests.Cmms;

/// <summary>The commands of the MDB pages are definitions; their C# is gone.</summary>
public class SmallDocumentOperationsTests
{
    private static readonly OperationCatalog Catalog = OperationCatalog.Scan(typeof(PEMS.Application.Common.PemsOperationAttribute).Assembly);

    [Theory]
    [InlineData("Mdb", "AddDocument")]
    [InlineData("Mdb", "MarkFinalIssued")]
    [InlineData("Mdb", "Create")]
    public void TheMdbCommandsAreNoOperationsAnyMore(string model, string action) => Assert.Null(Catalog.Get(model, action));   // SCRUM-1250: the model documents.mdb owns them
}
