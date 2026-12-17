namespace Pidp.Features.Admin;

using DomainResults.Common;
using Microsoft.EntityFrameworkCore;

using Pidp.Data;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.BCProvider;
using Pidp.Infrastructure.HttpClients.Keycloak;

public class CredentialDelete
{
    public class Command : ICommand<IDomainResult<ResultModel>>
    {
        public required int PartyId { get; set; }
        public required int CredentialId { get; set; }
        public required bool DeleteFromBcProvider { get; set; }
        public string? AdminUsername { get; set; }
    }

    public class ResultModel
    {
        public int CredentialId { get; set; }
        public int PartyId { get; set; }
        public string IdentityProvider { get; set; } = string.Empty;
        public string IdpId { get; set; } = string.Empty;
        public Guid UserId { get; set; }
        public bool DeletedFromBcProvider { get; set; }
    }

    public class CommandHandler(
        IBCProviderClient bcProviderClient,
        IKeycloakAdministrationClient keycloakClient,
        ILogger<CommandHandler> logger,
        PidpDbContext context) : ICommandHandler<Command, IDomainResult<ResultModel>>
    {
        private readonly IBCProviderClient bcProviderClient = bcProviderClient;
        private readonly IKeycloakAdministrationClient keycloakClient = keycloakClient;
        private readonly ILogger<CommandHandler> logger = logger;
        private readonly PidpDbContext context = context;

        public async Task<IDomainResult<ResultModel>> HandleAsync(Command command)
        {
            var credential = await this.context.Credentials
                .FirstOrDefaultAsync(c => c.PartyId == command.PartyId && c.Id == command.CredentialId);

            if (credential == null)
            {
                return DomainResult.NotFound<ResultModel>();
            }

            if (PidpConfiguration.IsProduction() && credential.IdentityProvider != IdentityProviders.BCProvider)
            {
                this.logger.LogAdminNonBcProviderDeleteForbidden(command.AdminUsername ?? "unknown", command.PartyId, command.CredentialId, credential.IdentityProvider ?? string.Empty);
                return DomainResult.Unauthorized<ResultModel>("Only BC Provider credentials may be deleted in production.");
            }

            var deletedFromBcProvider = false;
            if (command.DeleteFromBcProvider && credential.IdentityProvider == IdentityProviders.BCProvider && !string.IsNullOrEmpty(credential.IdpId))
            {
                var success = await this.bcProviderClient.DeleteBCProviderAccount(credential.IdpId);
                if (!success)
                {
                    return DomainResult.Failed<ResultModel>("Failed to delete account from BC Provider Active Directory.");
                }

                if (credential.UserId != Guid.Empty)
                {
                    var keycloakSuccess = await this.keycloakClient.DeleteUser(credential.UserId);
                    if (!keycloakSuccess)
                    {
                        return DomainResult.Failed<ResultModel>("Failed to delete account from Keycloak.");
                    }
                }

                deletedFromBcProvider = true;
            }

            var result = new ResultModel
            {
                CredentialId = credential.Id,
                PartyId = credential.PartyId,
                IdentityProvider = credential.IdentityProvider ?? string.Empty,
                IdpId = credential.IdpId ?? string.Empty,
                UserId = credential.UserId,
                DeletedFromBcProvider = deletedFromBcProvider
            };

            this.context.Credentials.Remove(credential);
            await this.context.SaveChangesAsync();

            this.logger.LogAdminCredentialDeleted(
                command.AdminUsername ?? "unknown",
                command.PartyId,
                command.CredentialId,
                result.IdentityProvider,
                result.IdpId,
                result.UserId,
                result.DeletedFromBcProvider);

            return DomainResult.Success(result);
        }
    }
}

public static partial class CredentialDeleteLoggingExtensions
{
    [LoggerMessage(1, LogLevel.Information, "Admin '{adminUsername}' deleted credential {credentialId} (IdP: {identityProvider}, IdpId: '{idpId}', UserId: '{userId}', DeleteFromBcProvider: {deleteFromBcProvider}) from Party {partyId}.")]
    public static partial void LogAdminCredentialDeleted(this ILogger<CredentialDelete.CommandHandler> logger, string adminUsername, int partyId, int credentialId, string identityProvider, string idpId, Guid userId, bool deleteFromBcProvider);

    [LoggerMessage(2, LogLevel.Warning, "Admin '{adminUsername}' attempted to delete non-BCProvider credential {credentialId} (IdP: {identityProvider}) from Party {partyId} in production.")]
    public static partial void LogAdminNonBcProviderDeleteForbidden(this ILogger<CredentialDelete.CommandHandler> logger, string adminUsername, int partyId, int credentialId, string identityProvider);
}
