using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PEMS.Web.Configuration;

namespace PEMS.Tests.TestSupport;

public static class StartedProgram
{
    /// <summary>The program listens before its database is ready; a test asks it after that.</summary>
    public static WebApplicationFactory<Program> Opened(this WebApplicationFactory<Program> program)
    {
        var start = program.Services.GetRequiredService<ProgramStart>();
        Assert.True(start.Settled.Wait(TimeSpan.FromMinutes(5)), $"The program is still {start.Now.State}.");
        Assert.True(start.IsReady, $"The program stays closed: {start.Now.Detail}");
        return program;
    }
}
