using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class Project
{
    public int ProjectId { get; set; }


    [Required]
    [Display(Name = "Project Code")]   // SCRUM-540: the message names the field in the page language
    public string ProjectCode { get; set; } = string.Empty;


    [Required]
    [Display(Name = "Project Name")]
    public string ProjectName { get; set; } = string.Empty;


    public string? ClientName { get; set; }


    public string? Location { get; set; }


    public DateTime? StartDate { get; set; }


    public DateTime? EndDate { get; set; }


    // وضعیت پروژه Planning, Active, Completed, Cancelled
    public string Status { get; set; } = "Planning";


    public bool IsActive { get; set; } = true;


    public string? UnitCode { get; set; }


    public string? PlantCode { get; set; }


    public string? JobNumber { get; set; }


    public DateTime CreatedDate { get; set; }
}