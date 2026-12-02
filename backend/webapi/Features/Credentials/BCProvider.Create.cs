namespace Pidp.Features.Credentials;

using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using DomainResults.Common;
using FluentValidation;
using HybridModelBinding;
using Microsoft.EntityFrameworkCore;
using NodaTime;

using Pidp.Data;
using Pidp.Extensions;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.BCProvider;
using Pidp.Infrastructure.HttpClients.Keycloak;
using Pidp.Infrastructure.HttpClients.Mail;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Infrastructure.Services;
using Pidp.Models;
using Pidp.Models.Lookups;

public class BCProviderCreate
{
    public class Command : ICommand<IDomainResult<string>>
    {
        [JsonIgnore]
        [HybridBindProperty(Source.Route)]
        public int PartyId { get; set; }
        public string Password { get; set; } = string.Empty;
    }

    public class CommandValidator : AbstractValidator<Command>
    {
        public CommandValidator()
        {
            this.RuleFor(x => x.PartyId).GreaterThan(0);
            this.RuleFor(x => x.Password).NotEmpty();
        }
    }

    public class CommandHandler(
        IBCProviderClient client,
        IClock clock,
        IEmailService emailService,
        IKeycloakAdministrationClient keycloakClient,
        ILogger<CommandHandler> logger,
        IPlrClient plrClient,
        PidpDbContext context) : ICommandHandler<Command, IDomainResult<string>>
    {
        private static readonly ConcurrentDictionary<int, SemaphoreSlim> PartyLocks = new();

        private readonly IBCProviderClient client = client;
        private readonly IClock clock = clock;
        private readonly IEmailService emailService = emailService;
        private readonly IKeycloakAdministrationClient keycloakClient = keycloakClient;
        private readonly ILogger<CommandHandler> logger = logger;
        private readonly IPlrClient plrClient = plrClient;
        private readonly PidpDbContext context = context;

        public async Task<IDomainResult<string>> HandleAsync(Command command)
        {
            var partyLock = PartyLocks.GetOrAdd(command.PartyId, static _ => new SemaphoreSlim(1, 1));
            if (!await partyLock.WaitAsync(0))
            {
                this.logger.LogConcurrentBCProviderCreationBlocked(command.PartyId);
                await this.TryRecordFailureEventAsync(
                    command.PartyId,
                    "ConcurrentRequest",
                    null,
                    "Blocked concurrent in-flight BCProvider account creation request for the same Party.",
                    LogLevel.Warning);
                return DomainResult.Failed<string>("A BCProvider account creation request is already in progress.");
            }

            var currentStage = "PartyLookup";
            string? attemptedOrCreatedUpn = null;
            var entraAccountCreated = false;

            try
            {
                var party = await this.context.Parties
                    .Where(party => party.Id == command.PartyId)
                    .Select(party => new
                    {
                        party.OpId,
                        party.FirstName,
                        party.LastName,
                        party.Cpn,
                        party.Email,
                        party.Phone,
                        ExistingBcProviderUpns = party.Credentials
                            .Where(credential => credential.IdentityProvider == IdentityProviders.BCProvider)
                            .Select(credential => credential.IdpId)
                            .ToList(),
                        Hpdid = party.Credentials
                            .Where(credential => credential.IdentityProvider == IdentityProviders.BCServicesCard)
                            .Select(credential => credential.IdpId)
                            .FirstOrDefault(),
                        UaaAgreementDate = party.AccessRequests
                            .Where(request => request.AccessTypeCode == AccessTypeCode.UserAccessAgreement)
                            .Select(request => request.RequestedOn)
                            .SingleOrDefault(),
                        AccessRequests = party.AccessRequests
                            .Select(request => request.AccessTypeCode)
                            .ToList(),
                    })
                    .SingleOrDefaultAsync();

                if (party == null)
                {
                    return DomainResult.NotFound<string>();
                }

                if (party.ExistingBcProviderUpns.Count != 0)
                {
                    var existingUpns = string.Join(", ", party.ExistingBcProviderUpns.Where(u => !string.IsNullOrWhiteSpace(u)));
                    this.logger.LogPartyHasBCProviderCredential(command.PartyId);
                    await this.TryRecordFailureEventAsync(
                        command.PartyId,
                        "DuplicateCredential",
                        existingUpns,
                        "Party already has a linked BCProvider credential; duplicate creation blocked.",
                        LogLevel.Warning);
                    return DomainResult.Failed<string>();
                }

                if (party.Email == null
                    || party.Hpdid == null
                    || party.OpId == null
                    || party.UaaAgreementDate == default)
                {
                    var missing = new List<string>();
                    if (party.Email == null)
                    {
                        missing.Add(nameof(party.Email));
                    }
                    if (party.Hpdid == null)
                    {
                        missing.Add(nameof(party.Hpdid));
                    }
                    if (party.OpId == null)
                    {
                        missing.Add(nameof(party.OpId));
                    }
                    if (party.UaaAgreementDate == default)
                    {
                        missing.Add(nameof(party.UaaAgreementDate));
                    }

                    this.logger.LogInvalidState(command.PartyId, party);
                    await this.TryRecordFailureEventAsync(
                        command.PartyId,
                        "Prerequisites",
                        null,
                        $"Missing required Party fields: {string.Join(", ", missing)}.");
                    return DomainResult.Failed<string>();
                }

                currentStage = "PLR";
                var plrStanding = await this.plrClient.GetStandingsDigestAsync(party.Cpn);

                var endorsingCpns = await this.context.ActiveEndorsingParties(command.PartyId)
                    .Select(p => p.Cpn)
                    .ToListAsync();
                var endorsingPlrDigest = await this.plrClient.GetAggregateStandingsDigestAsync(endorsingCpns);

                var newUserRep = new NewUserRepresentation
                {
                    FirstName = party.FirstName,
                    LastName = party.LastName,
                    Hpdid = party.Hpdid,
                    IsRnp = plrStanding.With(ProviderRoleType.RegisteredNursePractitioner).HasGoodStanding,
                    IsMd = plrStanding.With(ProviderRoleType.MedicalDoctor).HasGoodStanding,
                    IsPharm = plrStanding.With(IdentifierType.Pharmacist).HasGoodStanding,
                    Cpn = party.Cpn,
                    Password = command.Password,
                    PidpEmail = party.Email,
                    OpId = party.OpId,
                    UaaDate = party.UaaAgreementDate.ToDateTimeOffset(),
                    IsMoa = !plrStanding.HasGoodStanding && endorsingPlrDigest.HasGoodStanding,
                    PractitionerRole = plrStanding.ProviderRoleTypes,
                    CollegeId = plrStanding.CollegeIds,
                    EndorserData = endorsingPlrDigest
                        .WithGoodStanding()
                        .With(BCProviderAttributes.EndorserDataEligibleIdentifierTypes)
                        .Cpns
                };

                if (party.Cpn != null)
                {
                    var mspIds = plrStanding.MspIds;
                    if (mspIds.Any())
                    {
                        newUserRep.MspId = mspIds;
                    }
                }

                currentStage = "Entra";
                var creationResult = await this.client.CreateBCProviderAccountWithDetails(newUserRep);
                attemptedOrCreatedUpn = creationResult.User?.UserPrincipalName ?? creationResult.AttemptedUpn;

                if (creationResult.User == null || string.IsNullOrWhiteSpace(creationResult.User.UserPrincipalName))
                {
                    await this.TryRecordFailureEventAsync(
                        command.PartyId,
                        "Entra",
                        attemptedOrCreatedUpn,
                        creationResult.ErrorDetails ?? "Entra account creation failed without additional error details.");
                    return DomainResult.Failed<string>();
                }

                var createdUpn = creationResult.User.UserPrincipalName;
                attemptedOrCreatedUpn = createdUpn;
                entraAccountCreated = true;

                currentStage = "Keycloak";
                var userId = await this.CreateKeycloakUser(party.FirstName, party.LastName, createdUpn, party.Email, party.Phone);
                if (userId == null)
                {
                    this.logger.LogKeycloakUserCreationError(command.PartyId, createdUpn);
                    await this.TryRecordFailureEventAsync(
                        command.PartyId,
                        "Keycloak",
                        createdUpn,
                        $"Failed to create MOH Keycloak user '{GenerateMohKeycloakUsername(createdUpn)}' after Entra account '{createdUpn}' was created. Entra account left in place for admin review/cleanup.");
                    return DomainResult.Failed<string>();
                }

                currentStage = "KeycloakRoleSync";
                var syncWarnings = new List<string>();
                if (!await this.keycloakClient.UpdateUser(userId.Value, user => user.SetOpId(party.OpId)))
                {
                    syncWarnings.Add("Failed to set opId attribute on Keycloak user");
                }

                foreach (var request in party.AccessRequests)
                {
                    var enrolment = MohKeycloakEnrolment.FromAssociatedAccessRequest(request);
                    if (enrolment != null && !await this.keycloakClient.AssignAccessRoles(userId.Value, enrolment))
                    {
                        syncWarnings.Add($"Failed to assign Keycloak role(s) [{string.Join(", ", enrolment.AccessRoles)}] in client '{enrolment.ClientId}'");
                    }
                }

                currentStage = "Database";
                var now = this.clock.GetCurrentInstant();
                this.context.Credentials.Add(new Credential
                {
                    UserId = userId.Value,
                    PartyId = command.PartyId,
                    IdpId = createdUpn,
                    IdentityProvider = IdentityProviders.BCProvider,
                });
                this.context.BusinessEvents.Add(BCProviderCreated.Create(command.PartyId, createdUpn, userId.Value, now));

                if (syncWarnings.Count != 0)
                {
                    this.context.BusinessEvents.Add(BCProviderCreationFailed.Create(
                        command.PartyId,
                        "KeycloakRoleSync",
                        createdUpn,
                        $"BCProvider credential linked, with Keycloak sync warning(s): {string.Join("; ", syncWarnings)}.",
                        now,
                        LogLevel.Warning));
                }

                await this.context.SaveChangesAsync();

                // Isolate confirmation email so mail server outages/timeouts never fail a completed BCProvider creation
                currentStage = "ConfirmationEmail";
                await this.TrySendConfirmationEmailSafelyAsync(command.PartyId, party.Email, createdUpn);

                return DomainResult.Success(createdUpn);
            }
            catch (Exception ex)
            {
                this.logger.LogUnhandledBCProviderCreationException(command.PartyId, currentStage, attemptedOrCreatedUpn, ex);
                var entraNote = entraAccountCreated && !string.IsNullOrWhiteSpace(attemptedOrCreatedUpn)
                    ? $" Entra account '{attemptedOrCreatedUpn}' was already created and left in place for admin review/cleanup."
                    : string.Empty;

                await this.TryRecordFailureEventAsync(
                    command.PartyId,
                    currentStage,
                    attemptedOrCreatedUpn,
                    $"Unhandled {ex.GetType().Name}: {ex.Message}.{entraNote}");

                return DomainResult.Failed<string>();
            }
            finally
            {
                partyLock.Release();
            }
        }

        private async Task<Guid?> CreateKeycloakUser(string? firstName, string lastName, string userPrincipalName, string email, string? phone)
        {
            var newUser = new UserRepresentation
            {
                Enabled = true,
                FirstName = firstName,
                LastName = lastName,
                Username = GenerateMohKeycloakUsername(userPrincipalName)
            };
            newUser.SetPidpEmail(email);
            if (!string.IsNullOrWhiteSpace(phone))
            {
                newUser.SetPidpPhone(phone);
            }

            return await this.keycloakClient.CreateUser(newUser);
        }

        /// <summary>
        /// The expected Ministry of Health Keycloak username for this user. The schema is {IdentityProviderIdentifier}@{IdentityProvider}.
        /// Most of our Credentials come to us from Keycloak and so the username is saved as-is in the column IdpId.
        /// However, we create BC Provider Credentials directly; so the User Principal Name is saved to the database without the suffix.
        /// Note that the username suffix for BC Provider is actually @bcp rather than @bcprovider_aad.
        /// </summary>
        private static string GenerateMohKeycloakUsername(string userPrincipalName) => userPrincipalName + "@bcp";

        private async Task TrySendConfirmationEmailSafelyAsync(int partyId, string partyEmail, string userPrincipalName)
        {
            try
            {
                var email = new Email(
                    from: EmailService.PidpEmail,
                    to: partyEmail,
                    subject: "BCProvider Account Creation in OneHealthID Confirmation",
                    body: $"You have successfully created a BCProvider account in OneHealthID Service. For your reference, your BCProvider username is {userPrincipalName}. You may now login to OneHealthID Service and access the BCProvider card to update your BCProvider password."
                );

                var emailError = await this.emailService.TrySendAsync(email);
                if (!string.IsNullOrWhiteSpace(emailError))
                {
                    await this.TryRecordFailureEventAsync(
                        partyId,
                        "ConfirmationEmail",
                        userPrincipalName,
                        $"BCProvider credential was created and linked, but confirmation email delivery failed: {emailError}",
                        LogLevel.Warning);
                }
            }
            catch (Exception ex)
            {
                this.logger.LogConfirmationEmailException(partyId, userPrincipalName, ex);
                await this.TryRecordFailureEventAsync(
                    partyId,
                    "ConfirmationEmail",
                    userPrincipalName,
                    $"BCProvider credential was created and linked, but confirmation email threw {ex.GetType().Name}: {ex.Message}",
                    LogLevel.Warning);
            }
        }

        private async Task TryRecordFailureEventAsync(
            int partyId,
            string stage,
            string? userPrincipalName,
            string details,
            LogLevel severity = LogLevel.Error)
        {
            try
            {
                foreach (var entry in this.context.ChangeTracker.Entries()
                    .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                    .ToList())
                {
                    entry.State = EntityState.Detached;
                }

                this.context.BusinessEvents.Add(
                    BCProviderCreationFailed.Create(
                        partyId,
                        stage,
                        userPrincipalName,
                        details,
                        this.clock.GetCurrentInstant(),
                        severity));
                await this.context.SaveChangesAsync();
            }
            catch (Exception logEx)
            {
                this.logger.LogBusinessEventPersistenceFailure(partyId, stage, logEx);
            }
        }
    }
}

public static partial class BCProviderCreateLoggingExtensions
{
    [LoggerMessage(1, LogLevel.Information, "Party {partyId} attempted to create a second BC Provider account.")]
    public static partial void LogPartyHasBCProviderCredential(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId);

    [LoggerMessage(2, LogLevel.Error, "Failed to create BC Provider for Party {partyId}, one or more requirements were not met. Party state: {state}.")]
    public static partial void LogInvalidState(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId, object state);

    [LoggerMessage(3, LogLevel.Error, "Error when attempting to create a Keycloak User for Party {partyId} from User Principal Name {userPrincipalName}.")]
    public static partial void LogKeycloakUserCreationError(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId, string userPrincipalName);

    [LoggerMessage(4, LogLevel.Warning, "Blocked concurrent in-flight BC Provider creation request for Party {partyId}.")]
    public static partial void LogConcurrentBCProviderCreationBlocked(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId);

    [LoggerMessage(5, LogLevel.Error, "Unhandled exception during BC Provider creation for Party {partyId} at stage '{stage}' (UPN: {userPrincipalName}).")]
    public static partial void LogUnhandledBCProviderCreationException(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId, string stage, string? userPrincipalName, Exception ex);

    [LoggerMessage(6, LogLevel.Warning, "Failed to send BC Provider confirmation email for Party {partyId} (UPN: {userPrincipalName}).")]
    public static partial void LogConfirmationEmailException(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId, string userPrincipalName, Exception ex);

    [LoggerMessage(7, LogLevel.Error, "Failed to persist BCProviderCreationFailed BusinessEvent for Party {partyId} at stage '{stage}'.")]
    public static partial void LogBusinessEventPersistenceFailure(this ILogger<BCProviderCreate.CommandHandler> logger, int partyId, string stage, Exception ex);
}
