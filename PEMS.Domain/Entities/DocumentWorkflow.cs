using System.ComponentModel.DataAnnotations;

namespace PEMS.Domain.Entities;

public class DocumentWorkflow
{
    [Key]
    public int WorkflowId { get; set; }



    public int DocumentId { get; set; }

    public EngineeringDocument? Document { get; set; }







    public string FromStatus { get; set; } = string.Empty;



    public string ToStatus { get; set; } = string.Empty;





    public string ActionType { get; set; }
        = string.Empty;







    public string? Comment { get; set; }








    public DateTime ActionDate { get; set; }
        = DateTime.Now;



    public int? ActionById { get; set; }


    public Employee? ActionBy { get; set; }


    public string? IPAddress { get; set; }

    public string? Browser { get; set; }


    public bool IsActive { get; set; } = true;

}