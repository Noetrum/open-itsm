using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class ApprovalReminderTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);

    private static Approval TwoStageApproval()
    {
        var policy = new ApprovalPolicy(Guid.NewGuid(), "normal_change", "Normal", "change", "normal", Start)
        {
            Stages = [new ApprovalStage("team", "Team", ApproverSource.AssignmentGroup), new ApprovalStage("cab", "CAB", ApproverSource.AssignmentGroup)],
        };
        return new Approval(Guid.NewGuid(), Guid.NewGuid(), policy, Guid.NewGuid(), comment: null, Start);
    }

    [Fact]
    public void Reminders_wait_a_full_interval_and_stop_at_the_cap()
    {
        var approval = TwoStageApproval();
        Assert.False(approval.RemindIfDue(Start + Day - TimeSpan.FromMinutes(1), Day, max: 2));
        Assert.True(approval.RemindIfDue(Start + Day, Day, max: 2));
        Assert.False(approval.RemindIfDue(Start + Day + TimeSpan.FromHours(23), Day, max: 2));
        Assert.True(approval.RemindIfDue(Start + (2 * Day), Day, max: 2));
        Assert.False(approval.RemindIfDue(Start + (10 * Day), Day, max: 2));
    }

    [Fact]
    public void A_new_stage_starts_its_own_clock_and_finished_approvals_get_none()
    {
        var approval = TwoStageApproval();
        Assert.True(approval.RemindIfDue(Start + (3 * Day), Day, max: 1));

        approval.Apply(ApprovalVerdict.Approved, Start + (3 * Day));
        Assert.Equal(0, approval.RemindersSent);
        Assert.False(approval.RemindIfDue(Start + (3 * Day) + TimeSpan.FromHours(1), Day, max: 1));
        Assert.True(approval.RemindIfDue(Start + (4 * Day), Day, max: 1));

        approval.Apply(ApprovalVerdict.Approved, Start + (4 * Day));
        Assert.False(approval.RemindIfDue(Start + (9 * Day), Day, max: 1));
    }
}
