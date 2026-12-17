namespace Pidp.Features.Admin;

using DomainResults.Common;
using DomainResults.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Pidp.Extensions;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.Services;

[Route("api/[controller]")]
[Authorize(Policy = Policies.IdirAuthentication, Roles = Roles.Admin)]
public class AdminController(IPidpAuthorizationService authorizationService) : PidpControllerBase(authorizationService)
{
    [HttpDelete("parties")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteAllParties([FromServices] ICommandHandler<PartyDelete.Command> handler)
    {
        if (PidpConfiguration.IsProduction())
        {
            return this.Forbid();
        }

        await handler.HandleAsync(new PartyDelete.Command());
        return this.NoContent();
    }

    [HttpDelete("parties/{partyId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteParty([FromServices] ICommandHandler<PartyDelete.Command> handler,
                                                 [FromRoute] PartyDelete.Command command)
    {
        if (PidpConfiguration.IsProduction())
        {
            return this.Forbid();
        }

        await handler.HandleAsync(command);
        return this.NoContent();
    }

    [HttpGet("parties")]
    [ProducesResponseType(typeof(PartyIndex.PagedModel), StatusCodes.Status200OK)]
    public async Task<ActionResult<PartyIndex.PagedModel>> GetParties([FromServices] IQueryHandler<PartyIndex.Query, PartyIndex.PagedModel> handler,
                                                                      [FromQuery] PartyIndex.Query query)
    {
        return await handler.HandleAsync(query);
    }

    [HttpGet("parties/{partyId}")]
    [ProducesResponseType(typeof(PartyLookup.Model), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PartyLookup.Model>> GetPartyLookup([FromServices] IQueryHandler<PartyLookup.Query, IDomainResult<PartyLookup.Model>> handler,
                                                                      [FromRoute] int partyId)
    {
        return await handler.HandleAsync(new PartyLookup.Query { PartyId = partyId })
            .ToActionResultOfT();
    }

    [HttpDelete("parties/{partyId}/credentials/{credentialId}")]
    [ProducesResponseType(typeof(CredentialDelete.ResultModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CredentialDelete.ResultModel>> DeleteCredential([FromServices] ICommandHandler<CredentialDelete.Command, IDomainResult<CredentialDelete.ResultModel>> handler,
                                                                                   [FromRoute] int partyId,
                                                                                   [FromRoute] int credentialId,
                                                                                   [FromQuery] bool deleteFromBcProvider = false)
    {
        return await handler.HandleAsync(new CredentialDelete.Command
        {
            PartyId = partyId,
            CredentialId = credentialId,
            DeleteFromBcProvider = deleteFromBcProvider,
            AdminUsername = this.GetAdminUsername()
        })
        .ToActionResultOfT();
    }

    [HttpGet("pharmacies")]
    [ProducesResponseType(typeof(PharmacyAdminIndex.PagedModel), StatusCodes.Status200OK)]
    public async Task<ActionResult<PharmacyAdminIndex.PagedModel>> GetPharmacies([FromServices] IQueryHandler<PharmacyAdminIndex.Query, PharmacyAdminIndex.PagedModel> handler,
                                                                                 [FromQuery] PharmacyAdminIndex.Query query)
    {
        return await handler.HandleAsync(query);
    }

    [HttpPut("pharmacies/{pharmacyId}/lead")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdatePharmacyLead([FromServices] ICommandHandler<PharmacyLeadUpdate.Command, IDomainResult> handler,
                                                        [FromRoute] int pharmacyId,
                                                        [FromBody] UpdatePharmacyLeadRequest request)
    {
        return await handler.HandleAsync(new PharmacyLeadUpdate.Command
        {
            PharmacyId = pharmacyId,
            NewLeadPartyId = request.NewLeadPartyId,
            AdminUsername = this.GetAdminUsername()
        })
        .ToActionResult();
    }

    [HttpPost("pharmacies/sync")]
    [ProducesResponseType(typeof(PharmacyJsonSync.ResultModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PharmacyJsonSync.ResultModel>> SyncPharmaciesJson([FromServices] ICommandHandler<PharmacyJsonSync.Command, IDomainResult<PharmacyJsonSync.ResultModel>> handler,
                                                                                     [FromBody] PharmacyJsonSync.Command command)
    {
        command.AdminUsername = this.GetAdminUsername();
        return await handler.HandleAsync(command)
            .ToActionResultOfT();
    }

    public class UpdatePharmacyLeadRequest
    {
        public int NewLeadPartyId { get; set; }
    }

    private string GetAdminUsername()
        => this.User.FindFirst(Claims.PreferredUsername)?.Value ?? this.User.GetUserId().ToString();
}
