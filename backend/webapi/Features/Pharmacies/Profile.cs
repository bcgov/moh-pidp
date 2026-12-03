namespace Pidp.Features.Pharmacies;

using Mapster;
using Mediator;
using Microsoft.EntityFrameworkCore;
using NodaTime;

using Pidp.Data;
using Pidp.Models.Lookups;

public class Profile
{
    public class Query : IRequest<Model>
    {
        public int PartyId { get; set; }
    }

    public class Model
    {
        public bool IsPharmacyAdmin { get; set; }
        public List<AssociationModel> Associations { get; set; } = new();

        public class AssociationModel
        {
            public int PharmacyId { get; set; }
            public string PharmacyName { get; set; } = string.Empty;
            public PharmacyRole Role { get; set; }
            public bool HasExpiringStaff { get; set; }
        }
    }

    public class QueryHandler(PidpDbContext context, IClock clock) : IRequestHandler<Query, Model>
    {
        private readonly PidpDbContext context = context;
        private readonly IClock clock = clock;

        public async ValueTask<Model> Handle(Query request, CancellationToken cancellationToken)
        {
            var associations = await this.context.PharmacyPartyRoles
                .Where(role => role.PartyId == request.PartyId)
                .ProjectToType<Model.AssociationModel>()
                .ToListAsync(cancellationToken);

            var leadPharmacyIds = associations
                .Where(a => a.Role == PharmacyRole.Admin || a.Role == PharmacyRole.Lead)
                .Select(a => a.PharmacyId)
                .Distinct()
                .ToList();

            if (leadPharmacyIds.Count > 0)
            {
                var now = this.clock.GetCurrentInstant().ToDateTimeUtc();
                var thirtyDayWindowEnd = now.Date.AddDays(31);

                var pharmaciesWithExpiringStaff = (await this.context.PharmacyPartyRoles
                    .Where(role => leadPharmacyIds.Contains(role.PharmacyId)
                                && (role.EffectiveStartDate == null || role.EffectiveStartDate <= now)
                                && role.EffectiveEndDate != null
                                && role.EffectiveEndDate > now
                                && role.EffectiveEndDate < thirtyDayWindowEnd)
                    .Select(role => role.PharmacyId)
                    .Distinct()
                    .ToListAsync(cancellationToken))
                    .ToHashSet();

                foreach (var assoc in associations)
                {
                    assoc.HasExpiringStaff = pharmaciesWithExpiringStaff.Contains(assoc.PharmacyId);
                }
            }

            return new Model
            {
                Associations = associations,
                IsPharmacyAdmin = leadPharmacyIds.Count > 0
            };
        }
    }
}
