namespace PEMS.Application.DTOs;

/// <summary>
/// یک «کارِ منتظر اقدام من» از کارتابل مشترک موتور گردش‌کار (IWorkflowRuntime.GetPendingTasksAsync).
/// این یک Task جدا نیست؛ همان مرحله‌ی Pending است که کاربر طبق قواعد خود موتور (نقش یا Snapshot کاندیدها + تفکیک وظایف) مجاز به اقدام روی آن است.
/// </summary>
public class MyApprovalItemDto
{
    public int WorkflowInstanceId { get; set; }
    public int WorkflowInstanceStageId { get; set; }
    public string Module { get; set; } = "";
    public string BusinessObjectType { get; set; } = "";
    public int BusinessObjectId { get; set; }
    public string StageName { get; set; } = "";
    public string? StageNameFa { get; set; }
    public DateTime AssignedDate { get; set; }

    /// <summary>سررسید SLA مرحله (AssignedDate + TimeoutHours)؛ null = مرحله SLA ندارد.</summary>
    public DateTime? DueDate { get; set; }
    public bool IsOverdue { get; set; }

    /// <summary>true = مستقیماً به خود کاربر ارجاع شده (کاندیدای انتخاب‌شده)؛ false = صف نقش.</summary>
    public bool IsPersonal { get; set; }

    /// <summary>SCRUM-1303 (C3): the module's own title (en, fa) for a source whose module has no resx key <c>MyWork_Module_&lt;Module&gt;</c>, such as a model module; null for platform rows.</summary>
    public string? ModuleTitle { get; set; }

    public string? ModuleTitleFa { get; set; }

    /// <summary>SCRUM-1399: the address of the flow beside the record this step belongs to (its page may be another one than the record's); null for the flow of the record's status.</summary>
    public string? Flow { get; set; }

    /// <summary>SCRUM-1250 (T3): the page of the record when its source knows it (a model's own detail page); null = the link My Work builds from the module and type.</summary>
    public string? RecordPath { get; set; }
}

public class MyApprovalsSummaryDto
{
    public int Total { get; set; }
    public int Overdue { get; set; }
    public int Personal { get; set; }

    /// <summary>تعداد کارهایی که مرحله‌شان مهلت (SLA) پیکربندی‌شده دارد. 0 = هیچ SLA ای تعریف نشده؛ «عقب‌افتاده» در آن حالت معنا ندارد و نباید نمایش داده شود.</summary>
    public int WithSla { get; set; }

    /// <summary>تعداد منتظر اقدام به تفکیک ماژول (Module موتور گردش‌کار).</summary>
    public Dictionary<string, int> ByModule { get; set; } = new();
}

public class MyApprovalsPageDto
{
    public PagedResult<MyApprovalItemDto> Page { get; set; } = new();
    public MyApprovalsSummaryDto Summary { get; set; } = new();
    public string? Module { get; set; }
    public bool OverdueOnly { get; set; }
    public bool PersonalOnly { get; set; }
}
