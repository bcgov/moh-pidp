namespace Pidp.Features.Admin;

using Mapster;
using Microsoft.EntityFrameworkCore;

using Pidp.Data;
using Pidp.Models.Lookups;

public class PartyIndex
{
    public class Query : IQuery<PagedModel>
    {
        public string? Search { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
    }

    public class PagedModel
    {
        public List<Model> Items { get; set; } = [];
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
    }

    public class Model
    {
        public int Id { get; set; }
        public string? ProviderName { get; set; }
        public string? Email { get; set; }
        public string? Cpn { get; set; }
        public CollegeCode? ProviderCollegeCode { get; set; }
        public string? LicenceNumber { get; set; }
        public bool SAEformsAccessRequest { get; set; }
        public List<CredentialModel> Credentials { get; set; } = [];

        public class CredentialModel
        {
            public int Id { get; set; }
            public string IdentityProvider { get; set; } = string.Empty;
            public string? IdpId { get; set; }
        }
    }

    public class QueryHandler(PidpDbContext context) : IQueryHandler<Query, PagedModel>
    {
        private readonly PidpDbContext context = context;

        public async Task<PagedModel> HandleAsync(Query query)
        {
            var page = Math.Max(1, query.Page);
            var pageSize = Math.Clamp(query.PageSize, 1, 100);
            var trimmedSearch = query.Search?.Trim();

            if (string.IsNullOrWhiteSpace(trimmedSearch))
            {
                if (PidpConfiguration.IsProduction())
                {
                    return new PagedModel
                    {
                        Items = [],
                        TotalCount = 0,
                        Page = page,
                        PageSize = pageSize
                    };
                }

                var allTotalCount = await this.context.Parties.CountAsync();
                var allItems = await this.context.Parties
                    .OrderBy(party => party.Id)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize)
                    .ProjectToType<Model>()
                    .ToListAsync();

                return new PagedModel
                {
                    Items = allItems,
                    TotalCount = allTotalCount,
                    Page = page,
                    PageSize = pageSize
                };
            }

            var isNumericId = int.TryParse(trimmedSearch, out var partyId);
            if (PidpConfiguration.IsProduction() && !isNumericId && trimmedSearch.Length < 2)
            {
                return new PagedModel
                {
                    Items = [],
                    TotalCount = 0,
                    Page = page,
                    PageSize = pageSize
                };
            }

#pragma warning disable CA1304, CA1862, CA1311
            var searchLower = trimmedSearch.ToLower();

            var filteredQuery = this.context.Parties
                .Where(party =>
                    (isNumericId && party.Id == partyId)
                    || (party.FirstName != null && party.FirstName.ToLower().Contains(searchLower))
                    || party.LastName.ToLower().Contains(searchLower)
                    || ((party.FirstName + " " + party.LastName).ToLower().Contains(searchLower))
                    || (party.PreferredFirstName != null && party.PreferredFirstName.ToLower().Contains(searchLower))
                    || (party.PreferredLastName != null && party.PreferredLastName.ToLower().Contains(searchLower))
                    || (party.Email != null && party.Email.ToLower().Contains(searchLower))
                    || (party.Cpn != null && party.Cpn.ToLower().Contains(searchLower))
                    || (party.LicenceDeclaration != null && party.LicenceDeclaration.LicenceNumber != null && party.LicenceDeclaration.LicenceNumber.ToLower().Contains(searchLower))
                    || party.Credentials.Any(cred => cred.IdpId != null && cred.IdpId.ToLower().Contains(searchLower)));
#pragma warning restore CA1304, CA1862, CA1311

            var totalCount = await filteredQuery.CountAsync();
            var items = await filteredQuery
                .OrderBy(party => party.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ProjectToType<Model>()
                .ToListAsync();

            return new PagedModel
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }
    }
}
