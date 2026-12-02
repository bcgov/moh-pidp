namespace Pidp.Features.Parties;

using Mapster;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using System.Security.Claims;
using System.Text.Json.Serialization;

using Pidp.Data;
using Pidp.Extensions;
using Pidp.Features.AccessRequests;
using static Pidp.Features.Parties.ProfileStatus.Model;
using Pidp.Infrastructure;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Models;
using Pidp.Models.Lookups;

public partial class ProfileStatus
{
    public class Query : IQuery<Model>
    {
        public int Id { get; set; }
        [JsonIgnore]
        public ClaimsPrincipal? User { get; set; }

        public Query WithUser(ClaimsPrincipal user)
        {
            this.User = user;
            return this;
        }
    }

    public partial class Model
    {
        [JsonConverter(typeof(PolymorphicDictionarySerializer<string, ProfileSection>))]
        public Dictionary<string, ProfileSection> Status { get; set; } = [];
        public HashSet<Alert> Alerts => new(this.Status.SelectMany(x => x.Value.Alerts));
    }

    public class QueryValidator : AbstractValidator<Query>
    {
        public QueryValidator() => this.RuleFor(x => x.Id).GreaterThan(0);
    }

    public class QueryHandler(
        IClock clock,
        IPlrClient plrClient,
        PidpDbContext context) : IQueryHandler<Query, Model>
    {
        private readonly IClock clock = clock;
        private readonly IPlrClient plrClient = plrClient;
        private readonly PidpDbContext context = context;

        public async Task<Model> HandleAsync(Query query)
        {
            var data = await this.context.Parties
                .Where(party => party.Id == query.Id)
                .ProjectToType<ProfileData>()
                .SingleAsync();

            await data.Finalize(this.context, this.plrClient, query.User, this.clock);

            return new Model
            {
                Status = new List<ProfileSection>
                {
                    ProfileSection.Create<DashboardInfoSection>(data),
                    ProfileSection.Create<BCProviderSection>(data),
                    ProfileSection.Create<CollegeCertificationSection>(data),
                    ProfileSection.Create<DemographicsSection>(data),
                    ProfileSection.Create<EndorsementsSection>(data),
                    ProfileSection.Create<UserAccessAgreementSection>(data),
                    ProfileSection.Create<AccountLinkingSection>(data),
                    ProfileSection.Create<DriverFitnessSection>(data),
                    ProfileSection.Create<ExternalAccountsSection>(data),
                    ProfileSection.Create<HaloSection>(data),
                    ProfileSection.Create<HcimWebPcrSection>(data),
                    ProfileSection.Create<ImmsBCEformsSection>(data),
                    ProfileSection.Create<ImmsBCSection>(data),
                    ProfileSection.Create<InfantRsvEformsSection>(data),
                    ProfileSection.Create<IvfSection>(data),
                    ProfileSection.Create<MSTeamsClinicMemberSection>(data),
                    ProfileSection.Create<MSTeamsPrivacyOfficerSection>(data),
                    ProfileSection.Create<NpdpEformsSection>(data),
                    ProfileSection.Create<PemcodSection>(data),
                    ProfileSection.Create<ProviderReportingPortalSection>(data),
                    ProfileSection.Create<ProvincialAttachmentSystemSection>(data),
                    ProfileSection.Create<SAEformsSection>(data)
                }
                .ToDictionary(section => section.SectionName, section => section)
            };
        }
    }

    public class ProfileData
    {
        // Mapped
        public int Id { get; set; }
        public CollegeCode? CollegeCode { get; set; }
        public IEnumerable<AccessTypeCode> CompletedEnrolments { get; set; } = [];
        public string? Cpn { get; set; }
        public bool DemographicsComplete { get; set; }
        public string DisplayFullName { get; set; } = string.Empty;
        public bool HasBCProviderCredential { get; set; }
        public bool HasBCServicesCardCredential { get; set; }
        public bool LicenceDeclarationComplete { get; set; }

        // Computed in Finalize()
        private string? userIdentityProvider;
        public PlrStandingsDigest EndorsementPlrStanding { get; set; } = default!;
        public bool HasMSTeamsClinicEndorsement { get; set; }
        public bool HasPendingEndorsementRequest { get; set; }
        public PlrStandingsDigest PartyPlrStanding { get; set; } = default!;
        public bool HasActiveImmsBcPhaRole { get; set; }
        public bool HasActiveImmsBcPhaLeadRole { get; set; }

        public bool HasPendingImmsBcPhaRole { get; set; }
        public bool HasActiveImmsBcPhaEndUserRole { get; set; }
        public bool HasExpiringImmsBcPharmacyStaff { get; set; }

        public bool HasEnrolment(AccessTypeCode accessTypeCode) => this.CompletedEnrolments.Contains(accessTypeCode);
        public bool HasNoLicence => this.LicenceDeclarationComplete && this.CollegeCode == null;
        public bool UserIsBCProvider => this.userIdentityProvider == IdentityProviders.BCProvider;
        public bool UserIsHighAssuranceIdentity => this.userIdentityProvider is IdentityProviders.BCServicesCard or IdentityProviders.BCProvider;

        public async Task Finalize(
            PidpDbContext context,
            IPlrClient plrClient,
            ClaimsPrincipal? user,
            IClock? clock = null)
        {
            this.userIdentityProvider = user.GetIdentityProvider();
            this.PartyPlrStanding = await plrClient.GetStandingsDigestAsync(this.Cpn);

            var endorsementDtos = await context.ActiveEndorsementRelationships(this.Id)
                .Select(relationship => new
                {
                    relationship.Party!.Cpn,
                    IsMSTeamsPrivacyOfficer = context.MSTeamsClinics.Any(clinic => clinic.PrivacyOfficerId == relationship.PartyId)
                })
                .ToArrayAsync();

            this.HasMSTeamsClinicEndorsement = endorsementDtos.Any(dto => dto.IsMSTeamsPrivacyOfficer);
            this.EndorsementPlrStanding = await plrClient.GetAggregateStandingsDigestAsync(endorsementDtos.Select(dto => dto.Cpn));

            this.HasPendingEndorsementRequest = await context.EndorsementRequests
                .AnyAsync(request => (request.ReceivingPartyId == this.Id && request.Status == EndorsementRequestStatus.Received)
                    || (request.RequestingPartyId == this.Id && request.Status == EndorsementRequestStatus.Approved));

            var now = clock?.GetCurrentInstant().ToDateTimeUtc() ?? DateTime.UtcNow;
            var pharmacyRoles = await context.PharmacyPartyRoles
                .Where(r => r.PartyId == this.Id)
                .ToListAsync();

            this.HasActiveImmsBcPhaRole = pharmacyRoles
                .Any(r => (r.Role == PharmacyRole.Lead || r.Role == PharmacyRole.EndUser)
                       && (r.EffectiveStartDate == null || r.EffectiveStartDate <= now)
                       && (r.EffectiveEndDate == null || r.EffectiveEndDate > now));

            var activeLeadPharmacyIds = pharmacyRoles
                .Where(r => r.Role == PharmacyRole.Lead
                         && (r.EffectiveStartDate == null || r.EffectiveStartDate <= now)
                         && (r.EffectiveEndDate == null || r.EffectiveEndDate > now))
                .Select(r => r.PharmacyId)
                .Distinct()
                .ToList();

            this.HasActiveImmsBcPhaLeadRole = activeLeadPharmacyIds.Count > 0;

            this.HasActiveImmsBcPhaEndUserRole = pharmacyRoles
                .Any(r => r.Role == PharmacyRole.EndUser
                       && (r.EffectiveStartDate == null || r.EffectiveStartDate <= now)
                       && (r.EffectiveEndDate == null || r.EffectiveEndDate > now));

            this.HasPendingImmsBcPhaRole = pharmacyRoles.Count > 0 && !this.HasActiveImmsBcPhaRole;

            if (activeLeadPharmacyIds.Count > 0)
            {
                var thirtyDayWindowEnd = now.Date.AddDays(31);
                this.HasExpiringImmsBcPharmacyStaff = await context.PharmacyPartyRoles
                    .AnyAsync(r => activeLeadPharmacyIds.Contains(r.PharmacyId)
                                && (r.EffectiveStartDate == null || r.EffectiveStartDate <= now)
                                && r.EffectiveEndDate != null
                                && r.EffectiveEndDate > now
                                && r.EffectiveEndDate < thirtyDayWindowEnd);
            }
        }
    }
}
