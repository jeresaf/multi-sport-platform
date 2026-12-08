using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

namespace SportsPlatform.UnitTests.TeamOperations;

/// <summary>
/// Each change of a membership or an assignment raises one <see cref="MembershipChangedDomainEvent"/> with the state after
/// it (S08 D16); an end as added in error is <c>VOIDED</c>, a correction that changes nothing raises none (owner, S08-T4 plan).
/// </summary>
public sealed class MembershipChangedEventTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _swifts = Guid.CreateVersion7();
    private static readonly Guid _john = Guid.CreateVersion7();
    private static readonly DateOnly _start = new(2026, 1, 10);

    [Fact]
    public void A_membership_raises_one_event_per_change_with_its_state_after_it()
    {
        var membership = PlayerMembership.Start(
            _swifts, _john, "TESTBALL_FULL", _start, new PlayerMembershipDetails("TB_STRIKER", "9", false), MembershipSource.Manual,
            SystemActor.Instance, _now);
        membership.Suspend("Registration fee unpaid", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        membership.Reinstate(null, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        membership.Correct(_start, new PlayerMembershipDetails("TB_STRIKER", "9", false)).IsSuccess.ShouldBeTrue();
        membership.Correct(_start.AddDays(-5), new PlayerMembershipDetails("TB_WING", "9", false)).IsSuccess.ShouldBeTrue();
        membership.End(new MembershipEnding(new DateOnly(2026, 10, 16), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();
        membership.Void("Recorded on the wrong team", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        var events = membership.DomainEvents.Cast<MembershipChangedDomainEvent>().ToList();
        events.Select(e => (e.Change, e.Status, e.StartDate, e.EndDate)).ShouldBe(
        [
            (MembershipChange.Created, MembershipStatus.Active, _start, (DateOnly?)null),
            (MembershipChange.Suspended, MembershipStatus.Suspended, _start, null),
            (MembershipChange.Reinstated, MembershipStatus.Active, _start, null),
            (MembershipChange.Updated, MembershipStatus.Active, _start.AddDays(-5), null),
            (MembershipChange.Ended, MembershipStatus.Ended, _start.AddDays(-5), new DateOnly(2026, 10, 16)),
            (MembershipChange.Voided, MembershipStatus.Ended, _start.AddDays(-5), new DateOnly(2026, 10, 16)),
        ]);
        events.ShouldAllBe(e => e.MembershipId == membership.Id && e.Kind == MembershipKind.Player && e.TeamId == _swifts
            && e.PersonId == _john && e.Variant == "TESTBALL_FULL");
    }

    [Fact]
    public void A_past_membership_is_created_ended_and_an_open_one_ended_in_error_is_voided()
    {
        var past = PlayerMembership.RecordPast(
            _swifts, _john, "TESTBALL_FULL", new DateOnly(2024, 1, 15), new PlayerMembershipDetails(null, null, false),
            new MembershipEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Released, null), MembershipSource.Manual,
            SystemActor.Instance, _now);
        var open = PlayerMembership.Start(
            _swifts, _john, "TESTBALL_FULL", _start, new PlayerMembershipDetails(null, null, false), MembershipSource.Manual,
            SystemActor.Instance, _now);
        open.End(new MembershipEnding(_start, MembershipEndReason.AddedInError, null), SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        past.DomainEvents.Cast<MembershipChangedDomainEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                e => e.Change.ShouldBe(MembershipChange.Created),
                e => e.Status.ShouldBe(MembershipStatus.Ended),
                e => e.EndDate.ShouldBe(new DateOnly(2025, 6, 30)));
        open.DomainEvents.Cast<MembershipChangedDomainEvent>().Select(e => e.Change)
            .ShouldBe([MembershipChange.Created, MembershipChange.Voided]);
    }

    [Fact]
    public void A_past_assignment_is_created_ended_and_an_open_one_ended_in_error_is_voided()
    {
        var past = StaffAssignment.RecordPast(
            _swifts, _john, "TESTBALL_FULL", "TB_COACH", new DateOnly(2024, 1, 15),
            new StaffAssignmentEnding(new DateOnly(2025, 6, 30), MembershipEndReason.ContractExpired, null), MembershipSource.Manual,
            SystemActor.Instance, _now);
        var open = StaffAssignment.Start(
            _swifts, _john, "TESTBALL_FULL", "TB_COACH", _start, MembershipSource.Manual, SystemActor.Instance, _now);
        open.End(new StaffAssignmentEnding(_start, MembershipEndReason.AddedInError, null), SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        past.DomainEvents.Cast<MembershipChangedDomainEvent>().ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                e => e.Kind.ShouldBe(MembershipKind.Staff),
                e => e.Change.ShouldBe(MembershipChange.Created),
                e => e.Status.ShouldBe(MembershipStatus.Ended),
                e => e.EndDate.ShouldBe(new DateOnly(2025, 6, 30)));
        open.DomainEvents.Cast<MembershipChangedDomainEvent>().Select(e => (e.Change, e.Status))
            .ShouldBe([(MembershipChange.Created, MembershipStatus.Active), (MembershipChange.Voided, MembershipStatus.Ended)]);
    }

    [Fact]
    public void A_failed_change_raises_nothing()
    {
        var membership = PlayerMembership.Start(
            _swifts, _john, "TESTBALL_FULL", _start, new PlayerMembershipDetails(null, null, false), MembershipSource.Manual,
            SystemActor.Instance, _now);
        membership.ClearDomainEvents();

        membership.Reinstate(null, SystemActor.Instance, _now).IsFailure.ShouldBeTrue();
        membership.Void(null, SystemActor.Instance, _now).IsFailure.ShouldBeTrue();
        membership.End(new MembershipEnding(_start.AddDays(-1), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .IsFailure.ShouldBeTrue();
        var assignment = StaffAssignment.Start(
            _swifts, _john, "TESTBALL_FULL", "TB_COACH", _start, MembershipSource.Manual, SystemActor.Instance, _now);
        assignment.ClearDomainEvents();
        assignment.Reinstate(null, SystemActor.Instance, _now).IsFailure.ShouldBeTrue();
        assignment.Void(null, SystemActor.Instance, _now).IsFailure.ShouldBeTrue();
        assignment.DomainEvents.ShouldBeEmpty();

        membership.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void An_assignment_raises_one_event_per_change_as_staff()
    {
        var assignment = StaffAssignment.Start(
            _swifts, _john, "TESTBALL_FULL", "TB_COACH", _start, MembershipSource.Manual, SystemActor.Instance, _now);
        assignment.Suspend("Licence lapsed", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        assignment.Reinstate("Licence renewed", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        assignment.End(new StaffAssignmentEnding(new DateOnly(2026, 10, 16), MembershipEndReason.ContractExpired, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();
        assignment.Void(null, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        var events = assignment.DomainEvents.Cast<MembershipChangedDomainEvent>().ToList();
        events.Select(e => (e.Change, e.Status)).ShouldBe(
        [
            (MembershipChange.Created, MembershipStatus.Active),
            (MembershipChange.Suspended, MembershipStatus.Suspended),
            (MembershipChange.Reinstated, MembershipStatus.Active),
            (MembershipChange.Ended, MembershipStatus.Ended),
            (MembershipChange.Voided, MembershipStatus.Ended),
        ]);
        events.ShouldAllBe(e => e.MembershipId == assignment.Id && e.Kind == MembershipKind.Staff && e.Variant == "TESTBALL_FULL");
    }
}
