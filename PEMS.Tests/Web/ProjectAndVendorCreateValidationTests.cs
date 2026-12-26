using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using PEMS.Domain.Entities;
using PEMS.Web.Controllers;

namespace PEMS.Tests.Web;

/// <summary>
/// SCRUM-539: an empty Projects create form was saved (no code, no name), and Vendor create showed no validation box for
/// a server-side error. The project code and name are required on the server and in the browser; Vendor create has the
/// validation summary like the other create forms.
/// </summary>
public class ProjectAndVendorCreateValidationTests
{
    private static string View(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PEMS.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine([dir!.FullName, "PEMS.Web", "Views", .. parts]));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "Name")]
    [InlineData("PRJ-1", "")]
    public void AProjectWithoutCodeOrName_IsNotValid(string code, string name)
    {
        var p = new Project { ProjectCode = code, ProjectName = name };
        Assert.False(Validator.TryValidateObject(p, new ValidationContext(p), new List<ValidationResult>(), validateAllProperties: true));
    }

    [Fact]
    public void AProjectWithCodeAndName_IsValid()
    {
        var p = new Project { ProjectCode = "PRJ-1", ProjectName = "Name" };
        Assert.True(Validator.TryValidateObject(p, new ValidationContext(p), new List<ValidationResult>(), validateAllProperties: true));
    }


    // ------------------------------------------------------------ SCRUM-558: the project code is unique

    [Theory]
    [InlineData("projects-create")]
    [InlineData("projects-edit")]
    public void SCRUM558_A_code_that_exists_is_refused_on_create_and_edit(string action)
    {
        var unique = PEMS.Tests.TestSupport.ShippedDefinitions.Payload("action", action)["parameters"]!["unique"]!.AsArray();
        Assert.Contains(unique, u => u!["fields"]!.AsArray().Select(f => (string)f!).SequenceEqual(["project-code"]));
    }
}
