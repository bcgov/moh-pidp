namespace Pidp.Features.Admin;

using DomainResults.Common;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NodaTime;

using Pidp.Data;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Infrastructure.Services;
using Pidp.Models;
using Pidp.Models.Lookups;

public class PharmacyLeadUpdate
{
    public class Command : ICommand<IDomainResult>
    {
        public int PharmacyId { get; set; }
        public int NewLeadPartyId { get; set; }
        public string? AdminUsername { get; set; }
    }

    public class CommandValidator : AbstractValidator<Command>
    {
        public CommandValidator()
        {
            this.RuleFor(x => x.PharmacyId).GreaterThan(0);
            this.RuleFor(x => x.NewLeadPartyId).GreaterThan(0);
        }
    }

    public class CommandHandler(
        IClock clock,
        IPlrClient plrClient,
        IRoleSynchronizationService roleSynchronizationService,
        ILogger<CommandHandler> logger,
        PidpDbContext context) : ICommandHandler<Command, IDomainResult>
    {
        private readonly IClock clock = clock;
        private readonly IPlrClient plrClient = plrClient;
        private readonly IRoleSynchronizationService roleSynchronizationService = roleSynchronizationService;
        private readonly ILogger<CommandHandler> logger = logger;
        private readonly PidpDbContext context = context;

        public async Task<IDomainResult> HandleAsync(Command command)
        {
            var pharmacy = await this.context.Pharmacies
                .Include(p => p.Staff)
                .SingleOrDefaultAsync(p => p.Id == command.PharmacyId);

            if (pharmacy == null)
            {
                return DomainResult.NotFound();
            }

            var newLeadParty = await this.context.Parties
                .SingleOrDefaultAsync(p => p.Id == command.NewLeadPartyId);

            if (newLeadParty == null)
            {
                return DomainResult.Failed($"Party {command.NewLeadPartyId} was not found.");
            }

            var standings = await this.plrClient.GetStandingsDigestAsync(newLeadParty.Cpn);
            if (!standings.With(IdentifierType.Pharmacist).HasGoodStanding)
            {
                return DomainResult.Failed("The selected Party must be a Pharmacist in good standing in PLR.");
            }

            var nowInstant = this.clock.GetCurrentInstant();
            var nowUtc = nowInstant.ToDateTimeUtc();
            var previousManagerId = pharmacy.ManagerId;

            if (previousManagerId == command.NewLeadPartyId
                && pharmacy.Staff.Any(r => r.PartyId == command.NewLeadPartyId
                    && r.Role == PharmacyRole.Lead
                    && (r.EffectiveStartDate == null || r.EffectiveStartDate <= nowUtc)
                    && (r.EffectiveEndDate == null || r.EffectiveEndDate > nowUtc)))
            {
                return DomainResult.Failed($"Party {command.NewLeadPartyId} is already the active Lead/Manager of this pharmacy.");
            }

            // Demote previous Manager to EndUser if one was assigned
            if (previousManagerId.HasValue && previousManagerId.Value != command.NewLeadPartyId)
            {
                var previousRoles = pharmacy.Staff
                    .Where(r => r.PartyId == previousManagerId.Value)
                    .ToList();

                if (previousRoles.Count > 0)
                {
                    foreach (var previousRole in previousRoles.Where(r => r.Role == PharmacyRole.Lead))
                    {
                        previousRole.Role = PharmacyRole.EndUser;
                    }
                }
                else
                {
                    this.context.PharmacyPartyRoles.Add(new PharmacyPartyRole
                    {
                        PartyId = previousManagerId.Value,
                        PharmacyId = pharmacy.Id,
                        Role = PharmacyRole.EndUser,
                        EffectiveStartDate = nowUtc,
                        EffectiveEndDate = nowUtc.AddYears(10)
                    });
                }

                this.context.BusinessEvents.Add(PharmacyStaffChanged.Create(previousManagerId.Value, pharmacy.Name, nowInstant));
            }

            // Assign ManagerId & Lead role to the new Party
            pharmacy.ManagerId = command.NewLeadPartyId;

            var existingTargetRole = pharmacy.Staff
                .FirstOrDefault(r => r.PartyId == command.NewLeadPartyId);

            if (existingTargetRole != null)
            {
                existingTargetRole.Role = PharmacyRole.Lead;
                if (existingTargetRole.EffectiveStartDate == null || existingTargetRole.EffectiveStartDate > nowUtc)
                {
                    existingTargetRole.EffectiveStartDate = nowUtc;
                }
                if (existingTargetRole.EffectiveEndDate != null && existingTargetRole.EffectiveEndDate <= nowUtc)
                {
                    existingTargetRole.EffectiveEndDate = nowUtc.AddYears(10);
                }
            }
            else
            {
                this.context.PharmacyPartyRoles.Add(new PharmacyPartyRole
                {
                    PartyId = command.NewLeadPartyId,
                    PharmacyId = pharmacy.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = nowUtc,
                    EffectiveEndDate = nowUtc.AddYears(10)
                });
            }

            this.context.BusinessEvents.Add(PharmacyStaffChanged.Create(command.NewLeadPartyId, pharmacy.Name, nowInstant));

            await this.context.SaveChangesAsync();

            if (previousManagerId.HasValue && previousManagerId.Value != command.NewLeadPartyId)
            {
                await this.roleSynchronizationService.UpdatePharmStaffAttributes(previousManagerId.Value);
            }

            await this.roleSynchronizationService.UpdatePharmStaffAttributes(command.NewLeadPartyId);

            this.logger.LogAdminPharmacyLeadChanged(
                command.AdminUsername ?? "unknown",
                pharmacy.Id,
                pharmacy.PharmaCareCode,
                previousManagerId,
                command.NewLeadPartyId);

            return DomainResult.Success();
        }
    }
}

public static partial class PharmacyLeadUpdateLoggingExtensions
{
    [LoggerMessage(1, LogLevel.Information, "Admin '{adminUsername}' updated Lead/Manager for Pharmacy {pharmacyId} ({pharmaCareCode}) from Party {previousManagerId} to Party {newLeadPartyId}.")]
    public static partial void LogAdminPharmacyLeadChanged(this ILogger<PharmacyLeadUpdate.CommandHandler> logger, string adminUsername, int pharmacyId, string pharmaCareCode, int? previousManagerId, int newLeadPartyId);
}
