namespace Pidp.Features.Admin;

using Microsoft.EntityFrameworkCore;

using Pidp.Data;

public class PharmacyAdminIndex
{
    public class Query : IQuery<PagedModel>
    {
        public string? Search { get; set; }
        public string? ClaimStatus { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
    }

    public class PagedModel
    {
        public List<Model> Items { get; set; } = [];
        public int TotalCount { get; set; }
        public int ClaimedCount { get; set; }
        public int UnclaimedCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
    }

    public class Model
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string PharmaCareCode { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Fax { get; set; } = string.Empty;
        public bool IsClaimed { get; set; }
        public int? ManagerId { get; set; }
        public string? ManagerName { get; set; }
        public string? ManagerEmail { get; set; }
        public int StaffCount { get; set; }
    }

    public class QueryHandler(PidpDbContext context) : IQueryHandler<Query, PagedModel>
    {
        private readonly PidpDbContext context = context;

        public async Task<PagedModel> HandleAsync(Query query)
        {
            var page = Math.Max(1, query.Page);
            var pageSize = Math.Clamp(query.PageSize, 1, 100);

            var claimedCount = await this.context.Pharmacies.CountAsync(p => p.ManagerId != null);
            var unclaimedCount = await this.context.Pharmacies.CountAsync(p => p.ManagerId == null);

            var pharmaciesQuery = this.context.Pharmacies.AsQueryable();

            if (string.Equals(query.ClaimStatus, "claimed", StringComparison.OrdinalIgnoreCase))
            {
                pharmaciesQuery = pharmaciesQuery.Where(p => p.ManagerId != null);
            }
            else if (string.Equals(query.ClaimStatus, "unclaimed", StringComparison.OrdinalIgnoreCase))
            {
                pharmaciesQuery = pharmaciesQuery.Where(p => p.ManagerId == null);
            }

            var trimmedSearch = query.Search?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedSearch))
            {
                var isNumeric = int.TryParse(trimmedSearch, out var numericId);
#pragma warning disable CA1304, CA1862, CA1311
                var searchLower = trimmedSearch.ToLower();

                pharmaciesQuery = pharmaciesQuery.Where(pharmacy =>
                    (isNumeric && (pharmacy.Id == numericId || pharmacy.ManagerId == numericId))
                    || pharmacy.Name.ToLower().Contains(searchLower)
                    || pharmacy.PharmaCareCode.ToLower().Contains(searchLower)
                    || pharmacy.Address.ToLower().Contains(searchLower)
                    || pharmacy.Email.ToLower().Contains(searchLower)
                    || (pharmacy.Manager != null && ((pharmacy.Manager.FirstName + " " + pharmacy.Manager.LastName).ToLower().Contains(searchLower))));
#pragma warning restore CA1304, CA1862, CA1311
            }

            var totalCount = await pharmaciesQuery.CountAsync();
            var items = await pharmaciesQuery
                .OrderBy(pharmacy => pharmacy.Name)
                .ThenBy(pharmacy => pharmacy.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(pharmacy => new Model
                {
                    Id = pharmacy.Id,
                    Name = pharmacy.Name,
                    PharmaCareCode = pharmacy.PharmaCareCode,
                    Address = pharmacy.Address,
                    Email = pharmacy.Email,
                    Phone = pharmacy.Phone,
                    Fax = pharmacy.Fax,
                    IsClaimed = pharmacy.ManagerId != null,
                    ManagerId = pharmacy.ManagerId,
                    ManagerName = pharmacy.Manager != null ? (pharmacy.Manager.FirstName + " " + pharmacy.Manager.LastName).Trim() : null,
                    ManagerEmail = pharmacy.Manager != null ? pharmacy.Manager.Email : null,
                    StaffCount = pharmacy.Staff.Count
                })
                .ToListAsync();

            return new PagedModel
            {
                Items = items,
                TotalCount = totalCount,
                ClaimedCount = claimedCount,
                UnclaimedCount = unclaimedCount,
                Page = page,
                PageSize = pageSize
            };
        }
    }
}
