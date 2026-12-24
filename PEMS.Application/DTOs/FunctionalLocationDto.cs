namespace PEMS.Application.DTOs;

/// <summary>One choice of the location pickers the permit and the work request still read from code: the id, the code and the path from the root.</summary>
public class FunctionalLocationPickerItemDto
{
    public int FunctionalLocationId { get; set; }
    public string Code { get; set; } = "";
    public string PathBreadcrumb { get; set; } = "";
}
