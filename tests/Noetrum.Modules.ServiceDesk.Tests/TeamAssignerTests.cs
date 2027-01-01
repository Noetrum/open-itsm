using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class TeamAssignerTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly AssignmentCandidate Busy = new(new Guid(1, 0, 0, new byte[8]), 9, Now.AddHours(-3));
    private static readonly AssignmentCandidate Quiet = new(new Guid(2, 0, 0, new byte[8]), 1, Now.AddHours(-1));
    private static readonly AssignmentCandidate AlsoQuiet = new(new Guid(3, 0, 0, new byte[8]), 1, Now.AddHours(-2));

    [Fact]
    public void In_turn_goes_to_whoever_waited_longest_and_new_people_first()
    {
        Assert.Equal(Busy, TeamAssigner.Choose(AssignmentMode.InTurn, [Quiet, Busy, AlsoQuiet]));
        var newcomer = Busy with { LastAssignedAt = null };
        Assert.Equal(newcomer, TeamAssigner.Choose(AssignmentMode.InTurn, [Quiet, newcomer, AlsoQuiet]));
    }

    [Fact]
    public void Least_open_takes_turns_among_the_least_busy()
    {
        Assert.Equal(AlsoQuiet, TeamAssigner.Choose(AssignmentMode.LeastOpen, [Busy, Quiet, AlsoQuiet]));
        Assert.Null(TeamAssigner.Choose(AssignmentMode.LeastOpen, []));
    }

    [Fact]
    public void Only_people_who_work_on_tickets_can_be_chosen()
    {
        Assert.True(TeamAssigner.CanWork(EffectivePermissions.FromRoles([BuiltInRoles.SelfService, BuiltInRoles.Agent])));
        Assert.False(TeamAssigner.CanWork(EffectivePermissions.FromRoles([BuiltInRoles.SelfService, BuiltInRoles.ChangeApprover])));
        Assert.False(TeamAssigner.CanWork(EffectivePermissions.None));
    }
}
