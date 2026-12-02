using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.UnitTests.TeamOperations;

/// <summary>A player membership's rules (S08 D2, D4, D5, D7): its start, a past one, the end of an open one, overlaps and numbers.</summary>
public sealed class PlayerMembershipTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _swifts = Guid.CreateVersion7();
    private static readonly Guid _john = Guid.CreateVersion7();

    [Fact]
    public void A_membership_starts_active_and_open_with_one_history_row()
    {
        var membership = Start(new DateOnly(2026, 1, 10));

        (membership.Status, membership.IsOpen, membership.EndDate).ShouldBe((PlayerMembershipStatus.Active, true, null));
        var row = membership.StatusHistory.ShouldHaveSingleItem();
        (row.FromStatus, row.ToStatus, row.MembershipId).ShouldBe((null, PlayerMembershipStatus.Active, membership.Id));
    }

    [Fact]
    public void A_past_membership_is_recorded_ended_with_its_dates_and_reason()
    {
        var membership = PlayerMembership.RecordPast(
            _swifts, _john, "TESTBALL_FULL", new DateOnly(2024, 1, 15), new PlayerMembershipDetails(null, null, false),
            new MembershipEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Released, null), MembershipSource.Manual,
            SystemActor.Instance, _now);

        (membership.Status, membership.IsOpen, membership.EndDate, membership.EndReason)
            .ShouldBe((PlayerMembershipStatus.Ended, false, new DateOnly(2025, 6, 30), MembershipEndReason.Released));
        membership.StatusHistory.ShouldHaveSingleItem().ToStatus.ShouldBe(PlayerMembershipStatus.Ended);
        Should.Throw<ArgumentException>(() => PlayerMembership.RecordPast(
            _swifts, _john, "TESTBALL_FULL", new DateOnly(2024, 1, 15), new PlayerMembershipDetails(null, null, false),
            new MembershipEnding(new DateOnly(2024, 1, 14), MembershipEndReason.Released, null), MembershipSource.Manual,
            SystemActor.Instance, _now));
    }

    [Fact]
    public void A_membership_is_suspended_with_a_reason_and_reinstated_each_once()
    {
        var membership = Start(new DateOnly(2025, 1, 10));

        membership.Reinstate(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
        membership.Suspend("Registration fee unpaid", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        membership.Suspend("Again", SystemActor.Instance, _now).Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
        (membership.Status, membership.IsOpen).ShouldBe((PlayerMembershipStatus.Suspended, true));
        membership.Reinstate("Fee paid", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        membership.Status.ShouldBe(PlayerMembershipStatus.Active);
        membership.StatusHistory.Select(c => (c.FromStatus, c.ToStatus, c.Reason)).ShouldBe(
        [
            (null, PlayerMembershipStatus.Active, null),
            (PlayerMembershipStatus.Active, PlayerMembershipStatus.Suspended, "Registration fee unpaid"),
            (PlayerMembershipStatus.Suspended, PlayerMembershipStatus.Active, "Fee paid"),
        ]);
        Should.Throw<ArgumentException>(() => membership.Suspend(" ", SystemActor.Instance, _now));
    }

    [Fact]
    public void A_suspended_membership_ends_and_an_ended_one_moves_no_more()
    {
        var membership = Start(new DateOnly(2025, 1, 10));
        membership.Suspend("Registration fee unpaid", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        membership.End(new MembershipEnding(new DateOnly(2026, 10, 16), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();

        (membership.Status, membership.IsOpen).ShouldBe((PlayerMembershipStatus.Ended, false));
        var last = membership.StatusHistory[^1];
        (last.FromStatus, last.ToStatus).ShouldBe((PlayerMembershipStatus.Suspended, PlayerMembershipStatus.Ended));
        membership.Suspend("Late", SystemActor.Instance, _now).Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
        membership.Reinstate(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
    }

    [Fact]
    public void An_ended_membership_is_voided_once_keeping_its_dates_and_an_open_one_is_not()
    {
        var membership = Start(new DateOnly(2025, 1, 10));
        membership.Void(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
        membership.End(new MembershipEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Other, "Wrong dates"), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();

        membership.Void("Dates entered wrongly", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        (membership.IsVoid, membership.EndReason, membership.EndDate, membership.EndNote)
            .ShouldBe((true, MembershipEndReason.AddedInError, new DateOnly(2025, 6, 30), "Dates entered wrongly"));
        var last = membership.StatusHistory[^1];
        (last.FromStatus, last.ToStatus, last.Reason).ShouldBe((PlayerMembershipStatus.Ended, PlayerMembershipStatus.Ended, "Dates entered wrongly"));
        membership.Void(null, SystemActor.Instance, _now).Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
    }

    [Fact]
    public void Ending_an_open_membership_closes_it_once_and_not_before_its_start()
    {
        var membership = Start(new DateOnly(2025, 1, 10));

        membership.End(new MembershipEnding(new DateOnly(2025, 1, 9), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_DATES_INVALID");
        membership.End(new MembershipEnding(new DateOnly(2026, 10, 16), MembershipEndReason.TransferredOut, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();
        membership.End(new MembershipEnding(new DateOnly(2026, 10, 16), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");

        (membership.Status, membership.EndDate, membership.EndReason)
            .ShouldBe((PlayerMembershipStatus.Ended, new DateOnly(2026, 10, 16), MembershipEndReason.TransferredOut));
        membership.StatusHistory.Select(c => (c.FromStatus, c.ToStatus)).ShouldBe(
            [(null, PlayerMembershipStatus.Active), (PlayerMembershipStatus.Active, PlayerMembershipStatus.Ended)]);
    }

    [Fact]
    public void An_end_for_another_reason_needs_a_note()
    {
        var membership = Start(new DateOnly(2025, 1, 10));

        Should.Throw<ArgumentException>(() =>
            membership.End(new MembershipEnding(new DateOnly(2026, 1, 1), MembershipEndReason.Other, null), SystemActor.Instance, _now));
        membership.End(new MembershipEnding(new DateOnly(2026, 1, 1), MembershipEndReason.Other, "Added by mistake"), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("2025-01-01", null, true)]
    [InlineData("2025-06-30", null, true)]
    [InlineData("2025-07-01", null, false)]
    [InlineData("2023-01-01", "2024-01-15", true)]
    [InlineData("2023-01-01", "2024-01-14", false)]
    public void A_period_overlaps_a_past_membership_when_they_share_a_day(string start, string? end, bool overlaps)
    {
        var past = PlayerMembership.RecordPast(
            _swifts, _john, "TESTBALL_FULL", new DateOnly(2024, 1, 15), new PlayerMembershipDetails(null, null, false),
            new MembershipEnding(new DateOnly(2025, 6, 30), MembershipEndReason.Released, null), MembershipSource.Manual,
            SystemActor.Instance, _now);

        past.Overlaps(DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture),
                end is null ? null : DateOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture))
            .ShouldBe(overlaps);
    }

    [Fact]
    public void An_open_membership_overlaps_every_later_period()
    {
        var open = Start(new DateOnly(2025, 1, 10));

        open.Overlaps(new DateOnly(2030, 1, 1), null).ShouldBeTrue();
        open.Overlaps(new DateOnly(2024, 1, 1), new DateOnly(2025, 1, 9)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("00", true)]
    [InlineData("099", true)]
    [InlineData("1000", false)]
    [InlineData("", false)]
    [InlineData("1a", false)]
    [InlineData("٣", false)]
    [InlineData(" 9", false)]
    public void A_shirt_number_is_one_to_three_ascii_digits(string number, bool valid) =>
        ShirtNumbers.IsValid(number).ShouldBe(valid);

    [Fact]
    public void An_open_membership_is_corrected_whole_and_names_the_fields_that_changed()
    {
        var membership = Start(new DateOnly(2026, 2, 1));
        membership.Suspend("Registration fee unpaid", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        var first = membership.Correct(new DateOnly(2026, 1, 15), new PlayerMembershipDetails("TB_WING", "11", false));
        var same = membership.Correct(new DateOnly(2026, 1, 15), new PlayerMembershipDetails("TB_WING", "11", false));
        var cleared = membership.Correct(new DateOnly(2026, 1, 15), new PlayerMembershipDetails(null, null, false));

        first.Value.ShouldBe(["startDate", "position", "shirtNumber"]);
        same.Value.ShouldBeEmpty();
        cleared.Value.ShouldBe(["position", "shirtNumber"]);
        (membership.StartDate, membership.Position, membership.ShirtNumber, membership.Status)
            .ShouldBe((new DateOnly(2026, 1, 15), null, null, PlayerMembershipStatus.Suspended));
        membership.StatusHistory.Count.ShouldBe(2);
        Should.Throw<ArgumentException>(() => membership.Correct(new DateOnly(2026, 1, 15), new PlayerMembershipDetails(null, null, true)));
        Should.Throw<ArgumentException>(() => membership.Correct(new DateOnly(2026, 1, 15), new PlayerMembershipDetails(null, "1000", false)));
    }

    [Fact]
    public void An_ended_membership_is_not_corrected()
    {
        var membership = Start(new DateOnly(2025, 1, 10));
        membership.End(new MembershipEnding(new DateOnly(2026, 6, 30), MembershipEndReason.Released, null), SystemActor.Instance, _now)
            .IsSuccess.ShouldBeTrue();

        var corrected = membership.Correct(new DateOnly(2025, 2, 1), new PlayerMembershipDetails(null, "9", false));

        corrected.Error!.Code.ShouldBe("PLAYER_MEMBERSHIP_STATUS_INVALID");
        membership.StartDate.ShouldBe(new DateOnly(2025, 1, 10));
    }

    private static PlayerMembership Start(DateOnly startDate) => PlayerMembership.Start(
        _swifts, _john, "TESTBALL_FULL", startDate, new PlayerMembershipDetails("TB_STRIKER", "9", false), MembershipSource.Manual,
        SystemActor.Instance, _now);
}
