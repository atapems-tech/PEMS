using PEMS.Application.Interfaces;

namespace PEMS.Tests.Procurement;

/// <summary>
/// SCRUM-1325 (W2-S): the purchase-order approval authority is one check (pitfall 7). The approval refuses with it and the details page offers Approve from it, so the answers
/// below are what both see: who may approve a submitted order routed to a role, and the separation of duties between the buyer who created or submitted it and the approver.
/// </summary>
public sealed class PoAuthorityTests
{
    private static readonly string[] Approver = ["Procurement.Manager"];

    [Fact]
    public void SCRUM_1325_a_holder_of_the_routed_role_who_neither_created_nor_submitted_the_order_may_approve_it()
        => Assert.Null(PoAuthority.ApproveRefusal("Submitted", "Procurement.Manager", "buyer", "buyer", Approver, "manager"));

    [Fact]
    public void SCRUM_1325_the_role_is_matched_with_the_case_ignored()
        => Assert.Null(PoAuthority.ApproveRefusal("Submitted", "procurement.manager", "buyer", "buyer", Approver, "manager"));

    [Theory]
    [InlineData("Draft")]
    [InlineData("Approved")]
    [InlineData("Issued")]
    public void SCRUM_1325_an_order_that_is_not_submitted_is_refused(string status)
        => Assert.Equal("Po_Err_NotSubmitted", PoAuthority.ApproveRefusal(status, "Procurement.Manager", "buyer", "buyer", Approver, "manager"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void SCRUM_1325_a_submitted_order_without_a_routed_role_has_no_responsible(string? role)
        => Assert.Equal("Po_ResponsibleNotSet", PoAuthority.ApproveRefusal("Submitted", role, "buyer", "buyer", Approver, "manager"));

    [Fact]
    public void SCRUM_1325_a_user_without_the_routed_role_is_not_the_approver()
        => Assert.Equal("Po_Err_NotApprover", PoAuthority.ApproveRefusal("Submitted", "Finance.Director", "buyer", "buyer", Approver, "manager"));

    [Theory]
    [InlineData("manager", "buyer")]
    [InlineData("buyer", "manager")]
    [InlineData(" MANAGER ", "buyer")]
    public void SCRUM_1325_the_creator_or_the_submitter_holding_the_role_is_refused_by_the_separation_of_duties(string createdBy, string submittedBy)
    {
        Assert.Equal("Po_Err_SoD", PoAuthority.ApproveRefusal("Submitted", "Procurement.Manager", createdBy, submittedBy, Approver, "manager"));
        Assert.Equal("Po_Err_SoD", PoAuthority.SeparationOfDuties);
    }

    [Fact]
    public void SCRUM_1325_the_role_is_checked_before_the_separation_of_duties()
        => Assert.Equal("Po_Err_NotApprover", PoAuthority.ApproveRefusal("Submitted", "Finance.Director", "manager", "manager", Approver, "manager"));
}
