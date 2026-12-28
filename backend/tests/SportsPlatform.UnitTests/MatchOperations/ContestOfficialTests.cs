using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>An official's assignment (S11 D4): what it keeps, and that it is removed once, for good.</summary>
public sealed class ContestOfficialTests
{
    private static readonly DateTimeOffset _now = new(2027, 2, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_assignment_keeps_what_it_was_judged_on_and_who_made_it()
    {
        var (contest, person) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        var official = ContestOfficial.Assign(contest, person, "REFEREE", "Class 1", new DateOnly(2027, 6, 30), SystemActor.Instance, _now);

        (official.ContestId, official.PersonId, official.Role, official.Status).ShouldBe((contest, person, "REFEREE", OfficialAssignmentStatus.Assigned));
        (official.Grade, official.LicenceValidUntil).ShouldBe(("Class 1", new DateOnly(2027, 6, 30)));
        (official.AssignedByKind, official.AssignedAt, official.RemovedAt).ShouldBe((ActorKind.System, _now, null));
    }

    [Fact]
    public void It_is_removed_once_with_a_reason()
    {
        var official = ContestOfficial.Assign(Guid.CreateVersion7(), Guid.CreateVersion7(), "REFEREE", null, null, SystemActor.Instance, _now);
        Should.Throw<ArgumentException>(() => official.Remove(" ", SystemActor.Instance, _now));

        official.Remove(" Travelling that day ", SystemActor.Instance, _now.AddDays(1));

        (official.Status, official.RemovalReason, official.RemovedByKind, official.RemovedAt)
            .ShouldBe((OfficialAssignmentStatus.Removed, "Travelling that day", ActorKind.System, _now.AddDays(1)));
        Should.Throw<InvalidOperationException>(() => official.Remove("Again", SystemActor.Instance, _now));
    }

    [Fact]
    public void An_assignment_needs_a_contest_a_person_and_a_role()
    {
        Should.Throw<ArgumentException>(() => ContestOfficial.Assign(Guid.Empty, Guid.CreateVersion7(), "REFEREE", null, null, SystemActor.Instance, _now));
        Should.Throw<ArgumentException>(() => ContestOfficial.Assign(Guid.CreateVersion7(), Guid.Empty, "REFEREE", null, null, SystemActor.Instance, _now));
        Should.Throw<ArgumentException>(() => ContestOfficial.Assign(Guid.CreateVersion7(), Guid.CreateVersion7(), " ", null, null, SystemActor.Instance, _now));
    }
}
