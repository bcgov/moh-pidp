namespace Pidp.Features.Admin;

using System.ComponentModel.DataAnnotations;
using DomainResults.Common;
using Microsoft.EntityFrameworkCore;

using Pidp.Data;
using Pidp.Infrastructure.Services;
using Pidp.Models;

public class PharmacyJsonSync
{
    public class Command : ICommand<IDomainResult<ResultModel>>
    {
        public bool Apply { get; set; }
        public List<PharmacyPayloadItem> Pharmacies { get; set; } = [];
        public string? AdminUsername { get; set; }
    }

    public class PharmacyPayloadItem
    {
        public string PharmaCareCode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? Fax { get; set; }
    }

    public class ResultModel
    {
        public bool Applied { get; set; }
        public int TotalItems { get; set; }
        public int CreateCount { get; set; }
        public int UpdateCount { get; set; }
        public int UnchangedCount { get; set; }
        public int InvalidCount { get; set; }
        public List<ItemResult> Items { get; set; } = [];
    }

    public class ItemResult
    {
        public string PharmaCareCode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int? PharmacyId { get; set; }
        public bool IsClaimed { get; set; }
        public string? ErrorMessage { get; set; }
        public List<FieldDiff> Changes { get; set; } = [];
    }

    public class FieldDiff
    {
        public string Field { get; set; } = string.Empty;
        public string CurrentValue { get; set; } = string.Empty;
        public string IncomingValue { get; set; } = string.Empty;
    }

    public class CommandHandler(
        IRoleSynchronizationService roleSynchronizationService,
        ILogger<CommandHandler> logger,
        PidpDbContext context) : ICommandHandler<Command, IDomainResult<ResultModel>>
    {
        private static readonly EmailAddressAttribute EmailValidator = new();

        private readonly IRoleSynchronizationService roleSynchronizationService = roleSynchronizationService;
        private readonly ILogger<CommandHandler> logger = logger;
        private readonly PidpDbContext context = context;

        public async Task<IDomainResult<ResultModel>> HandleAsync(Command command)
        {
            if (command.Pharmacies == null || command.Pharmacies.Count == 0)
            {
                return DomainResult.Failed<ResultModel>("Payload must contain at least one pharmacy entry.");
            }

            if (command.Pharmacies.Count > 5000)
            {
                return DomainResult.Failed<ResultModel>("Payload exceeds the maximum limit of 5,000 pharmacies per sync.");
            }

            var normalizedCodes = command.Pharmacies
                .Select(p => NormalizeCode(p.PharmaCareCode))
                .Where(code => !string.IsNullOrEmpty(code))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var existingPharmacies = await this.context.Pharmacies
                .Include(p => p.Staff)
                .Where(p => normalizedCodes.Contains(p.PharmaCareCode))
                .ToListAsync();

            var existingByCode = existingPharmacies
                .ToDictionary(p => p.PharmaCareCode, p => p, StringComparer.OrdinalIgnoreCase);

            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var staffPartyIdsForRenamedPharmacies = new HashSet<int>();
            var result = new ResultModel
            {
                Applied = command.Apply,
                TotalItems = command.Pharmacies.Count
            };

            foreach (var rawItem in command.Pharmacies)
            {
                var code = NormalizeCode(rawItem.PharmaCareCode);
                var name = (rawItem.Name ?? string.Empty).Trim();
                var address = (rawItem.Address ?? string.Empty).Trim();
                var email = NormalizeOptionalField(rawItem.Email);
                var phone = NormalizeOptionalField(rawItem.Phone);
                var fax = NormalizeOptionalField(rawItem.Fax);

                var validationError = ValidateItem(code, name, address, email, seenCodes);
                if (validationError != null)
                {
                    result.InvalidCount++;
                    result.Items.Add(new ItemResult
                    {
                        PharmaCareCode = code,
                        Name = name,
                        Status = "Invalid",
                        ErrorMessage = validationError
                    });
                    continue;
                }

                seenCodes.Add(code);

                if (!existingByCode.TryGetValue(code, out var existing))
                {
                    result.CreateCount++;

                    if (command.Apply)
                    {
                        var created = new Pharmacy
                        {
                            PharmaCareCode = code,
                            Name = name,
                            Address = address,
                            Email = email ?? string.Empty,
                            Phone = phone ?? string.Empty,
                            Fax = fax ?? string.Empty,
                            ManagerId = null
                        };
                        this.context.Pharmacies.Add(created);
                    }

                    result.Items.Add(new ItemResult
                    {
                        PharmaCareCode = code,
                        Name = name,
                        Status = command.Apply ? "Created" : "WouldCreate",
                        IsClaimed = false
                    });
                    continue;
                }

                var diffs = ComputeDiffs(existing, name, address, email, phone, fax);
                if (diffs.Count == 0)
                {
                    result.UnchangedCount++;
                    result.Items.Add(new ItemResult
                    {
                        PharmaCareCode = existing.PharmaCareCode,
                        Name = existing.Name,
                        PharmacyId = existing.Id,
                        IsClaimed = existing.ManagerId != null,
                        Status = "Unchanged"
                    });
                    continue;
                }

                result.UpdateCount++;

                if (command.Apply)
                {
                    var nameChanged = !string.Equals(existing.Name, name, StringComparison.Ordinal);

                    existing.Name = name;
                    existing.Address = address;
                    if (email != null)
                    {
                        existing.Email = email;
                    }
                    if (phone != null)
                    {
                        existing.Phone = phone;
                    }
                    if (fax != null)
                    {
                        existing.Fax = fax;
                    }

                    if (nameChanged)
                    {
                        foreach (var staffRole in existing.Staff)
                        {
                            staffPartyIdsForRenamedPharmacies.Add(staffRole.PartyId);
                        }
                    }
                }

                result.Items.Add(new ItemResult
                {
                    PharmaCareCode = existing.PharmaCareCode,
                    Name = name,
                    PharmacyId = existing.Id,
                    IsClaimed = existing.ManagerId != null,
                    Status = command.Apply ? "Updated" : "WouldUpdate",
                    Changes = diffs
                });
            }

            if (command.Apply && (result.CreateCount > 0 || result.UpdateCount > 0))
            {
                await this.context.SaveChangesAsync();

                foreach (var partyId in staffPartyIdsForRenamedPharmacies)
                {
                    await this.roleSynchronizationService.UpdatePharmStaffAttributes(partyId);
                }

                this.logger.LogAdminPharmacyJsonSynced(
                    command.AdminUsername ?? "unknown",
                    result.CreateCount,
                    result.UpdateCount,
                    result.UnchangedCount,
                    result.InvalidCount);
            }

            return DomainResult.Success(result);
        }

        private static string NormalizeCode(string? code)
            => string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim().ToUpperInvariant();

        private static string? NormalizeOptionalField(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string? ValidateItem(string code, string name, string address, string? email, HashSet<string> seenCodes)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length != 10 || !code.StartsWith("BC", StringComparison.Ordinal))
            {
                return "PharmaCare Code must be exactly 10 characters and start with 'BC'.";
            }

            if (seenCodes.Contains(code))
            {
                return $"Duplicate PharmaCare Code '{code}' in payload.";
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                return "Pharmacy Name is required.";
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                return "Address is required.";
            }

            if (email != null && !EmailValidator.IsValid(email))
            {
                return "Email address must be valid when provided.";
            }

            return null;
        }

        private static List<FieldDiff> ComputeDiffs(Pharmacy existing, string name, string address, string? email, string? phone, string? fax)
        {
            var diffs = new List<FieldDiff>();

            AddIfChanged(diffs, "Name", existing.Name, name);
            AddIfChanged(diffs, "Address", existing.Address, address);
            if (email != null)
            {
                AddIfChanged(diffs, "Email", existing.Email, email);
            }
            if (phone != null)
            {
                AddIfChanged(diffs, "Phone", existing.Phone, phone);
            }
            if (fax != null)
            {
                AddIfChanged(diffs, "Fax", existing.Fax, fax);
            }

            return diffs;
        }

        private static void AddIfChanged(List<FieldDiff> diffs, string field, string? current, string incoming)
        {
            var normalizedCurrent = current ?? string.Empty;
            if (!string.Equals(normalizedCurrent, incoming, StringComparison.Ordinal))
            {
                diffs.Add(new FieldDiff
                {
                    Field = field,
                    CurrentValue = normalizedCurrent,
                    IncomingValue = incoming
                });
            }
        }
    }
}

public static partial class PharmacyJsonSyncLoggingExtensions
{
    [LoggerMessage(1, LogLevel.Information, "Admin '{adminUsername}' applied Pharmacy JSON sync: Created={createdCount}, Updated={updatedCount}, Unchanged={unchangedCount}, Invalid={invalidCount}.")]
    public static partial void LogAdminPharmacyJsonSynced(this ILogger<PharmacyJsonSync.CommandHandler> logger, string adminUsername, int createdCount, int updatedCount, int unchangedCount, int invalidCount);
}
