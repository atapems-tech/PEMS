using PEMS.Application.DTOs;
using PEMS.Application.Interfaces;
using PEMS.Domain.Entities;

namespace PEMS.Web.Functions.Documents;

public class EngineeringDocumentService : IEngineeringDocumentService
{
    private readonly IEngineeringDocumentRepository _repository;

    public EngineeringDocumentService(IEngineeringDocumentRepository repository) => _repository = repository;

    public async Task<EngineeringDocumentSummaryCountsDto> GetSummaryCountsAsync(bool restrictToDiscipline, int? disciplineId)
    {
        return await _repository.GetSummaryCountsAsync(restrictToDiscipline, disciplineId);
    }

    public async Task<List<EngineeringRevisionQualityDto>> GetRevisionQualityAsync(bool restrictToDiscipline, int? disciplineId, int? minRevisionCount, int? projectId = null)
    {
        return await _repository.GetRevisionQualityAsync(restrictToDiscipline, disciplineId, minRevisionCount, projectId);
    }



    public async Task<EngineeringDocumentDto?> GetByIdAsync(int id)
    {
        var document = await _repository.GetByIdAsync(id);


        if (document == null)
            return null;



        var checkedSignaturePath = await _repository.GetEmployeeSignaturePathAsync(document.CheckedById);
        var approvedSignaturePath = await _repository.GetEmployeeSignaturePathAsync(document.ApprovedById);

        return new EngineeringDocumentDto
        {
            DocumentId = document.DocumentId,


            // Basic Information

            DocumentNo = document.DocumentNo,

            Title = document.Title,

            Description = document.Description,

            DocumentType = document.DocumentType,


            ProjectId = document.ProjectId,

            ProjectName = document.Project != null
                ? document.Project.ProjectName
                : "",


            DisciplineId = document.DisciplineId ?? 0,

            DisciplineName = document.Discipline != null
                ? document.Discipline.Name
                : "",


            EquipmentId = document.EquipmentId,

            EquipmentTagNumber = document.Equipment != null ? document.Equipment.TagNumber : null,

            ContractId = document.ContractId,

            ContractNo = document.Contract != null ? document.Contract.ContractNo : null,



            Status = document.Status,

            RevisionNo = document.RevisionNo ?? "00",

            Area = document.Area,

            CommentStatus = document.CommentStatus,

            IsFrozen = document.IsFrozen,
            FrozenDate = document.FrozenDate,
            FrozenByName = document.FrozenByEmployee != null ? document.FrozenByEmployee.FirstName + " " + document.FrozenByEmployee.LastName : null,
            FreezeReason = document.FreezeReason,
            UnfrozenDate = document.UnfrozenDate,
            UnfrozenByName = document.UnfrozenByEmployee != null ? document.UnfrozenByEmployee.FirstName + " " + document.UnfrozenByEmployee.LastName : null,
            UnfreezeReason = document.UnfreezeReason,

            IsOnHold = document.IsOnHold,

            PlannedDate = document.PlannedDate,

            ActualDate = document.ActualDate,

            DelayDays = document.DelayDays,

            CreatedDate = document.CreatedDate,



            // Engineering Information

            IssuePurpose = document.IssuePurpose,

            PreparedBy = document.PreparedBy,

            CheckedBy = document.CheckedBy,

            CheckedBySignaturePath = checkedSignaturePath,

            ApprovedBy = document.ApprovedBy,

            ApprovedBySignaturePath = approvedSignaturePath,

            CheckedDate = document.CheckedDate,
            ApprovedDate = document.ApprovedDate,
            ClientApprovalStatus = document.ClientApprovalStatus,
            ClientComment = document.ClientComment,
            ClientResponseDate = document.ClientResponseDate,



            // Attachments

            Attachments = document.Attachments

                .Where(x => x.IsActive)

                .Select(x => new DocumentAttachmentDto
                {
                    AttachmentId = x.AttachmentId,

                    FileName = x.FileName,

                    FileExtension = x.FileExtension,

                    FilePath = x.FilePath,

                    FileSize = x.FileSize,

                    MimeType = x.MimeType,

                    DocumentRevisionId = x.DocumentRevisionId,

                    RevisionNo = x.DocumentRevisionId.HasValue
                        ? document.Revisions.FirstOrDefault(r => r.RevisionId == x.DocumentRevisionId.Value)?.RevisionNo
                        : null,

                    IsOfficial = x.IsOfficial,

                    FileRole = x.FileRole,

                    FileHash = x.FileHash,

                    AIStatus = x.AIStatus,

                    AISummary = x.AISummary,

                    AIKeywords = x.AIKeywords,

                    UploadDate = x.UploadDate

                })

                .ToList(),




            // Revision History

            Revisions = document.Revisions

                .Where(x => x.IsActive)

                .Select(x => new DocumentRevisionDto
                {
                    RevisionId = x.RevisionId,

                    RevisionNo = x.RevisionNo,

                    Status = x.Status,

                    Comment = x.Comment,

                    RevisionDate = x.RevisionDate,


                    PreparedBy = x.PreparedBy != null
                        ? x.PreparedBy.FirstName + " " + x.PreparedBy.LastName
                        : "",


                    CheckedBy = x.CheckedBy != null
                        ? x.CheckedBy.FirstName + " " + x.CheckedBy.LastName
                        : "",


                    ApprovedBy = x.ApprovedBy != null
                        ? x.ApprovedBy.FirstName + " " + x.ApprovedBy.LastName
                        : "",

                    Reason = x.Reason,
                    ChangeDescription = x.ChangeDescription,
                    VendorComment = x.VendorComment,
                    ReviewerName = x.Reviewer != null ? x.Reviewer.FirstName + " " + x.Reviewer.LastName : null,
                    CreatedByName = x.CreatedBy != null ? x.CreatedBy.FirstName + " " + x.CreatedBy.LastName : null,
                    CreatedDate = x.CreatedDate,
                    IssuedDate = x.IssuedDate,
                    EffectiveDate = x.EffectiveDate,
                    SupersededRevisionNo = x.SupersededRevision != null ? x.SupersededRevision.RevisionNo : null,
                    AIRevisionSummary = x.AIRevisionSummary,

                    ClientReviewStatus = x.ClientReviewStatus,
                    ClientReviewComment = x.ClientReviewComment,
                    ClientReviewDate = x.ClientReviewDate

                })

                .ToList(),





            // Workflow History

            Workflows = document.Workflows

    .Where(x => x.IsActive)

    .Select(x => new DocumentWorkflowDto
    {
        WorkflowId = x.WorkflowId,

        FromStatus = x.FromStatus,

        ToStatus = x.ToStatus,

        ActionType = x.ActionType,

        Comment = x.Comment,

        ActionDate = x.ActionDate,


        ActionBy = x.ActionBy != null
            ? x.ActionBy.FirstName + " " + x.ActionBy.LastName
            : ""

    })

    .ToList()

        };
    }
}