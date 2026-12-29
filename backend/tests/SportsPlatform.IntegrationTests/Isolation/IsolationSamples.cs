using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Entitlements;
using SportsPlatform.IntegrationTests.Messaging;
using SportsPlatform.IntegrationTests.Persistence;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Domain.Rosters.Eligibility;
using SportsPlatform.Modules.Identity.Domain.Invitations;
using SportsPlatform.Modules.Identity.Domain.Memberships;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Identity.Infrastructure.Users;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Platform.Contracts.Media;
using SportsPlatform.Modules.Platform.Domain.Media;
using SportsPlatform.Modules.Registry.Domain;
using SportsPlatform.Modules.Registry.Domain.Organisations;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Consents;
using SportsPlatform.Modules.Registry.Domain.People.Duplicates;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.Registry.Domain.Venues;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;
using SportsPlatform.Modules.Tenancy.Contracts.Subscriptions;
using SportsPlatform.Modules.Tenancy.Domain.Entitlements;
using SportsPlatform.Modules.Tenancy.Domain.Settings;
using SportsPlatform.Modules.Tenancy.Domain.Sports;
using SportsPlatform.Modules.Tenancy.Domain.Subscriptions;
using SportsPlatform.Modules.Tenancy.Domain.Tenants;
using AgeStatus = SportsPlatform.Modules.Registry.Contracts.People.AgeStatus;

namespace SportsPlatform.IntegrationTests.Isolation;

/// <summary>
/// Builds rows of one tenant-owned entity type for <see cref="TenantIsolationTests"/>. Every <see cref="ITenantOwned"/>
/// entity of every module DbContext needs one in <see cref="IsolationSamples.All"/>; the harness fails without it.
/// </summary>
public interface IIsolationSample
{
    Type EntityType { get; }

    /// <summary>
    /// Adds a new entity, and any parents it needs, to <paramref name="context"/>; the harness saves it. Leave its tenant
    /// empty (the interceptor stamps it) unless the entity takes it from its parent, like a tenant's status history:
    /// the harness then runs under that tenant.
    /// </summary>
    Entity Add(DbContext context);

    /// <summary>
    /// A new entity that points at <paramref name="principalId"/> through <paramref name="foreignKey"/>, for each
    /// tenant-owned foreign key onto another sample's type; null if this type has no such key.
    /// </summary>
    Entity? Referencing(IForeignKey foreignKey, Guid principalId);
}

/// <summary>The samples. Add one when a module adds a tenant-owned entity (.claude/rules/testing.md).</summary>
public static class IsolationSamples
{
    public static IReadOnlyList<IIsolationSample> All { get; } =
    [
        new TenantStatusChangeSample(),
        new TenantSettingsSample(),
        new SubscriptionPeriodSample(),
        new EntitlementOverrideSample(),
        new TenantSportSample(),
        new TenantProbeSample(),
        new TenantProbeNoteSample(),
        new TenantProbeNoteMarkSample(),
        new ConsumedNoteSample(),
        new TenantMembershipSample(),
        new RoleAssignmentSample(),
        new InvitationSample(),
        new InvitationRoleSample(),
        new PersonSample(),
        new PersonAliasSample(),
        new PersonStatusChangeSample(),
        new ExternalIdentifierSample(),
        new DuplicateDecisionSample(),
        new AthleteProfileSample(),
        new ProfileStatusChangeSample(),
        new StaffProfileSample(),
        new StaffCapabilitySample(),
        new OfficialProfileSample(),
        new OfficialCapabilitySample(),
        new GuardianConsentSample(),
        new VenueSample(),
        new VenueStatusChangeSample(),
        new VenueAliasSample(),
        new OrganisationSample(),
        new OrganisationStatusChangeSample(),
        new OrganisationParentLinkSample(),
        new OrganisationAliasSample(),
        new TeamSample(),
        new TeamStatusChangeSample(),
        new TeamAliasSample(),
        new MediaAssetSample(),
        new PlayerMembershipSample(),
        new PlayerMembershipStatusChangeSample(),
        new StaffAssignmentSample(),
        new StaffAssignmentStatusChangeSample(),
        new TeamPolicySample(),
        new CompetitionSample(),
        new CompetitionStatusChangeSample(),
        new EditionSample(),
        new EditionStatusChangeSample(),
        new EditionRulesVersionSample(),
        new RegistrationSample(),
        new RegistrationStatusChangeSample(),
        new RosterSample(),
        new RosterEntrySample(),
        new RosterStatusChangeSample(),
        new EligibilityEvaluationSample(),
        new EligibilityOverrideSample(),
        new DrawSample(),
        new StageSample(),
        new RoundSample(),
        new PairingSample(),
        new StructureStatusChangeSample(),
        new ContestSample(),
        new ContestParticipantSample(),
        new ContestScheduleVersionSample(),
        new ContestStatusChangeSample(),
        new ContestOfficialSample(),
        new ContestLineupSample(),
        new ContestLineupPlayerSample(),
        new ContestLineupStaffSample(),
        new ContestLineupRevisionSample(),
        new ContestLineupStatusChangeSample(),
        new ContestReadinessOverrideSample(),
        new FixturePolicySample(),
        new FixtureGenerationRunSample(),
    ];

    public static IIsolationSample For(Type entityType) =>
        All.SingleOrDefault(sample => sample.EntityType == entityType)
        ?? throw new InvalidOperationException($"No isolation sample for {entityType.Name}; add one to {nameof(IsolationSamples)}.");

    /// <summary>Tenancy: the history row a new tenant gets; it carries that tenant's ID.</summary>
    private sealed class TenantStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantStatusChange);

        public Entity Add(DbContext context)
        {
            var profile = new TenantProfile("Mvule Youth Football League", "Mvule Youth", "UG");
            var tenant = Tenant.Create("mvule-youth", profile, SystemActor.Instance, new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
            context.Add(tenant);
            return tenant.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Tenancy: a new tenant's settings; they carry that tenant's ID, which the tenants table must have.</summary>
    private sealed class TenantSettingsSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantSettings);

        public Entity Add(DbContext context)
        {
            var profile = new TenantProfile("Eastern Lakes Schools Sports Council", "ELSSC", "UG");
            var tenant = Tenant.Create("elssc", profile, SystemActor.Instance, new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
            var settings = TenantSettings.Create(tenant.Id, TenantSettingsValues.Defaults("Africa/Kampala", "en-UG", "UGX", publicEnabled: true));
            context.AddRange(tenant, settings);
            return settings;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>
    /// Tenancy: a period of a new tenant. The tenants table must have its tenant, so the sample gives it the new tenant's
    /// ID (as the interceptor would when saved under that tenant).
    /// </summary>
    private sealed class SubscriptionPeriodSample : IIsolationSample
    {
        public Type EntityType => typeof(SubscriptionPeriod);

        public Entity Add(DbContext context)
        {
            var profile = new TenantProfile("Kampala Metro Sports Association", "KMSA", "UG");
            var tenant = Tenant.Create("kmsa", profile, SystemActor.Instance, new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
            var period = SubscriptionPeriod.Create(
                "STANDARD", SubscriptionKind.Complimentary, new DateOnly(2026, 10, 1), new DateOnly(2027, 3, 31), 30, 14);
            context.AddRange(tenant, period);
            context.Entry(period).Property(p => p.TenantId).CurrentValue = tenant.Id;
            return period;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    private sealed class EntitlementOverrideSample : IIsolationSample
    {
        public Type EntityType => typeof(EntitlementOverride);

        public Entity Add(DbContext context)
        {
            var profile = new TenantProfile("Eastern Lakes Schools Sports Council", "ELSSC", "UG");
            var tenant = Tenant.Create("elssc", profile, SystemActor.Instance, new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
            var entitlementOverride = EntitlementOverride.Create(
                "MAX_ACTIVE_EDITIONS", EntitlementValue.Quota(1), "Event pass: one edition", new DateOnly(2026, 11, 14));
            context.AddRange(tenant, entitlementOverride);
            context.Entry(entitlementOverride).Property(o => o.TenantId).CurrentValue = tenant.Id;
            return entitlementOverride;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    private sealed class TenantSportSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantSport);

        public Entity Add(DbContext context)
        {
            var profile = new TenantProfile("Eastern Lakes Schools Sports Council", "ELSSC", "UG");
            var now = new DateTimeOffset(2026, 11, 15, 8, 0, 0, TimeSpan.Zero);
            var tenant = Tenant.Create("elssc", profile, SystemActor.Instance, now);
            var sport = TenantSport.Enable("FOOTBALL_ASSOCIATION", SystemActor.Instance, now);
            context.AddRange(tenant, sport);
            context.Entry(sport).Property(s => s.TenantId).CurrentValue = tenant.Id;
            return sport;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    private sealed class TenantProbeSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantProbe);

        public Entity Add(DbContext context)
        {
            var probe = new TenantProbe("Nakivubo War Memorial Stadium");
            context.Add(probe);
            return probe;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    private sealed class TenantProbeNoteSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantProbeNote);

        public Entity Add(DbContext context)
        {
            var probe = new TenantProbe("Kitende Grounds");
            var note = new TenantProbeNote(probe.Id, "Pitch watered on Fridays");
            context.AddRange(probe, note);
            return note;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(TenantProbe)
                ? new TenantProbeNote(principalId, "Floodlights checked")
                : null;
    }

    private sealed class TenantProbeNoteMarkSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantProbeNoteMark);

        public Entity Add(DbContext context)
        {
            var probe = new TenantProbe("Seeta Hill Sports Field");
            var note = new TenantProbeNote(probe.Id, "Nets replaced");
            var mark = new TenantProbeNoteMark(note.Id, "Checked");
            context.AddRange(probe, note, mark);
            return mark;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(TenantProbeNote)
                ? new TenantProbeNoteMark(principalId, "Urgent")
                : null;
    }

    private sealed class ConsumedNoteSample : IIsolationSample
    {
        public Type EntityType => typeof(ConsumedNote);

        public Entity Add(DbContext context)
        {
            var note = new ConsumedNote(Guid.CreateVersion7());
            context.Add(note);
            return note;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Identity: a membership of a new (global) user; the user's key is not tenant-owned.</summary>
    private sealed class TenantMembershipSample : IIsolationSample
    {
        public Type EntityType => typeof(TenantMembership);

        public Entity Add(DbContext context) => IdentitySamples.AddMember(context, "grace.nakato@kmsa.example");

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Identity: a tenant-wide role held by a new member.</summary>
    private sealed class RoleAssignmentSample : IIsolationSample
    {
        public Type EntityType => typeof(RoleAssignment);

        public Entity Add(DbContext context)
        {
            var membership = IdentitySamples.AddMember(context, "daniel.kato@kmsa.example");
            return membership.AssignRole(IdentitySamples.Admin, AssignmentScope.Tenant, scopeId: null, SystemActor.Instance, IdentitySamples.Now).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(TenantMembership)
                ? RoleAssignment.Grant(principalId, IdentitySamples.Admin, AssignmentScope.Tenant, scopeId: null, SystemActor.Instance, IdentitySamples.Now)
                : null;
    }

    /// <summary>
    /// Identity: a pending invitation; nothing tenant-owned points at one. An accepted one points at the membership it
    /// created.
    /// </summary>
    private sealed class InvitationSample : IIsolationSample
    {
        public Type EntityType => typeof(Invitation);

        public Entity Add(DbContext context)
        {
            var invitation = Invitation.Create(
                "esther.nabirye@kmsa.example", "ESTHER.NABIRYE@KMSA.EXAMPLE", [InvitedRole.TenantWide(IdentitySamples.Admin)], SystemActor.Instance, IdentitySamples.Now).Value;
            context.Add(invitation);
            return invitation;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(TenantMembership))
            {
                return null;
            }

            var invitation = Invitation.Create(
                "daniel.kato@kmsa.example", "DANIEL.KATO@KMSA.EXAMPLE", [InvitedRole.TenantWide(IdentitySamples.Admin)], SystemActor.Instance, IdentitySamples.Now).Value;
            invitation.Accept(Guid.CreateVersion7(), principalId, IdentitySamples.Now).IsSuccess.ShouldBeTrue();
            return invitation;
        }
    }

    /// <summary>Identity: a role of a pending invitation, at a team (S08-T3b); it points at its invitation.</summary>
    private sealed class InvitationRoleSample : IIsolationSample
    {
        public Type EntityType => typeof(InvitationRole);

        public Entity Add(DbContext context)
        {
            var invitation = Invitation.Create(
                "joan.atim@kmsa.example", "JOAN.ATIM@KMSA.EXAMPLE",
                [new InvitedRole(IdentitySamples.TeamManager, AssignmentScope.Team, Guid.CreateVersion7())], SystemActor.Instance,
                IdentitySamples.Now).Value;
            context.Add(invitation);
            return invitation.Roles.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Invitation)
                ? InvitationRole.For(principalId, ordinal: 0, IdentitySamples.Admin.Code, AssignmentScope.Tenant, scopeId: null)
                : null;
    }

    /// <summary>Registry: a person; its aliases and status history point at it.</summary>
    private sealed class PersonSample : IIsolationSample
    {
        public Type EntityType => typeof(Person);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Brenda", "Akello");
            context.Add(person);
            return person;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    private sealed class PersonAliasSample : IIsolationSample
    {
        public Type EntityType => typeof(PersonAlias);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Peter", "Ochieng");
            context.Add(person);
            return person.AddAlias("Peter Okot", AliasKind.FormerName).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Person)
                ? new PersonAlias(principalId, "Pito", AliasKind.Nickname)
                : null;
    }

    /// <summary>Registry: the history row a new person gets.</summary>
    private sealed class PersonStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(PersonStatusChange);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Ivan", "Mukasa");
            context.Add(person);
            return person.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Person)
                ? new PersonStatusChange(principalId, PersonStatus.Active, PersonStatus.Archived, "Left the association", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Registry: an athlete profile points at its person.</summary>
    private sealed class AthleteProfileSample : IIsolationSample
    {
        public Type EntityType => typeof(AthleteProfile);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Denis", "Opoka");
            context.Add(person);
            return person.AddAthleteProfile("TESTBALL_FULL", RegistrySamples.Midfielder, SystemActor.Instance, RegistrySamples.Now).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Person)
                ? new AthleteProfile(principalId, "TESTBALL_FULL", RegistrySamples.Midfielder)
                : null;
    }

    /// <summary>Registry: the history row a new profile gets; it points at the person.</summary>
    private sealed class ProfileStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(ProfileStatusChange);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Shamim", "Nankya");
            context.Add(person);
            person.AddAthleteProfile("TESTBALL_FULL", RegistrySamples.Midfielder, SystemActor.Instance, RegistrySamples.Now).IsSuccess.ShouldBeTrue();
            return person.ProfileStatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Person)
                ? new ProfileStatusChange(
                    principalId, ProfileKind.Athlete, Guid.CreateVersion7(), ProfileStatus.Active, ProfileStatus.Retired, "Retired",
                    SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Registry: a staff profile points at its person.</summary>
    private sealed class StaffProfileSample : IIsolationSample
    {
        public Type EntityType => typeof(StaffProfile);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Denis", "Opoka");
            context.Add(person);
            return person.AddStaffProfile([RegistrySamples.Coach], SystemActor.Instance, RegistrySamples.Now).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Person)
                ? new StaffProfile(principalId, [RegistrySamples.Coach])
                : null;
    }

    /// <summary>Registry: a staff capability points at its staff profile.</summary>
    private sealed class StaffCapabilitySample : IIsolationSample
    {
        public Type EntityType => typeof(StaffCapability);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Moses", "Kato");
            context.Add(person);
            return person.AddStaffProfile([RegistrySamples.Coach], SystemActor.Instance, RegistrySamples.Now).Value.Capabilities.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(StaffProfile)
                ? new StaffCapability(principalId, RegistrySamples.Coach)
                : null;
    }

    /// <summary>Registry: an official profile points at its person.</summary>
    private sealed class OfficialProfileSample : IIsolationSample
    {
        public Type EntityType => typeof(OfficialProfile);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Denis", "Opoka");
            context.Add(person);
            return person.AddOfficialProfile([RegistrySamples.Referee], SystemActor.Instance, RegistrySamples.Now).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Person)
                ? new OfficialProfile(principalId, [RegistrySamples.Referee])
                : null;
    }

    /// <summary>Registry: an official capability points at its official profile.</summary>
    private sealed class OfficialCapabilitySample : IIsolationSample
    {
        public Type EntityType => typeof(OfficialCapability);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Moses", "Kato");
            context.Add(person);
            return person.AddOfficialProfile([RegistrySamples.Referee], SystemActor.Instance, RegistrySamples.Now).Value.Capabilities.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(OfficialProfile)
                ? new OfficialCapability(principalId, RegistrySamples.Referee)
                : null;
    }

    /// <summary>Registry: a guardian's consent points at its person, and at the consent it replaced.</summary>
    private sealed class GuardianConsentSample : IIsolationSample
    {
        public Type EntityType => typeof(GuardianConsent);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Brenda", "Akello");
            context.Add(person);
            return person.RecordConsent(RegistrySamples.MotherConsent, AgeStatus.Unknown, SystemActor.Instance, RegistrySamples.Now).Value;
        }

        // A key onto the replaced consent: the person is made up, as for a duplicate decision (the harness adds one row,
        // and each key is checked).
        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType == typeof(Person))
            {
                return new GuardianConsent(principalId, RegistrySamples.MotherConsent, null, null, SystemActor.Instance, RegistrySamples.Now);
            }

            return foreignKey.PrincipalEntityType.ClrType == typeof(GuardianConsent)
                ? new GuardianConsent(Guid.CreateVersion7(), RegistrySamples.MotherConsent, null, principalId, SystemActor.Instance, RegistrySamples.Now)
                : null;
        }
    }

    /// <summary>Registry: an identifier names its person by ID without a foreign key, so nothing tenant-owned is referenced.</summary>
    private sealed class ExternalIdentifierSample : IIsolationSample
    {
        public Type EntityType => typeof(ExternalIdentifier);

        public Entity Add(DbContext context)
        {
            var person = RegistrySamples.NewPerson("Mariam", "Nankya");
            var identifier = ExternalIdentifier.ForPerson(person.Id, "KMSA_REG_NO", "KM-2026-0147");
            context.AddRange(person, identifier);
            return identifier;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Registry: a decision about two people of the tenant; neither may be another tenant's.</summary>
    private sealed class DuplicateDecisionSample : IIsolationSample
    {
        public Type EntityType => typeof(DuplicateDecision);

        public Entity Add(DbContext context)
        {
            var peter = RegistrySamples.NewPerson("Peter", "Ochieng");
            var other = RegistrySamples.NewPerson("Peter", "Okot");
            var decision = DuplicateDecision.NotSame(peter.Id, other.Id, "Cousins at different clubs", SystemActor.Instance, RegistrySamples.Now);
            context.AddRange(peter, other, decision);
            return decision;
        }

        // The principal sits in the column of the key under test: the other ID is made to sort after or before it.
        // (That other person doesn't exist either; the harness can add one row only, and both keys are checked.)
        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Person))
            {
                return null;
            }

            var principalIsLow = foreignKey.Properties.Any(property => property.Name == nameof(DuplicateDecision.PersonLowId));
            var other = Convert.FromHexString(principalId.ToString("N"));
            other[0] = principalIsLow ? (byte)0xff : (byte)0x00;
            return DuplicateDecision.NotSame(
                principalId, new Guid(Convert.ToHexString(other)), "Cousins at different clubs", SystemActor.Instance, RegistrySamples.Now);
        }
    }

    /// <summary>Registry: a venue; its status history points at it.</summary>
    private sealed class VenueSample : IIsolationSample
    {
        public Type EntityType => typeof(Venue);

        public Entity Add(DbContext context)
        {
            var venue = RegistrySamples.NewVenue("Kiwatule Meadow Ground");
            context.Add(venue);
            return venue;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Registry: the history row a new venue gets.</summary>
    private sealed class VenueStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(VenueStatusChange);

        public Entity Add(DbContext context)
        {
            var venue = RegistrySamples.NewVenue("Bukoto Community Stadium");
            context.Add(venue);
            return venue.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Venue)
                ? new VenueStatusChange(principalId, VenueStatus.Active, VenueStatus.Closed, "Pitch resurfacing", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Registry: an alias of a venue; it points at its venue.</summary>
    private sealed class VenueAliasSample : IIsolationSample
    {
        public Type EntityType => typeof(VenueAlias);

        public Entity Add(DbContext context)
        {
            var venue = RegistrySamples.NewVenue("Nakawa Lakeside Field");
            context.Add(venue);
            return venue.AddAlias("Nakawa Grounds", AliasKind.FormerName).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Venue)
                ? new VenueAlias(principalId, "The Lakeside", AliasKind.Nickname)
                : null;
    }

    /// <summary>Registry: an organisation; it points at its primary venue, and its status history points at it.</summary>
    private sealed class OrganisationSample : IIsolationSample
    {
        public Type EntityType => typeof(Organisation);

        public Entity Add(DbContext context)
        {
            var organisation = RegistrySamples.NewOrganisation("Ntinda Swifts SC");
            context.Add(organisation);
            return organisation;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Venue)
                ? RegistrySamples.NewOrganisation("Kiwatule Athletic Club", primaryVenueId: principalId)
                : null;
    }

    /// <summary>Registry: the history row a new organisation gets.</summary>
    private sealed class OrganisationStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(OrganisationStatusChange);

        public Entity Add(DbContext context)
        {
            var organisation = RegistrySamples.NewOrganisation("Bunga Lakeside Sports Club");
            context.Add(organisation);
            return organisation.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Organisation)
                ? new OrganisationStatusChange(
                    principalId, OrganisationStatus.Active, OrganisationStatus.Suspended, "Unpaid league fees", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Registry: a club's link to the association it belongs to (S07 D5).</summary>
    private sealed class OrganisationParentLinkSample : IIsolationSample
    {
        public Type EntityType => typeof(OrganisationParentLink);

        public Entity Add(DbContext context)
        {
            var association = RegistrySamples.NewOrganisation("Kampala Metro Sports Association");
            var club = RegistrySamples.NewOrganisation("Bunga Lakeside Sports Club");
            var link = new OrganisationParentLink(
                club.Id, association.Id, new DateOnly(2026, 10, 1), "Affiliated this season", SystemActor.Instance, RegistrySamples.Now);
            context.AddRange(association, club, link);
            return link;
        }

        // Both ends are organisations. The sample can add only the link, so the end not under test is a new ID that names
        // no organisation; the end under test points at tenant A's row.
        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType != typeof(Organisation)
                ? null
                : foreignKey.Properties.Any(property => property.Name == nameof(OrganisationParentLink.ParentId))
                    ? new OrganisationParentLink(
                        Guid.CreateVersion7(), principalId, new DateOnly(2026, 10, 1), "Affiliated this season", SystemActor.Instance, RegistrySamples.Now)
                    : new OrganisationParentLink(
                        principalId, Guid.CreateVersion7(), new DateOnly(2026, 10, 1), "Affiliated this season", SystemActor.Instance, RegistrySamples.Now);
    }

    /// <summary>Registry: an alias of an organisation; it points at its organisation.</summary>
    private sealed class OrganisationAliasSample : IIsolationSample
    {
        public Type EntityType => typeof(OrganisationAlias);

        public Entity Add(DbContext context)
        {
            var organisation = RegistrySamples.NewOrganisation("Kisaasi Kestrels SC");
            context.Add(organisation);
            return organisation.AddAlias("Kisaasi Kestrels Sports Club", AliasKind.FormerName).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Organisation)
                ? new OrganisationAlias(principalId, "The Kestrels", AliasKind.Nickname)
                : null;
    }

    /// <summary>Registry: a team; it points at its organisation and its home venue, and its status history points at it.</summary>
    private sealed class TeamSample : IIsolationSample
    {
        public Type EntityType => typeof(Team);

        public Entity Add(DbContext context)
        {
            var team = RegistrySamples.NewTeam("Ntinda Swifts FC");
            context.Add(team);
            return team;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Organisation)
                ? RegistrySamples.NewTeam("Kiwatule Athletic FC", organisationId: principalId)
                : foreignKey.PrincipalEntityType.ClrType == typeof(Venue)
                    ? RegistrySamples.NewTeam("Kisaasi Kestrels FC", homeVenueId: principalId)
                    : null;
    }

    /// <summary>Registry: the history row a new team gets.</summary>
    private sealed class TeamStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(TeamStatusChange);

        public Entity Add(DbContext context)
        {
            var team = RegistrySamples.NewTeam("Seeta Sparrows FC");
            context.Add(team);
            return team.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Team)
                ? new TeamStatusChange(principalId, TeamStatus.Active, TeamStatus.Disbanded, "Folded into the first team", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Registry: a former name a rename leaves; it points at its team.</summary>
    private sealed class TeamAliasSample : IIsolationSample
    {
        public Type EntityType => typeof(TeamAlias);

        public Entity Add(DbContext context)
        {
            var team = RegistrySamples.NewTeam("Bunga Lakeside FC");
            context.Add(team);
            team.Rename("Bunga Breakers FC", null, null, team.NameSince.AddDays(1), team.NameSince.AddDays(1)).IsSuccess.ShouldBeTrue();
            return team.Aliases.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Team)
                ? TeamAlias.Other(principalId, "The Breakers", AliasKind.Nickname)
                : null;
    }

    /// <summary>Team Operations: a player membership; its team and person are Registry's IDs (no foreign key).</summary>
    private sealed class PlayerMembershipSample : IIsolationSample
    {
        public Type EntityType => typeof(PlayerMembership);

        public Entity Add(DbContext context)
        {
            var membership = TeamOperationsSamples.NewMembership();
            context.Add(membership);
            return membership;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Team Operations: the history row a new membership gets; it points at its membership.</summary>
    private sealed class PlayerMembershipStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(PlayerMembershipStatusChange);

        public Entity Add(DbContext context)
        {
            var membership = TeamOperationsSamples.NewMembership();
            context.Add(membership);
            return membership.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(PlayerMembership)
                ? new PlayerMembershipStatusChange(
                    principalId, PlayerMembershipStatus.Active, PlayerMembershipStatus.Suspended, "Registration fee unpaid", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Team Operations: a staff assignment; its team and person are Registry's IDs (no foreign key).</summary>
    private sealed class StaffAssignmentSample : IIsolationSample
    {
        public Type EntityType => typeof(StaffAssignment);

        public Entity Add(DbContext context)
        {
            var assignment = TeamOperationsSamples.NewAssignment();
            context.Add(assignment);
            return assignment;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Team Operations: the history row a new assignment gets; it points at its assignment.</summary>
    private sealed class StaffAssignmentStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(StaffAssignmentStatusChange);

        public Entity Add(DbContext context)
        {
            var assignment = TeamOperationsSamples.NewAssignment();
            context.Add(assignment);
            return assignment.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(StaffAssignment)
                ? new StaffAssignmentStatusChange(
                    principalId, StaffAssignmentStatus.Active, StaffAssignmentStatus.Suspended, "Coaching licence lapsed", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Team Operations: the tenant's team rules (one row per tenant).</summary>
    private sealed class TeamPolicySample : IIsolationSample
    {
        public Type EntityType => typeof(TeamPolicy);

        public Entity Add(DbContext context)
        {
            var policy = TeamPolicy.Create(MembershipConcurrency.Any, ShirtNumberClash.Warn);
            context.Add(policy);
            return policy;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Competitions: a competition; its governing organisation is a Registry ID (no foreign key).</summary>
    private sealed class CompetitionSample : IIsolationSample
    {
        public Type EntityType => typeof(Competition);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Football League");
            context.Add(competition);
            return competition;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Competitions: the history row a new competition gets; it points at its competition.</summary>
    private sealed class CompetitionStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(CompetitionStatusChange);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Under-17 Cup");
            context.Add(competition);
            return competition.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Competition)
                ? new CompetitionStatusChange(
                    principalId, CompetitionStatus.Active, CompetitionStatus.Inactive, "No season this year", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Competitions: an edition; it points at its competition.</summary>
    private sealed class EditionSample : IIsolationSample
    {
        public Type EntityType => typeof(Edition);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Football League");
            context.Add(competition);
            var edition = CompetitionsSamples.NewEdition(competition.Id, "2027");
            context.Add(edition);
            return edition;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType == typeof(Competition))
            {
                return CompetitionsSamples.NewEdition(principalId, "2028");
            }

            if (foreignKey.PrincipalEntityType.ClrType != typeof(Draw))
            {
                return null;
            }

            // An edition's current draw (S09-T5a) is set only through UseDraw with the draw itself: point a new edition at
            // the other tenant's draw by its ID.
            var edition = CompetitionsSamples.NewEdition(Guid.CreateVersion7(), "2029");
            typeof(Edition).GetProperty(nameof(Edition.StructureStatus))!.SetValue(edition, StructureStatus.Draft);
            typeof(Edition).GetProperty(nameof(Edition.CurrentDrawId))!.SetValue(edition, principalId);
            return edition;
        }
    }

    /// <summary>Competitions: the history row a new edition gets; it points at its edition.</summary>
    private sealed class EditionStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(EditionStatusChange);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Under-17 Cup");
            context.Add(competition);
            var edition = CompetitionsSamples.NewEdition(competition.Id, "2027");
            context.Add(edition);
            return edition.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Edition)
                ? new EditionStatusChange(
                    principalId, EditionStatus.Draft, EditionStatus.Cancelled, "Not held this year", SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Competitions: version 1 of a cancelled draft's rules (frozen as it left DRAFT); it points at its edition.</summary>
    private sealed class EditionRulesVersionSample : IIsolationSample
    {
        public Type EntityType => typeof(EditionRulesVersion);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Women's League");
            context.Add(competition);
            var edition = CompetitionsSamples.NewEdition(competition.Id, "2027");
            edition.Cancel("Not held this year", SystemActor.Instance, RegistrySamples.Now);
            context.Add(edition);
            return edition.RulesVersions.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Edition)
                ? new EditionRulesVersion(
                    principalId, 1, CompetitionsSamples.NewEdition(Guid.CreateVersion7(), "2027").Rules, null, SystemActor.Instance,
                    RegistrySamples.Now)
                : null;
    }

    /// <summary>Competitions: a team entered directly in a draft edition; it points at its edition (S09-T3a).</summary>
    private sealed class RegistrationSample : IIsolationSample
    {
        public Type EntityType => typeof(Registration);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Football League");
            context.Add(competition);
            var edition = CompetitionsSamples.NewEdition(competition.Id, "2027");
            context.Add(edition);
            var registration = CompetitionsSamples.Enter(edition);
            context.Add(registration);
            return registration;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Edition)
                ? Registration.Apply(principalId, Guid.CreateVersion7(), null, SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Competitions: the first row of a direct entry's history; it points at its registration (S09-T3a).</summary>
    private sealed class RegistrationStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(RegistrationStatusChange);

        public Entity Add(DbContext context)
        {
            var competition = CompetitionsSamples.NewCompetition("Metro Rugby League");
            context.Add(competition);
            var edition = CompetitionsSamples.NewEdition(competition.Id, "2027");
            context.Add(edition);
            var registration = CompetitionsSamples.Enter(edition);
            context.Add(registration);
            return registration.StatusHistory.Single();
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Registration)
                ? new RegistrationStatusChange(
                    principalId, RegistrationStatus.Approved, RegistrationStatus.Withdrawn, null, SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>
    /// Competitions: a roster of a registration (S09-T4a). An application in draft, so the sample's roster is the only one
    /// (an approval would make one too).
    /// </summary>
    private sealed class RosterSample : IIsolationSample
    {
        public Type EntityType => typeof(Roster);

        public Entity Add(DbContext context) => CompetitionsSamples.AddRoster(context, "Metro Football League");

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            var type = foreignKey.PrincipalEntityType.ClrType;
            if (type == typeof(Registration))
            {
                return Roster.Create(principalId, Guid.CreateVersion7(), Guid.CreateVersion7(), SystemActor.Instance, RegistrySamples.Now);
            }

            return type == typeof(Edition)
                ? Roster.Create(Guid.CreateVersion7(), principalId, Guid.CreateVersion7(), SystemActor.Instance, RegistrySamples.Now)
                : null;
        }
    }

    /// <summary>Competitions: a person on a roster; it points at its roster (S09-T4a).</summary>
    private sealed class RosterEntrySample : IIsolationSample
    {
        public Type EntityType => typeof(RosterEntry);

        public Entity Add(DbContext context)
        {
            var roster = CompetitionsSamples.AddRoster(context, "Metro Rugby League");
            return roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "9", "CF", 30, new DateOnly(2027, 2, 6)).Value;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Roster)
                ? new RosterEntry(principalId, Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, new DateOnly(2027, 2, 6))
                : null;
    }

    /// <summary>Competitions: the first row of a roster's history; it points at its roster (S09-T4a).</summary>
    private sealed class RosterStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(RosterStatusChange);

        public Entity Add(DbContext context) => CompetitionsSamples.AddRoster(context, "Metro Netball League").StatusHistory.Single();

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Roster)
                ? new RosterStatusChange(principalId, RosterStatus.Draft, RosterStatus.Submitted, null, SystemActor.Instance, RegistrySamples.Now)
                : null;
    }

    /// <summary>Competitions: an evaluation of a roster entry; it points at the entry (S09-T4b1).</summary>
    private sealed class EligibilityEvaluationSample : IIsolationSample
    {
        public Type EntityType => typeof(EligibilityEvaluation);

        public Entity Add(DbContext context)
        {
            var roster = CompetitionsSamples.AddRoster(context, "Metro Volleyball League");
            var entry = roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "4", null, 30, new DateOnly(2027, 2, 6)).Value;
            var evaluation = New(entry.Id);
            context.Add(evaluation);
            return evaluation;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(RosterEntry) ? New(principalId) : null;

        private static EligibilityEvaluation New(Guid entryId) => new(
            entryId,
            new EligibilityOutcome(EligibilityResult.Conditional, [EligibilityReason.ConsentMissing]),
            ConsentRequirement.Recommended,
            1,
            new DateOnly(2027, 2, 6),
            RegistrySamples.Now);
    }

    /// <summary>Competitions: an override of an entry's evaluation; it points at the entry and the evaluation (S09-T4b2).</summary>
    private sealed class EligibilityOverrideSample : IIsolationSample
    {
        public Type EntityType => typeof(EligibilityOverride);

        public Entity Add(DbContext context)
        {
            var roster = CompetitionsSamples.AddRoster(context, "Metro Netball League");
            var entry = roster.AddEntry(Guid.CreateVersion7(), Guid.CreateVersion7(), "7", null, 30, new DateOnly(2027, 2, 6)).Value;
            var evaluation = Evaluation(entry.Id);
            var eligibilityOverride = New(evaluation);
            context.AddRange(evaluation, eligibilityOverride);
            return eligibilityOverride;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType == typeof(RosterEntry))
            {
                return New(Evaluation(principalId));
            }

            if (foreignKey.PrincipalEntityType.ClrType != typeof(EligibilityEvaluation))
            {
                return null;
            }

            // The constructor takes the evaluation itself; point the override at the other tenant's one by its ID.
            var eligibilityOverride = New(Evaluation(Guid.CreateVersion7()));
            typeof(EligibilityOverride).GetProperty(nameof(EligibilityOverride.EvaluationId))!.SetValue(eligibilityOverride, principalId);
            return eligibilityOverride;
        }

        private static EligibilityEvaluation Evaluation(Guid entryId) => new(
            entryId,
            new EligibilityOutcome(EligibilityResult.Ineligible, [EligibilityReason.AgeOutOfRange]),
            ConsentRequirement.Recommended,
            1,
            new DateOnly(2027, 2, 6),
            RegistrySamples.Now);

        private static EligibilityOverride New(EligibilityEvaluation evaluation) =>
            new(evaluation, "Over-age player allowed by the league board", null, Guid.CreateVersion7(), RegistrySamples.Now);
    }

    /// <summary>Competitions: a draw of a draft edition; it points at its edition (S09-T5a).</summary>
    private sealed class DrawSample : IIsolationSample
    {
        public Type EntityType => typeof(Draw);

        public Entity Add(DbContext context) => CompetitionsSamples.AddDraw(context, "Metro Football League");

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Edition) ? CompetitionsSamples.NewDraw(principalId) : null;
    }

    /// <summary>Competitions: a row of an edition's structure history; it points at its edition and its draw (S09-T5b).</summary>
    private sealed class StructureStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(StructureStatusChange);

        // Added on its own, not through the edition: the edition and its current draw can't be inserted in one save.
        public Entity Add(DbContext context)
        {
            var draw = CompetitionsSamples.AddDraw(context, "Metro Netball League");
            var change = New(draw.EditionId, draw.Id);
            context.Add(change);
            return change;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType == typeof(Edition))
            {
                return New(principalId, Guid.CreateVersion7());
            }

            return foreignKey.PrincipalEntityType.ClrType == typeof(Draw) ? New(Guid.CreateVersion7(), principalId) : null;
        }

        private static StructureStatusChange New(Guid editionId, Guid drawId) =>
            new(editionId, drawId, StructureStatus.None, StructureStatus.Draft, null, SystemActor.Instance, RegistrySamples.Now);
    }

    /// <summary>Competitions: a draw's stage; it points at its draw (S09-T5a).</summary>
    private sealed class StageSample : IIsolationSample
    {
        public Type EntityType => typeof(Stage);

        public Entity Add(DbContext context) => CompetitionsSamples.AddDraw(context, "Metro Under-17 Cup").Stages.Single();

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Draw))
            {
                return null;
            }

            // A stage is made with its draw; point one at the other tenant's draw by its ID.
            var stage = CompetitionsSamples.NewDraw(Guid.CreateVersion7()).Stages.Single();
            typeof(Stage).GetProperty(nameof(Stage.DrawId))!.SetValue(stage, principalId);
            return stage;
        }
    }

    /// <summary>Competitions: a stage's round; it points at its stage (S09-T5a).</summary>
    private sealed class RoundSample : IIsolationSample
    {
        public Type EntityType => typeof(Round);

        public Entity Add(DbContext context) => CompetitionsSamples.AddDraw(context, "Metro Women's League").Stages.Single().Rounds.Single();

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Stage))
            {
                return null;
            }

            var round = CompetitionsSamples.NewDraw(Guid.CreateVersion7()).Stages.Single().Rounds.Single();
            typeof(Round).GetProperty(nameof(Round.StageId))!.SetValue(round, principalId);
            return round;
        }
    }

    /// <summary>Competitions: a round's pairing; it points at its round (S09-T5a).</summary>
    private sealed class PairingSample : IIsolationSample
    {
        public Type EntityType => typeof(Pairing);

        public Entity Add(DbContext context) =>
            CompetitionsSamples.AddDraw(context, "Metro Rugby League").Stages.Single().Rounds.Single().Pairings.Single();

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            var pairing = CompetitionsSamples.NewDraw(Guid.CreateVersion7()).Stages.Single().Rounds.Single().Pairings.Single();
            if (foreignKey.PrincipalEntityType.ClrType == typeof(Round))
            {
                typeof(Pairing).GetProperty(nameof(Pairing.RoundId))!.SetValue(pairing, principalId);
                return pairing;
            }

            if (foreignKey.PrincipalEntityType.ClrType != typeof(Registration))
            {
                return null;
            }

            // Home or away: the key's own column takes the other tenant's registration.
            var side = foreignKey.Properties.Single(p => p.Name != nameof(Pairing.TenantId)).Name;
            typeof(Pairing).GetProperty(side)!.SetValue(pairing, principalId);
            return pairing;
        }
    }

    /// <summary>Match Operations: a draft contest; what it belongs to is in other modules (no foreign keys, S10-T1b1).</summary>
    private sealed class ContestSample : IIsolationSample
    {
        public Type EntityType => typeof(Contest);

        public Entity Add(DbContext context)
        {
            var contest = New();
            context.Add(contest);
            return contest;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;

        public static Contest New()
        {
            static PlannedSide Entrant() => new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null);
            return Contest.Generate(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "FOOTBALL_11",
                Guid.CreateVersion7(),
                new PlannedContest(
                    Guid.CreateVersion7(), 1, "MAIN", Guid.CreateVersion7(), 1, "ROUND_1", Guid.CreateVersion7(), "ROUND_1_1", 1, Entrant(), Entrant()));
        }
    }

    /// <summary>Match Operations: a contest's side; it points at its contest (S10-T1b1).</summary>
    private sealed class ContestParticipantSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestParticipant);

        public Entity Add(DbContext context)
        {
            var contest = ContestSample.New();
            context.Add(contest);
            return contest.Participants[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Contest))
            {
                return null;
            }

            // A side is made with its contest; point one at the other tenant's contest by its ID.
            var participant = ContestSample.New().Participants[0];
            typeof(ContestParticipant).GetProperty(nameof(ContestParticipant.ContestId))!.SetValue(participant, principalId);
            return participant;
        }
    }

    /// <summary>Match Operations: the first version of a published contest's schedule; it points at its contest (S10-T3a1).</summary>
    private sealed class ContestScheduleVersionSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestScheduleVersion);

        public Entity Add(DbContext context)
        {
            var contest = Published();
            context.Add(contest);
            return contest.ScheduleVersions[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Contest))
            {
                return null;
            }

            var version = Published().ScheduleVersions[0];
            typeof(ContestScheduleVersion).GetProperty(nameof(ContestScheduleVersion.ContestId))!.SetValue(version, principalId);
            return version;
        }

        public static Contest Published()
        {
            var contest = ContestSample.New();
            contest.ScheduleDraft(ContestSchedule.At(new DateOnly(2027, 2, 6), new TimeOnly(14, 0), "Africa/Kampala", TimeSpan.FromMinutes(105)), null);
            contest.Publish(SystemActor.Instance, RegistrySamples.Now);
            return contest;
        }
    }

    /// <summary>Match Operations: a postponement of a published contest; it points at its contest (S10-T3b1).</summary>
    private sealed class ContestStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestStatusChange);

        public Entity Add(DbContext context)
        {
            var contest = Postponed();
            context.Add(contest);
            return contest.StatusChanges[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Contest))
            {
                return null;
            }

            var change = Postponed().StatusChanges[0];
            typeof(ContestStatusChange).GetProperty(nameof(ContestStatusChange.ContestId))!.SetValue(change, principalId);
            return change;
        }

        private static Contest Postponed()
        {
            var contest = ContestScheduleVersionSample.Published();
            contest.Postpone("The ground is flooded", null, SystemActor.Instance, RegistrySamples.Now);
            return contest;
        }
    }

    /// <summary>Match Operations: an official of a published contest; it points at its contest, and its person is Registry's (S11-T3a).</summary>
    private sealed class ContestOfficialSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestOfficial);

        public Entity Add(DbContext context)
        {
            var contest = ContestScheduleVersionSample.Published();
            var official = At(contest.Id);
            context.AddRange(contest, official);
            return official;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) =>
            foreignKey.PrincipalEntityType.ClrType == typeof(Contest) ? At(principalId) : null;

        private static ContestOfficial At(Guid contestId) => ContestOfficial.Assign(
            contestId, Guid.CreateVersion7(), "REFEREE", "Class 1", new DateOnly(2027, 6, 30), SystemActor.Instance, RegistrySamples.Now);
    }

    /// <summary>Match Operations: the home side's lineup for a published contest; it points at its contest (S11-T4a1).</summary>
    private sealed class ContestLineupSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestLineup);

        public Entity Add(DbContext context)
        {
            var (contest, lineup) = New();
            context.AddRange(contest, lineup);
            return lineup;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Contest))
            {
                return null;
            }

            var lineup = New().Lineup;
            typeof(ContestLineup).GetProperty(nameof(ContestLineup.ContestId))!.SetValue(lineup, principalId);
            return lineup;
        }

        /// <summary>With one player and one staff member.</summary>
        public static (Contest Contest, ContestLineup Lineup) New()
        {
            var contest = ContestScheduleVersionSample.Published();
            var lineup = ContestLineup.Create(contest.Participants[0]);
            lineup.Replace(new LineupSelection(
                [new SelectedPlayer(Guid.CreateVersion7(), Guid.CreateVersion7(), "1", "GK", ["CAPTAIN"])],
                [],
                [new SelectedStaff(Guid.CreateVersion7(), "HEAD_COACH")]));
            return (contest, lineup);
        }

        public static (Contest Contest, ContestLineup Lineup) Submitted()
        {
            var (contest, lineup) = New();
            lineup.Submit(
                lineup.Players.ToDictionary(p => p.PersonId, p => p.RosterEntryId), requiresApproval: true, rulesVersion: 1, isShort: false,
                SystemActor.Instance, RegistrySamples.Now);
            return (contest, lineup);
        }
    }

    /// <summary>Match Operations: a player of a lineup; it points at its lineup (S11-T4a1).</summary>
    private sealed class ContestLineupPlayerSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestLineupPlayer);

        public Entity Add(DbContext context)
        {
            var (contest, lineup) = ContestLineupSample.New();
            context.AddRange(contest, lineup);
            return lineup.Players[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(ContestLineup))
            {
                return null;
            }

            var player = ContestLineupSample.New().Lineup.Players[0];
            typeof(ContestLineupPlayer).GetProperty(nameof(ContestLineupPlayer.LineupId))!.SetValue(player, principalId);
            return player;
        }
    }

    /// <summary>Match Operations: a staff member of a lineup; it points at its lineup (S11-T4a1).</summary>
    private sealed class ContestLineupStaffSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestLineupStaff);

        public Entity Add(DbContext context)
        {
            var (contest, lineup) = ContestLineupSample.New();
            context.AddRange(contest, lineup);
            return lineup.Staff[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(ContestLineup))
            {
                return null;
            }

            var member = ContestLineupSample.New().Lineup.Staff[0];
            typeof(ContestLineupStaff).GetProperty(nameof(ContestLineupStaff.LineupId))!.SetValue(member, principalId);
            return member;
        }
    }

    /// <summary>Match Operations: a submitted selection; it points at its lineup (S11-T4b1).</summary>
    private sealed class ContestLineupRevisionSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestLineupRevision);

        public Entity Add(DbContext context)
        {
            var (contest, lineup) = ContestLineupSample.Submitted();
            context.AddRange(contest, lineup);
            return lineup.Revisions[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(ContestLineup))
            {
                return null;
            }

            var row = ContestLineupSample.Submitted().Lineup.Revisions[0];
            typeof(ContestLineupRevision).GetProperty(nameof(ContestLineupRevision.LineupId))!.SetValue(row, principalId);
            return row;
        }
    }

    /// <summary>Match Operations: a lineup's submission; it points at its lineup (S11-T4b1).</summary>
    private sealed class ContestLineupStatusChangeSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestLineupStatusChange);

        public Entity Add(DbContext context)
        {
            var (contest, lineup) = ContestLineupSample.Submitted();
            context.AddRange(contest, lineup);
            return lineup.StatusChanges[0];
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(ContestLineup))
            {
                return null;
            }

            var row = ContestLineupSample.Submitted().Lineup.StatusChanges[0];
            typeof(ContestLineupStatusChange).GetProperty(nameof(ContestLineupStatusChange.LineupId))!.SetValue(row, principalId);
            return row;
        }
    }

    /// <summary>Match Operations: a check a contest may start without; it points at its contest (S11-T5a).</summary>
    private sealed class ContestReadinessOverrideSample : IIsolationSample
    {
        public Type EntityType => typeof(ContestReadinessOverride);

        public Entity Add(DbContext context)
        {
            var contest = ContestScheduleVersionSample.Published();
            var given = New(contest);
            context.AddRange(contest, given);
            return given;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId)
        {
            if (foreignKey.PrincipalEntityType.ClrType != typeof(Contest))
            {
                return null;
            }

            var row = New(ContestScheduleVersionSample.Published());
            typeof(ContestReadinessOverride).GetProperty(nameof(ContestReadinessOverride.ContestId))!.SetValue(row, principalId);
            return row;
        }

        private static ContestReadinessOverride New(Contest contest) => ContestReadinessOverride.Create(
            contest, ContestCheck.VenueSet, "The council confirms the ground on the day", SystemActor.Instance, RegistrySamples.Now);
    }

    /// <summary>Match Operations: the tenant's fixture rules (one row per tenant, S10-T2b1).</summary>
    private sealed class FixturePolicySample : IIsolationSample
    {
        public Type EntityType => typeof(FixturePolicy);

        public Entity Add(DbContext context)
        {
            var policy = FixturePolicy.Create(FixtureRules.Default with { EntrantGapMinutes = 120 });
            context.Add(policy);
            return policy;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    /// <summary>Match Operations: a run of the fixture generation; its edition and draw are Competitions' (S10-T1b1).</summary>
    private sealed class FixtureGenerationRunSample : IIsolationSample
    {
        public Type EntityType => typeof(FixtureGenerationRun);

        public Entity Add(DbContext context)
        {
            var hash = "sha256:" + new string('d', 64);
            var run = new FixtureGenerationRun(
                Guid.CreateVersion7(), Guid.CreateVersion7(), hash, 1, 30, 0, hash, SystemActor.Instance, RegistrySamples.Now);
            context.Add(run);
            return run;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }

    private static class CompetitionsSamples
    {
        /// <summary>
        /// A competition, its draft edition, two entrants and a draw of them, added to <paramref name="context"/>. The draw isn't made the
        /// edition's structure: a new edition and its current draw point at each other and can't be inserted in one save
        /// (a draw always runs on an edition already saved); <see cref="EditionSample"/> covers that key.
        /// </summary>
        public static Draw AddDraw(DbContext context, string competitionName)
        {
            var competition = NewCompetition(competitionName);
            context.Add(competition);
            var edition = NewEdition(competition.Id, "2027");
            context.Add(edition);
            var (home, away) = (Enter(edition), Enter(edition));
            context.AddRange(home, away);
            var draw = NewDraw(edition.Id, home.Id, away.Id);
            context.Add(draw);
            return draw;
        }

        /// <summary>
        /// A two-entrant single-contest draw of <paramref name="editionId"/>: one stage, one round, one pairing (new
        /// registration IDs unless given).
        /// </summary>
        public static Draw NewDraw(Guid editionId, Guid? homeId = null, Guid? awayId = null)
        {
            string home = (homeId ?? Guid.CreateVersion7()).ToString(), away = (awayId ?? Guid.CreateVersion7()).ToString();
            var generated = new GeneratedFormat(
                "SINGLE_CONTEST",
                1,
                new Dictionary<string, ParameterValue>(),
                0,
                [home, away],
                [new GeneratedStage("MAIN", StageType.Single, [
                    new GeneratedRound(1, "ROUND_1", null, [new GeneratedPairing("ROUND_1_1", PairingSide.Entrant(home), PairingSide.Entrant(away))]),
                ])],
                "sha256:" + new string('c', 64));
            return Draw.Record(
                editionId,
                DrawKind.Run,
                new DrawRules("FOOTBALL_LEAGUE", 2, new Dictionary<string, ParameterValue>()),
                generated,
                null,
                Guid.CreateVersion7(),
                RegistrySamples.Now);
        }

        /// <summary>A competition, its edition, a team's application in draft and a roster of it, added to <paramref name="context"/>.</summary>
        public static Roster AddRoster(DbContext context, string competitionName)
        {
            var competition = NewCompetition(competitionName);
            context.Add(competition);
            var edition = NewEdition(competition.Id, "2027");
            context.Add(edition);
            var registration = Registration.Apply(edition.Id, Guid.CreateVersion7(), null, SystemActor.Instance, RegistrySamples.Now);
            context.Add(registration);
            var roster = Roster.Create(registration.Id, edition.Id, registration.TeamId, SystemActor.Instance, RegistrySamples.Now);
            context.Add(roster);
            return roster;
        }

        public static Registration Enter(Edition edition) =>
            Registration.Enter(edition, Guid.CreateVersion7(), null, SystemActor.Instance, RegistrySamples.Now).Value;

        public static Edition NewEdition(Guid competitionId, string label) => Edition.Create(
            competitionId,
            new EditionDetails(label, new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, EditionEntryMode.Direct),
            new EditionRules(
                "FOOTBALL_LEAGUE", 2, "ROUND_ROBIN", 1, "{}", "{}", """{"format":{}}""",
                "sha256:" + new string('a', 64)),
            Edition.ProposeSlug(label),
            SystemActor.Instance,
            RegistrySamples.Now);

        public static Competition NewCompetition(string name) => Competition.Create(
            "TESTBALL_FULL",
            new CompetitionDetails(name, null, null, null),
            Competition.ProposeSlug(name),
            SystemActor.Instance,
            RegistrySamples.Now);
    }

    private static class TeamOperationsSamples
    {
        public static PlayerMembership NewMembership() => PlayerMembership.Start(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "TESTBALL_FULL",
            new DateOnly(2026, 1, 10),
            new PlayerMembershipDetails("TESTBALL_FORWARD", "9", IsLoan: false),
            MembershipSource.Manual,
            SystemActor.Instance,
            RegistrySamples.Now);

        public static StaffAssignment NewAssignment() => StaffAssignment.Start(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "TESTBALL_FULL",
            "TESTBALL_COACH",
            new DateOnly(2026, 1, 10),
            MembershipSource.Manual,
            SystemActor.Instance,
            RegistrySamples.Now);
    }

    private static class RegistrySamples
    {
        public static Team NewTeam(string name, Guid? organisationId = null, Guid? homeVenueId = null)
        {
            var category = new TeamCategory(GenderCategory.Men, AgeGroup.Senior, TeamLevel.First);
            return Team.Create(
                "TESTBALL_FULL",
                new TeamDetails(name, null, category, organisationId, null, null, null, null, null, homeVenueId, null),
                new DateOnly(2020, 1, 1),
                Team.ProposeSlug(name, category),
                TeamSource.Manual,
                SystemActor.Instance,
                Now);
        }

        public static Organisation NewOrganisation(string name, Guid? primaryVenueId = null) =>
            Organisation.Create(
                new OrganisationDetails(OrganisationType.Club, name, null, null, "UG", "Kampala", null, null, null, null, null, primaryVenueId),
                Slugs.Propose("organisation", name),
                OrganisationSource.Manual,
                SystemActor.Instance,
                Now);

        public static Venue NewVenue(string name) =>
            Venue.Create(
                new VenueDetails(name, null, VenueType.SportsGround, null, "Kampala", null, "UG", null, "Africa/Kampala", null, [], []),
                Slugs.Propose("venue", name),
                VenueSource.Manual,
                SystemActor.Instance,
                Now);

        public static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);

        public static Person NewPerson(string firstName, string lastName) =>
            Person.Create(new PersonBiodata(firstName, lastName), PersonSource.Manual, SystemActor.Instance, Now);

        public static AthleteProfileDetails Midfielder { get; } = new("TB_MID", [], DominantSide.Left, null);

        public static StaffCapabilityDetails Coach { get; } = new("TESTBALL_FULL", "TB_COACH", null);

        public static GuardianConsentDetails MotherConsent { get; } =
            new("Grace Akello", GuardianRelationship.Mother, "+256 772 410 233", [ConsentScope.DataProcessing], new DateOnly(2026, 11, 2));

        public static OfficialCapabilityDetails Referee { get; } = new("TESTBALL_FULL", "TB_REFEREE", "Class 1", "UG-REF-0147", new DateOnly(2027, 6, 30));
    }

    private static class IdentitySamples
    {
        public static readonly DateTimeOffset Now = new(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);

        public static RoleDefinition Admin { get; } = IdentityRoles.All.Single(role => role.Code == IdentityRoles.TenantAdmin);

        public static RoleDefinition TeamManager { get; } = IdentityRoles.All.Single(role => role.Code == IdentityRoles.TeamManager);

        public static TenantMembership AddMember(DbContext context, string email)
        {
            var user = User.Create(email, emailConfirmed: true);
            var membership = TenantMembership.Join(user.Id, invitedBy: null, Now);
            context.AddRange(user, membership);
            return membership;
        }
    }

    /// <summary>Platform: an uploaded photo's row (its files aren't needed to prove isolation).</summary>
    private sealed class MediaAssetSample : IIsolationSample
    {
        public Type EntityType => typeof(MediaAsset);

        public Entity Add(DbContext context)
        {
            var id = MediaAsset.NewAssetId();
            var asset = MediaAsset.Create(
                id, MediaPurpose.PersonPhoto, MediaVisibility.Private, "image/webp", $"isolation/{id:N}",
                [new MediaAssetFile(MediaVariant.Thumbnail, $"isolation/{id:N}/thumbnail.webp", "image/webp", 160, 120, 4_096)],
                SystemActor.Instance, RegistrySamples.Now);
            context.Add(asset);
            return asset;
        }

        public Entity? Referencing(IForeignKey foreignKey, Guid principalId) => null;
    }
}
