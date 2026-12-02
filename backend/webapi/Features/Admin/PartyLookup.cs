namespace Pidp.Features.Admin;

using DomainResults.Common;
using Microsoft.EntityFrameworkCore;

using Pidp.Data;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Models.Lookups;

public class PartyLookup
{
    public class Query : IQuery<IDomainResult<Model>>
    {
        public int PartyId { get; set; }
    }

    public class Model
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string DisplayFullName { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Cpn { get; set; }
        public CollegeCode? CollegeCode { get; set; }
        public string? LicenceNumber { get; set; }
        public bool IsPharmacistInGoodStanding { get; set; }
        public bool HasBcProviderCredential { get; set; }
    }

    public class QueryHandler(PidpDbContext context, IPlrClient plrClient) : IQueryHandler<Query, IDomainResult<Model>>
    {
        private readonly PidpDbContext context = context;
        private readonly IPlrClient plrClient = plrClient;

        public async Task<IDomainResult<Model>> HandleAsync(Query query)
        {
            var party = await this.context.Parties
                .Where(p => p.Id == query.PartyId)
                .Select(p => new
                {
                    p.Id,
                    p.FullName,
                    p.DisplayFullName,
                    p.Email,
                    p.Cpn,
                    CollegeCode = p.LicenceDeclaration != null ? p.LicenceDeclaration.CollegeCode : null,
                    LicenceNumber = p.LicenceDeclaration != null ? p.LicenceDeclaration.LicenceNumber : null,
                    HasBcProviderCredential = p.Credentials.Any(c => c.IdentityProvider == IdentityProviders.BCProvider)
                })
                .SingleOrDefaultAsync();

            if (party == null)
            {
                return DomainResult.NotFound<Model>();
            }

            var isPharmacistInGoodStanding = false;
            if (!string.IsNullOrWhiteSpace(party.Cpn))
            {
                var standings = await this.plrClient.GetStandingsDigestAsync(party.Cpn);
                isPharmacistInGoodStanding = standings.With(IdentifierType.Pharmacist).HasGoodStanding;
            }

            return DomainResult.Success(new Model
            {
                Id = party.Id,
                FullName = party.FullName.Trim(),
                DisplayFullName = party.DisplayFullName.Trim(),
                Email = party.Email,
                Cpn = party.Cpn,
                CollegeCode = party.CollegeCode,
                LicenceNumber = party.LicenceNumber,
                IsPharmacistInGoodStanding = isPharmacistInGoodStanding,
                HasBcProviderCredential = party.HasBcProviderCredential
            });
        }
    }
}
