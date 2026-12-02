using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

namespace SportsPlatform.UnitTests.TeamOperations;

/// <summary>A staff assignment's rules (S08 D10): its start, a past one, suspend and reinstate, the end, the void, overlaps and the end reasons.</summary>
public sealed class StaffAssignmentTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _swifts = Guid.CreateVersion7();
    private static readonly Guid _charles = Guid.CreateVersion7();

    [Fact]
    public void An_assignment_starts_active_and_open_with_one_history_row()
    {
        var assignment = Start(new DateOnly(2026, 1, 10));

        (assignment.Status, assignment.IsOpen, assignment.EndDate, assignment.Role)
            .ShouldBe((StaffAssignmentStatus.Active, true, null, "TB_COACH"));
        var row = assignment.StatusHistory.ShouldHaveSingleItem();
        (row.FromStatus, row.ToStatus, row.AssignmentId).ShouldBe((null, StaffAssignmentStatus.Active, assignment.Id));
        Should.Throw<ArgumentException>(() => StaffAssignment.Start(
            _swifts, _charles, "TESTBALL_FULL", " ", new DateOnly(2026, 1, 10), MembershipSource.Manual, SystemActor.Instance, _now));
    }

    [Fact]
    public void A_past_assignment_is_recorded_ended_but_never_as_a_loan_return_or_added_in_error()
    {
        var assignment = Past(new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.ContractExpired, null));

        (assignment.Status, assignment.IsOpen, assignment.EndDate, assignment.EndReason)
            .ShouldBe((StaffAssignmentStatus.Ended, false, new DateOnly(2025, 6, 30), MembershipEndReason.ContractExpired));
        assignment.StatusHistory.ShouldHaveSingleItem().ToStatus.ShouldBe(StaffAssignmentStatus.Ended);
        Should.Throw<ArgumentException>(() => Past(new StaffAssignmentEnding(new DateOnly(2024, 1, 14), MembershipEndReason.Released, null)));
        Should.Throw<ArgumentException>(() => Past(new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.LoanReturned, null)));
        Should.Throw<ArgumentException>(() => Past(new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.AddedInError, null)));
        Should.Throw<ArgumentException>(() => Past(new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Other, null)));
    }

    [Fact]
    public void An_assignment_is_suspended_with_a_reason_and_reinstated_each_once()
    {
        var assignment = Start(new DateOnly(2025, 1, 10));

        assignment.Reinstate(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("STAFF_ASSIGNMENT_STATUS_INVALID");
        assignment.Suspend("Coaching licence lapsed", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        assignment.Suspend("Again", SystemActor.Instance, _now).Error!.Code.ShouldBe("STAFF_ASSIGNMENT_STATUS_INVALID");
        assignment.Reinstate("Licence renewed", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        assignment.StatusHistory.Select(c => (c.FromStatus, c.ToStatus, c.Reason)).ShouldBe(
        [
            (null, StaffAssignmentStatus.Active, null),
            (StaffAssignmentStatus.Active, StaffAssignmentStatus.Suspended, "Coaching licence lapsed"),
            (StaffAssignmentStatus.Suspended, StaffAssignmentStatus.Active, "Licence renewed"),
        ]);
        Should.Throw<ArgumentException>(() => assignment.Suspend(" ", SystemActor.Instance, _now));
    }

    [Fact]
    public void An_open_assignment_ends_once_on_or_after_its_start()
    {
        var assignment = Start(new DateOnly(2025, 1, 10));
        assignment.Suspend("Coaching licence lapsed", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        assignment.End(new StaffAssignmentEnding(new DateOnly(2025, 1, 9), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .Error!.Code.ShouldBe("STAFF_ASSIGNMENT_DATES_INVALID");
        Should.Throw<ArgumentException>(() => assignment.End(
            new StaffAssignmentEnding(new DateOnly(2025, 3, 1), MembershipEndReason.LoanReturned, null), SystemActor.Instance, _now));
        assignment.End(new StaffAssignmentEnding(new DateOnly(2025, 1, 10), MembershipEndReason.Retired, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();

        (assignment.Status, assignment.EndDate, assignment.EndReason)
            .ShouldBe((StaffAssignmentStatus.Ended, new DateOnly(2025, 1, 10), MembershipEndReason.Retired));
        assignment.StatusHistory[^1].FromStatus.ShouldBe(StaffAssignmentStatus.Suspended);
        assignment.End(new StaffAssignmentEnding(new DateOnly(2025, 2, 1), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .Error!.Code.ShouldBe("STAFF_ASSIGNMENT_STATUS_INVALID");
    }

    [Fact]
    public void Only_an_ended_assignment_is_voided_once_keeping_its_last_day()
    {
        var assignment = Start(new DateOnly(2025, 1, 10));
        assignment.Void(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("STAFF_ASSIGNMENT_STATUS_INVALID");
        assignment.End(new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();

        assignment.Void("Wrong club", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        (assignment.IsVoid, assignment.EndDate, assignment.EndNote).ShouldBe((true, new DateOnly(2025, 6, 30), "Wrong club"));
        (assignment.StatusHistory[^1].FromStatus, assignment.StatusHistory[^1].ToStatus).ShouldBe((StaffAssignmentStatus.Ended, StaffAssignmentStatus.Ended));
        assignment.Void(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("STAFF_ASSIGNMENT_STATUS_INVALID");
    }

    [Theory]
    [InlineData("2025-01-01", null, true)]
    [InlineData("2024-01-01", "2025-01-09", false)]
    [InlineData("2024-01-01", "2025-01-10", true)]
    [InlineData("2025-07-01", null, false)]
    [InlineData("2025-06-30", "2025-06-30", true)]
    public void Overlaps_compares_days_inclusively(string start, string? end, bool overlaps)
    {
        var assignment = Past(new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Released, null), new DateOnly(2025, 1, 10));

        assignment.Overlaps(DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture),
                end is null ? null : DateOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture))
            .ShouldBe(overlaps);
    }

    [Fact]
    public void Every_membership_end_reason_but_a_loan_return_ends_an_assignment()
    {
        Enum.GetValues<MembershipEndReason>().Where(StaffAssignment.IsEndReason)
            .ShouldBe(Enum.GetValues<MembershipEndReason>().Where(reason => reason != MembershipEndReason.LoanReturned));
    }

    private static StaffAssignment Start(DateOnly start) => StaffAssignment.Start(
        _swifts, _charles, "TESTBALL_FULL", "TB_COACH", start, MembershipSource.Manual, SystemActor.Instance, _now);

    private static StaffAssignment Past(StaffAssignmentEnding ending, DateOnly? start = null) => StaffAssignment.RecordPast(
        _swifts, _charles, "TESTBALL_FULL", "TB_COACH", start ?? new DateOnly(2024, 1, 15), ending, MembershipSource.Manual, SystemActor.Instance, _now);
}
