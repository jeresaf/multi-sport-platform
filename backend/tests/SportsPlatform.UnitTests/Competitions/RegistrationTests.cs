using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// Registrations (S09-T3a; D8, Q76): a direct entry, an application and its decisions, withdrawals and disqualifications,
/// the history, the events, and what the edition's status allows.
/// </summary>
public sealed class RegistrationTests
{
    private static readonly DateTimeOffset _now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _teamId = Guid.CreateVersion7();

    private static Edition EditionIn(EditionStatus status)
    {
        var edition = Edition.Create(
            Guid.CreateVersion7(),
            new EditionDetails("2027", new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, EditionEntryMode.Registration),
            new EditionRules("FOOTBALL_LEAGUE", 2, "ROUND_ROBIN", 1, "{}", "{}", """{"format":{}}""", "sha256:" + new string('c', 64)),
            "2027",
            SystemActor.Instance,
            _now);
        switch (status)
        {
            case EditionStatus.Draft:
                break;
            case EditionStatus.RegistrationOpen:
                edition.OpenRegistration(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
                break;
            case EditionStatus.RegistrationClosed:
                edition.OpenRegistration(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
                edition.CloseRegistration(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
                break;
            case EditionStatus.Cancelled:
                edition.Cancel("Not held this year", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Not reachable before S09-T5b.");
        }

        return edition;
    }

    private static Registration Submitted(Edition edition)
    {
        var registration = Registration.Apply(edition.Id, _teamId, null, SystemActor.Instance, _now);
        registration.Submit(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        return registration;
    }

    private static Registration Entered(Edition edition) =>
        Registration.Enter(edition, _teamId, null, SystemActor.Instance, _now).Value;

    [Fact]
    public void A_direct_entry_is_an_approved_entrant_with_its_first_history_row_and_event()
    {
        var edition = EditionIn(EditionStatus.Draft);

        var registration = Registration.Enter(edition, _teamId, "Late entry agreed by the board", SystemActor.Instance, _now).Value;

        (registration.EditionId, registration.TeamId, registration.Status, registration.Source, registration.Note)
            .ShouldBe((edition.Id, _teamId, RegistrationStatus.Approved, RegistrationSource.Direct, "Late entry agreed by the board"));
        (registration.SubmittedAt, registration.DecidedAt).ShouldBe((null, _now));
        var first = registration.StatusHistory.ShouldHaveSingleItem();
        (first.RegistrationId, first.FromStatus, first.ToStatus).ShouldBe((registration.Id, null, RegistrationStatus.Approved));
        registration.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new RegistrationBecameEntrant(registration.Id, edition.Id, edition.CompetitionId, _teamId, _now));
    }

    [Theory]
    [InlineData(EditionStatus.Draft, true)]
    [InlineData(EditionStatus.RegistrationOpen, true)]
    [InlineData(EditionStatus.RegistrationClosed, true)]
    [InlineData(EditionStatus.Cancelled, false)]
    public void A_direct_entry_needs_an_edition_that_takes_one(EditionStatus status, bool allowed)
    {
        var entered = Registration.Enter(EditionIn(status), _teamId, null, SystemActor.Instance, _now);

        if (allowed)
        {
            entered.IsSuccess.ShouldBeTrue();
        }
        else
        {
            entered.Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        }
    }

    [Fact]
    public void An_application_is_a_draft_until_submitted_then_approved_as_an_entrant()
    {
        var edition = EditionIn(EditionStatus.RegistrationOpen);
        var registration = Registration.Apply(edition.Id, _teamId, null, SystemActor.Instance, _now);
        (registration.Status, registration.Source).ShouldBe((RegistrationStatus.Draft, RegistrationSource.Applied));

        registration.Submit(SystemActor.Instance, _now.AddHours(1)).IsSuccess.ShouldBeTrue();
        registration.Approve(edition, SystemActor.Instance, _now.AddHours(2)).IsSuccess.ShouldBeTrue();

        (registration.Status, registration.SubmittedAt, registration.DecidedAt)
            .ShouldBe((RegistrationStatus.Approved, _now.AddHours(1), _now.AddHours(2)));
        registration.StatusHistory.Select(c => (c.FromStatus, c.ToStatus)).ShouldBe(
        [
            (null, RegistrationStatus.Draft),
            (RegistrationStatus.Draft, RegistrationStatus.Submitted),
            (RegistrationStatus.Submitted, RegistrationStatus.Approved),
        ]);
        registration.DomainEvents.OfType<RegistrationBecameEntrant>().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_waitlisted_registration_may_be_approved_later()
    {
        var edition = EditionIn(EditionStatus.RegistrationClosed);
        var registration = Submitted(edition);

        registration.Waitlist(edition, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        registration.Approve(edition, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        registration.Status.ShouldBe(RegistrationStatus.Approved);
    }

    [Fact]
    public void A_rejection_keeps_its_reason_and_frees_the_team_s_place()
    {
        var edition = EditionIn(EditionStatus.RegistrationOpen);
        var registration = Submitted(edition);

        registration.Reject(edition, "  Fees not paid  ", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        (registration.Status, registration.DecisionReason).ShouldBe((RegistrationStatus.Rejected, "Fees not paid"));
        registration.StatusHistory[^1].Reason.ShouldBe("Fees not paid");
        RegistrationTransitions.HoldsPlace(registration.Status).ShouldBeFalse();
        registration.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(EditionStatus.Draft)]
    [InlineData(EditionStatus.Cancelled)]
    public void Decisions_need_an_edition_with_registration_open_or_closed(EditionStatus status)
    {
        var edition = EditionIn(status);
        var registration = Registration.Apply(edition.Id, _teamId, null, SystemActor.Instance, _now);
        registration.Submit(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        registration.Approve(edition, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        registration.Reject(edition, "Fees not paid", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        registration.Waitlist(edition, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        registration.Status.ShouldBe(RegistrationStatus.Submitted);
    }

    [Fact]
    public void Withdrawing_an_entrant_raises_its_removal_and_withdrawing_an_application_raises_nothing()
    {
        var edition = EditionIn(EditionStatus.RegistrationOpen);
        var entrant = Entered(edition);
        entrant.ClearDomainEvents();
        var application = Submitted(edition);

        entrant.Withdraw(edition, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        application.Withdraw(edition, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        entrant.DomainEvents.ShouldHaveSingleItem().ShouldBe(
            new RegistrationEntrantRemoved(entrant.Id, edition.Id, edition.CompetitionId, _teamId, RegistrationStatus.Withdrawn, _now));
        application.DomainEvents.ShouldBeEmpty();
        (entrant.Status, application.Status).ShouldBe((RegistrationStatus.Withdrawn, RegistrationStatus.Withdrawn));
    }

    [Fact]
    public void A_disqualified_entrant_keeps_its_reason_and_its_place()
    {
        var edition = EditionIn(EditionStatus.RegistrationClosed);
        var entrant = Entered(edition);
        entrant.ClearDomainEvents();

        entrant.Disqualify(edition, "Fielded an ineligible player", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        (entrant.Status, entrant.DecisionReason).ShouldBe((RegistrationStatus.Disqualified, "Fielded an ineligible player"));
        RegistrationTransitions.HoldsPlace(entrant.Status).ShouldBeTrue();
        entrant.DomainEvents.OfType<RegistrationEntrantRemoved>().ShouldHaveSingleItem().Status.ShouldBe(RegistrationStatus.Disqualified);
    }

    [Fact]
    public void A_cancelled_edition_takes_no_withdrawal_or_disqualification()
    {
        var open = EditionIn(EditionStatus.RegistrationOpen);
        var entrant = Entered(open);
        open.Cancel("Not held this year", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        entrant.Withdraw(open, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        entrant.Disqualify(open, "Fielded an ineligible player", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
    }

    [Fact]
    public void Moves_the_machine_doesn_t_have_are_refused_and_change_nothing()
    {
        var edition = EditionIn(EditionStatus.RegistrationOpen);
        var entrant = Entered(edition);

        entrant.Approve(edition, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RegistrationStatusInvalid);
        entrant.Reject(edition, "Too late", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RegistrationStatusInvalid);
        entrant.Waitlist(edition, SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.RegistrationStatusInvalid);
        Submitted(edition).Disqualify(edition, "Too late", SystemActor.Instance, _now).Error
            .ShouldBe(CompetitionsErrors.RegistrationStatusInvalid);
        entrant.StatusHistory.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_registration_is_changed_only_with_its_own_edition() =>
        Should.Throw<ArgumentException>(() =>
            Submitted(EditionIn(EditionStatus.RegistrationOpen)).Approve(EditionIn(EditionStatus.RegistrationOpen), SystemActor.Instance, _now));

    [Theory]
    [InlineData(RegistrationStatus.Draft, RegistrationStatus.Submitted, true)]
    [InlineData(RegistrationStatus.Draft, RegistrationStatus.Approved, false)]
    [InlineData(RegistrationStatus.Submitted, RegistrationStatus.Approved, true)]
    [InlineData(RegistrationStatus.Submitted, RegistrationStatus.Rejected, true)]
    [InlineData(RegistrationStatus.Submitted, RegistrationStatus.Waitlisted, true)]
    [InlineData(RegistrationStatus.Waitlisted, RegistrationStatus.Approved, true)]
    [InlineData(RegistrationStatus.Waitlisted, RegistrationStatus.Rejected, false)]
    [InlineData(RegistrationStatus.Draft, RegistrationStatus.Withdrawn, true)]
    [InlineData(RegistrationStatus.Submitted, RegistrationStatus.Withdrawn, true)]
    [InlineData(RegistrationStatus.Approved, RegistrationStatus.Withdrawn, true)]
    [InlineData(RegistrationStatus.Waitlisted, RegistrationStatus.Withdrawn, true)]
    [InlineData(RegistrationStatus.Approved, RegistrationStatus.Disqualified, true)]
    [InlineData(RegistrationStatus.Rejected, RegistrationStatus.Approved, false)]
    [InlineData(RegistrationStatus.Withdrawn, RegistrationStatus.Approved, false)]
    [InlineData(RegistrationStatus.Disqualified, RegistrationStatus.Approved, false)]
    public void The_machine_is_as_built(RegistrationStatus from, RegistrationStatus to, bool allowed) =>
        RegistrationTransitions.IsAllowed(from, to).ShouldBe(allowed);
}
