using Microsoft.EntityFrameworkCore;
using PEMS.Domain.Entities;
using PEMS.Tests.TestSupport;

namespace PEMS.Tests.Engineering;

/// <summary>
/// A number written by hand may be taken already; the unique index on Documents.DocumentNo refuses it. Needs a SQL Server with the migrations; without
/// one the test fails with a clear message and is not skipped.
/// </summary>
public class DocumentNumberUniquenessTests
{
    [Fact]
    public async Task DuplicateDocumentNo_ViolatesUniqueIndex()
    {
        await using var ctx = PemsDbContextFactory.CreateSqlServerOrThrow();

        // each run makes its own project and relies on no row that exists
        var project = new Project
        {
            ProjectName = "DocNo Uniqueness Test",
            ProjectCode = $"DNU{Guid.NewGuid():N}".Substring(0, 10)
        };
        ctx.Projects.Add(project);
        await ctx.SaveChangesAsync();

        var sharedNumber = $"TEST-DUP-{Guid.NewGuid():N}".Substring(0, 30);

        ctx.Set<EngineeringDocument>().Add(new EngineeringDocument
        {
            DocumentNo = sharedNumber,
            Title = "First",
            DocumentType = "Datasheet",
            ProjectId = project.ProjectId,
            Status = "Draft"
        });
        await ctx.SaveChangesAsync();

        ctx.Set<EngineeringDocument>().Add(new EngineeringDocument
        {
            DocumentNo = sharedNumber,
            Title = "Second - should collide",
            DocumentType = "Datasheet",
            ProjectId = project.ProjectId,
            Status = "Draft"
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }
}
