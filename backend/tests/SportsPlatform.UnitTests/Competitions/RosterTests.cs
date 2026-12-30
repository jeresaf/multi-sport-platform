using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// Rosters (S09-T4a; D9, D10): created with an approved registration, entries with their numbers and the limit, and the
/// lifecycle with return, lock and reopen. The use cases check the candidates and the other rosters of the edition.
/// </summary>
public sealed class RosterTests
{
    private static readonly DateTimeOffset _now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly _today = new(2027, 1, 10);

    /// <summary>The edition of the last registration made (a new test class instance per test).</summary>
    private Edition _edition = null!;

    private Registration Approved()
    {
        var edition = _edition = Edition.Create(
            Guid.CreateVersion7(),
            new EditionDetails("2027", new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, EditionEntryMode.Direct),
            new EditionRules("FOOTBALL_LEAGUE", 2, "ROUND_ROBIN", 1, "{}", "{}", """{"format":{}}""", "sha256:" + new string('c', 64)),
            "2027",
            SystemActor.Instance,
            _now);
        return Registration.Enter(edition, Guid.CreateVersion7(), null, SystemActor.Instance, _now).Value;
    }

    private Roster NewRoster()
    {
        var registration = Approved();
        return Roster.Create(registration.Id, registration.EditionId, registration.TeamId, SystemActor.Instance, _now);
    }

    private static RosterEntry Add(Roster roster, string? number = null, int max = 30) =>
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), number, null, max, _today).Value;

    private Roster WithEntries(int count)
    {
        var roster = NewRoster();
        for (var i = 1; i <= count; i++)
        {
            Add(roster, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return roster;
    }

    [Fact]
    public void A_roster_is_created_as_a_draft_of_its_registration_with_its_first_history_row()
    {
        var registration = Approved();

        var roster = Roster.Create(registration.Id, registration.EditionId, registration.TeamId, SystemActor.Instance, _now);

        roster.Status.ShouldBe(RosterStatus.Draft);
        roster.RegistrationId.ShouldBe(registration.Id);
        roster.EditionId.ShouldBe(registration.EditionId);
        roster.TeamId.ShouldBe(registration.TeamId);
        roster.CheckedRulesVersion.ShouldBeNull();
        roster.StatusHistory.ShouldHaveSingleItem().FromStatus.ShouldBeNull();
        roster.StatusHistory[0].ToStatus.ShouldBe(RosterStatus.Draft);
    }

    [Fact]
    public void A_roster_needs_its_registration_edition_and_team() =>
        Should.Throw<ArgumentException>(() => Roster.Create(Guid.CreateVersion7(), Guid.Empty, Guid.CreateVersion7(), SystemActor.Instance, _now));

    [Fact]
    public void A_person_is_added_once_and_a_number_is_worn_by_one_active_entry()
    {
        var roster = NewRoster();
        var personId = Guid.CreateVersion7();
        var entry = roster.AddEntry(personId, Guid.CreateVersion7(), "7", "FW", 30, _today).Value;

        entry.Status.ShouldBe(RosterEntryStatus.Active);
        entry.AddedOn.ShouldBe(_today);
        roster.AddEntry(personId, Guid.CreateVersion7(), "8", null, 30, _today).Error.ShouldBe(CompetitionsErrors.RosterPersonAlreadyAdded);
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "7", null, 30, _today).Error
            .ShouldBe(CompetitionsErrors.RosterShirtNumberTaken);

        // "07" is another number (S08 D7), and no number at all is never taken.
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "07", null, 30, _today).IsSuccess.ShouldBeTrue();
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, 30, _today).IsSuccess.ShouldBeTrue();
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, 30, _today).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void A_full_roster_refuses_another_entry_and_a_removal_frees_a_place()
    {
        var roster = NewRoster();
        var first = Add(roster, max: 2);
        Add(roster, max: 2);

        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, 2, _today).Error.ShouldBe(CompetitionsErrors.RosterFull);

        roster.RemoveEntry(first.Id, "Left the club", _today).IsSuccess.ShouldBeTrue();
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, 2, _today).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void A_removed_entry_stays_and_frees_its_number_and_the_person_may_be_added_again_as_a_new_entry()
    {
        var roster = NewRoster();
        var personId = Guid.CreateVersion7();
        var entry = roster.AddEntry(personId, Guid.CreateVersion7(), "9", null, 30, _today).Value;

        roster.RemoveEntry(entry.Id, "  Injured for the season ", _today).IsSuccess.ShouldBeTrue();

        entry.Status.ShouldBe(RosterEntryStatus.Removed);
        entry.RemovedOn.ShouldBe(_today);
        entry.RemovalReason.ShouldBe("Injured for the season");
        roster.UpdateEntry(entry.Id, "10", null).Error.ShouldBe(CompetitionsErrors.RosterEntryRemoved);
        roster.RemoveEntry(entry.Id, "Again", _today).Error.ShouldBe(CompetitionsErrors.RosterEntryRemoved);
        var again = roster.AddEntry(personId, Guid.CreateVersion7(), "9", null, 30, _today).Value;
        again.Id.ShouldNotBe(entry.Id);
        roster.Entries.Count.ShouldBe(2);
    }

    [Fact]
    public void An_update_replaces_the_number_and_position_and_refuses_another_entry_s_number()
    {
        var roster = NewRoster();
        var keeper = roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "1", "GK", 30, _today).Value;
        var striker = Add(roster, "9");

        roster.UpdateEntry(keeper.Id, "1", null).IsSuccess.ShouldBeTrue();
        keeper.Position.ShouldBeNull();
        roster.UpdateEntry(keeper.Id, "9", "GK").Error.ShouldBe(CompetitionsErrors.RosterShirtNumberTaken);
        roster.UpdateEntry(striker.Id, null, "FW").IsSuccess.ShouldBeTrue();
        striker.ShirtNumber.ShouldBeNull();
        roster.UpdateEntry(Guid.CreateVersion7(), "4", null).Error.ShouldBe(CompetitionsErrors.RosterEntryNotFound);
    }

    [Fact]
    public void A_roster_above_the_rules_maximum_is_not_submitted()
    {
        var roster = NewRoster();
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "1", null, max: 30, _today).IsSuccess.ShouldBeTrue();
        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "2", null, max: 30, _today).IsSuccess.ShouldBeTrue();

        roster.Submit(1, max: 1, requiresApproval: true, rulesVersion: 2, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterTooLarge);
        roster.Status.ShouldBe(RosterStatus.Draft);
        roster.Submit(1, max: 2, requiresApproval: true, rulesVersion: 2, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Submit_refuses_a_roster_below_the_minimum_and_records_the_rules_version()
    {
        var roster = WithEntries(10);

        roster.Submit(11, max: 30, requiresApproval: true, rulesVersion: 1, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterTooSmall);
        roster.Status.ShouldBe(RosterStatus.Draft);

        Add(roster, "11");
        roster.Submit(11, max: 30, requiresApproval: true, rulesVersion: 2, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.Status.ShouldBe(RosterStatus.Submitted);
        roster.CheckedRulesVersion.ShouldBe(2);
    }

    [Fact]
    public void Without_required_approval_submit_goes_on_to_approved_with_two_history_rows()
    {
        var roster = WithEntries(3);

        roster.Submit(1, max: 30, requiresApproval: false, rulesVersion: null, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        roster.Status.ShouldBe(RosterStatus.Approved);
        roster.StatusHistory.Select(c => (c.FromStatus, c.ToStatus)).ShouldBe(
        [
            (null, RosterStatus.Draft),
            (RosterStatus.Draft, RosterStatus.Submitted),
            (RosterStatus.Submitted, RosterStatus.Approved),
        ]);
    }

    [Fact]
    public void A_returned_roster_is_a_draft_again_with_the_notes_in_its_history()
    {
        var roster = WithEntries(1);
        roster.Submit(1, max: 30, requiresApproval: true, rulesVersion: 1, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        roster.Return(" Add the goalkeepers' numbers ", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        roster.Status.ShouldBe(RosterStatus.Draft);
        roster.StatusHistory[^1].Reason.ShouldBe("Add the goalkeepers' numbers");
        Add(roster, "2").ShouldNotBeNull();
    }

    [Fact]
    public void A_locked_roster_takes_no_change_until_reopened_with_a_reason_and_then_is_submitted_again()
    {
        var roster = WithEntries(2);
        var entry = roster.Entries[0];
        roster.Submit(1, max: 30, requiresApproval: true, rulesVersion: 1, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.Approve(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.Lock(_edition, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.DomainEvents.OfType<RosterBecameLocked>().ShouldHaveSingleItem().ShouldBe(
            new RosterBecameLocked(roster.Id, roster.RegistrationId, roster.EditionId, _edition.CompetitionId, roster.TeamId, _now));

        roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, 30, _today).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.UpdateEntry(entry.Id, "99", null).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.RemoveEntry(entry.Id, "Left", _today).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.Submit(1, max: 30, requiresApproval: true, rulesVersion: 1, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);

        roster.Reopen("A registration error", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.Status.ShouldBe(RosterStatus.Reopened);
        roster.StatusHistory[^1].Reason.ShouldBe("A registration error");
        roster.UpdateEntry(entry.Id, "99", null).IsSuccess.ShouldBeTrue();
        roster.Submit(1, max: 30, requiresApproval: false, rulesVersion: 2, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.Status.ShouldBe(RosterStatus.Approved);
    }

    [Theory]
    [InlineData(RosterStatus.Draft, RosterStatus.Approved)]
    [InlineData(RosterStatus.Draft, RosterStatus.Locked)]
    [InlineData(RosterStatus.Draft, RosterStatus.Reopened)]
    [InlineData(RosterStatus.Submitted, RosterStatus.Locked)]
    [InlineData(RosterStatus.Approved, RosterStatus.Draft)]
    [InlineData(RosterStatus.Approved, RosterStatus.Submitted)]
    [InlineData(RosterStatus.Locked, RosterStatus.Draft)]
    [InlineData(RosterStatus.Locked, RosterStatus.Submitted)]
    [InlineData(RosterStatus.Reopened, RosterStatus.Approved)]
    public void Moves_outside_the_machine_are_refused(RosterStatus from, RosterStatus to) =>
        RosterTransitions.IsAllowed(from, to).ShouldBeFalse();

    [Fact]
    public void Approving_a_draft_and_returning_or_locking_a_draft_are_status_invalid()
    {
        var roster = WithEntries(1);

        roster.Approve(SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.Return("Notes", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.Lock(_edition, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.Reopen("Reason", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
        roster.StatusHistory.Count.ShouldBe(1);
        roster.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void A_roster_is_locked_with_its_own_edition_only()
    {
        var roster = WithEntries(1);
        var other = _edition;
        NewRoster();

        Should.Throw<ArgumentException>(() => roster.Lock(_edition, SystemActor.Instance, _now));
        roster.Lock(other, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RosterStatusInvalid);
    }

    [Fact]
    public void The_history_reads_in_the_order_it_happened_even_when_two_rows_share_an_instant()
    {
        var roster = WithEntries(1);
        roster.Submit(1, max: 30, requiresApproval: true, rulesVersion: null, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        roster.Return("Numbers", SystemActor.Instance, _now.AddMinutes(1)).IsSuccess.ShouldBeTrue();
        roster.Submit(1, max: 30, requiresApproval: false, rulesVersion: null, SystemActor.Instance, _now.AddMinutes(2)).IsSuccess.ShouldBeTrue();

        // As a read may return them: the last two rows share an instant and their IDs needn't sort.
        var shuffled = roster.StatusHistory.Reverse().ToList();

        RosterStatusChange.InOrder(shuffled).Select(c => c.ToStatus).ShouldBe(
            [RosterStatus.Draft, RosterStatus.Submitted, RosterStatus.Draft, RosterStatus.Submitted, RosterStatus.Approved]);
    }
}
