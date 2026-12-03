namespace Pidp.Features.Pharmacies;

using DomainResults.Common;
using Mediator;
using Microsoft.EntityFrameworkCore;
using NodaTime;

using Pidp.Data;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Infrastructure.Services;
using Pidp.Models;
using Pidp.Models.Lookups;

public class PharmacyCreate
{
    public class Command : IRequest<IDomainResult<int>>
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string Fax { get; set; } = string.Empty;
        public string PharmaCareCode { get; set; } = string.Empty;
        public int? ManagerId { get; set; }
    }

    public class CommandHandler(
        IClock clock,
        IPlrClient plrClient,
        IRoleSynchronizationService roleSynchronizationService,
        PidpDbContext context) : IRequestHandler<Command, IDomainResult<int>>
    {
        private readonly IClock clock = clock;
        private readonly IPlrClient plrClient = plrClient;
        private readonly IRoleSynchronizationService roleSynchronizationService = roleSynchronizationService;
        private readonly PidpDbContext context = context;

        public async ValueTask<IDomainResult<int>> Handle(Command request, CancellationToken cancellationToken)
        {
            var trimmedName = request.Name?.Trim() ?? string.Empty;
            var trimmedAddress = request.Address?.Trim() ?? string.Empty;
            var trimmedEmail = request.Email?.Trim() ?? string.Empty;
            var trimmedCode = request.PharmaCareCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(trimmedName) || string.IsNullOrWhiteSpace(trimmedAddress) || string.IsNullOrWhiteSpace(trimmedEmail))
            {
                return DomainResult.Failed<int>("Name, Address, and Email must be filled.");
            }

            if (trimmedCode.Length != 10 || !trimmedCode.StartsWith("BC", StringComparison.Ordinal))
            {
                return DomainResult.Failed<int>("PharmaCare Code must be 10 characters and start with 'BC'.");
            }

            if (await this.context.Pharmacies.AnyAsync(p => p.PharmaCareCode == trimmedCode, cancellationToken))
            {
                return DomainResult.Failed<int>($"A pharmacy with PharmaCare Code '{trimmedCode}' already exists.");
            }

            if (await this.context.Pharmacies.AnyAsync(p => p.Name == trimmedName, cancellationToken))
            {
                return DomainResult.Failed<int>("A pharmacy with this name already exists.");
            }

            if (request.ManagerId.HasValue)
            {
                var managerParty = await this.context.Parties
                    .SingleOrDefaultAsync(p => p.Id == request.ManagerId.Value, cancellationToken);

                if (managerParty == null)
                {
                    return DomainResult.Failed<int>($"Manager Party {request.ManagerId.Value} was not found.");
                }

                var standings = await this.plrClient.GetStandingsDigestAsync(managerParty.Cpn);
                if (!standings.With(IdentifierType.Pharmacist).HasGoodStanding)
                {
                    return DomainResult.Failed<int>("Assigned Manager must be a Pharmacist in good standing in PLR.");
                }
            }

            var nowInstant = this.clock.GetCurrentInstant();
            var nowUtc = nowInstant.ToDateTimeUtc();

            var pharmacy = new Pharmacy
            {
                Name = trimmedName,
                Address = trimmedAddress,
                Email = trimmedEmail,
                Phone = request.Phone?.Trim() ?? string.Empty,
                Fax = request.Fax?.Trim() ?? string.Empty,
                PharmaCareCode = trimmedCode,
                ManagerId = request.ManagerId
            };

            this.context.Pharmacies.Add(pharmacy);

            if (request.ManagerId.HasValue)
            {
                var partyPharmacyRole = new PharmacyPartyRole
                {
                    PartyId = request.ManagerId.Value,
                    Pharmacy = pharmacy,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = nowUtc,
                    EffectiveEndDate = nowUtc.AddYears(10)
                };
                this.context.PharmacyPartyRoles.Add(partyPharmacyRole);
                this.context.BusinessEvents.Add(PharmacyAdded.Create(request.ManagerId.Value, trimmedName, nowInstant));
            }

            await this.context.SaveChangesAsync(cancellationToken);

            if (request.ManagerId.HasValue)
            {
                await this.roleSynchronizationService.UpdatePharmStaffAttributes(request.ManagerId.Value, cancellationToken);
            }

            return DomainResult.Success(pharmacy.Id);
        }
    }
}
