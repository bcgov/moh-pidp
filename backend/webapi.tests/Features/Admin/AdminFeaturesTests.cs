namespace PidpTests.Features.Admin;

using FakeItEasy;
using Microsoft.Extensions.Hosting;
using Xunit;

using Pidp.Features.Admin;
using Pidp.Features.Pharmacies;
using Pidp.Infrastructure.Auth;
using Pidp.Infrastructure.HttpClients.BCProvider;
using Pidp.Infrastructure.HttpClients.Keycloak;
using Pidp.Infrastructure.HttpClients.Plr;
using Pidp.Infrastructure.Services;
using Pidp.Models;
using Pidp.Models.Lookups;
using PidpTests.TestingExtensions;

public class AdminFeaturesTests : InMemoryDbTest
{
    [Fact]
    public async Task PartyIndex_SearchAndPaginate_FiltersCorrectly()
    {
        this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Alice";
            p.LastName = "Pharmacist";
            p.Email = "alice@pharmacy.ca";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCProvider, IdpId = "alice@bcprovider.ca" }];
        });
        this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Bob";
            p.LastName = "Doctor";
            p.Email = "bob@clinic.ca";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });

        var handler = this.MockDependenciesFor<PartyIndex.QueryHandler>();

        var result = await handler.HandleAsync(new PartyIndex.Query { Search = "alice@bcprovider", Page = 1, PageSize = 10 });

        Assert.Equal(1, result.TotalCount);
        Assert.Single(result.Items);
        Assert.Equal("Alice Pharmacist", result.Items[0].ProviderName);
    }

    [Fact]
    public async Task CredentialDelete_InProduction_AllowsBcProviderAndBlocksBcsc()
    {
        var previousEnv = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", Environments.Production);

            var bcscCred = new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard, IdpId = "BCSC123" };
            var bcpCred = new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCProvider, IdpId = "user@bcprovider.ca" };
            var party = this.TestDb.HasAParty(p =>
            {
                p.FirstName = "Jane";
                p.LastName = "Smith";
                p.Credentials = [bcscCred, bcpCred];
            });

            var bcProviderClient = A.Fake<IBCProviderClient>();
            var keycloakClient = A.Fake<IKeycloakAdministrationClient>();
            var handler = this.MockDependenciesFor<CredentialDelete.CommandHandler>(bcProviderClient, keycloakClient);

            // Non-BCProvider credential must be forbidden in Production
            var bcscResult = await handler.HandleAsync(new CredentialDelete.Command
            {
                PartyId = party.Id,
                CredentialId = bcscCred.Id,
                DeleteFromBcProvider = false,
                AdminUsername = "admin@idir"
            });
            Assert.False(bcscResult.IsSuccess);
            Assert.Contains(this.TestDb.Credentials, c => c.Id == bcscCred.Id);

            // BCProvider credential unlink in DB only (DeleteFromBcProvider = false) succeeds without calling Entra/Keycloak
            var bcpResult = await handler.HandleAsync(new CredentialDelete.Command
            {
                PartyId = party.Id,
                CredentialId = bcpCred.Id,
                DeleteFromBcProvider = false,
                AdminUsername = "admin@idir"
            });
            Assert.True(bcpResult.IsSuccess);
            Assert.Equal(bcpCred.IdpId, bcpResult.Value.IdpId);
            Assert.Equal(bcpCred.UserId, bcpResult.Value.UserId);
            Assert.False(bcpResult.Value.DeletedFromBcProvider);
            Assert.DoesNotContain(this.TestDb.Credentials, c => c.Id == bcpCred.Id);
            A.CallTo(() => bcProviderClient.DeleteBCProviderAccount(A<string>._)).MustNotHaveHappened();
            A.CallTo(() => keycloakClient.DeleteUser(A<Guid>._)).MustNotHaveHappened();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", previousEnv);
        }
    }

    [Fact]
    public async Task PharmacyLeadUpdate_DemotesOldManagerToEndUser_AssignsNewLead_AndSyncsBoth()
    {
        var oldLead = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Old";
            p.LastName = "Lead";
            p.Cpn = "CPN-OLD";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });
        var newLead = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "New";
            p.LastName = "Pharmacist";
            p.Cpn = "CPN-NEW";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });

        var pharmacy = new Pharmacy
        {
            Name = "Central Pharmacy #100",
            Address = "100 Main St",
            Email = "info@central.ca",
            PharmaCareCode = "BC00000100",
            ManagerId = oldLead.Id,
            Staff =
            [
                new PharmacyPartyRole
                {
                    PartyId = oldLead.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = DateTime.UtcNow.AddDays(-10),
                    EffectiveEndDate = DateTime.UtcNow.AddYears(5)
                }
            ]
        };
        this.TestDb.Pharmacies.Add(pharmacy);
        await this.TestDb.SaveChangesAsync();

        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(true, IdentifierType.Pharmacist);
        var roleSync = A.Fake<IRoleSynchronizationService>();
        var handler = this.MockDependenciesFor<PharmacyLeadUpdate.CommandHandler>(plrClient, roleSync);

        var result = await handler.HandleAsync(new PharmacyLeadUpdate.Command
        {
            PharmacyId = pharmacy.Id,
            NewLeadPartyId = newLead.Id,
            AdminUsername = "admin@idir"
        });

        Assert.True(result.IsSuccess);
        Assert.Equal(newLead.Id, pharmacy.ManagerId);

        var oldRole = this.TestDb.PharmacyPartyRoles.Single(r => r.PharmacyId == pharmacy.Id && r.PartyId == oldLead.Id);
        var newRole = this.TestDb.PharmacyPartyRoles.Single(r => r.PharmacyId == pharmacy.Id && r.PartyId == newLead.Id);

        Assert.Equal(PharmacyRole.EndUser, oldRole.Role);
        Assert.Equal(PharmacyRole.Lead, newRole.Role);

        A.CallTo(() => roleSync.UpdatePharmStaffAttributes(oldLead.Id, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => roleSync.UpdatePharmStaffAttributes(newLead.Id, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PharmacyJsonSync_PreviewStagesNoWrites_AndApplyCreatesUpdatesAndSyncsRenamedStaff()
    {
        var manager = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Lead";
            p.LastName = "User";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });

        var existingPharmacy = new Pharmacy
        {
            Name = "Old Name Pharmacy",
            Address = "1 Old Rd",
            Email = "old@pharm.ca",
            Phone = "250-111-2222",
            Fax = "",
            PharmaCareCode = "BC00000201",
            ManagerId = manager.Id,
            Staff =
            [
                new PharmacyPartyRole
                {
                    PartyId = manager.Id,
                    Role = PharmacyRole.Lead,
                    EffectiveStartDate = DateTime.UtcNow.AddDays(-1),
                    EffectiveEndDate = DateTime.UtcNow.AddYears(1)
                }
            ]
        };
        this.TestDb.Pharmacies.Add(existingPharmacy);
        await this.TestDb.SaveChangesAsync();

        var roleSync = A.Fake<IRoleSynchronizationService>();
        var handler = this.MockDependenciesFor<PharmacyJsonSync.CommandHandler>(roleSync);

        var payload = new List<PharmacyJsonSync.PharmacyPayloadItem>
        {
            new()
            {
                PharmaCareCode = "BC00000201",
                Name = "Renamed Pharmacy",
                Address = "2 New Rd",
                Email = "old@pharm.ca",
                Phone = "250-111-2222",
                Fax = ""
            },
            new()
            {
                PharmaCareCode = "BC00000202",
                Name = "Brand New Pharmacy",
                Address = "99 Broadway",
                Email = "new@pharm.ca",
                Phone = "604-555-0199",
                Fax = ""
            },
            new()
            {
                PharmaCareCode = "BADCODE",
                Name = "Invalid Code Pharmacy",
                Address = "1 St",
                Email = "bad@pharm.ca"
            }
        };

        // 1. Preview (Apply = false) must not write to DB or sync Entra
        var preview = await handler.HandleAsync(new PharmacyJsonSync.Command
        {
            Apply = false,
            Pharmacies = payload
        });

        Assert.True(preview.IsSuccess);
        Assert.False(preview.Value.Applied);
        Assert.Equal(1, preview.Value.CreateCount);
        Assert.Equal(1, preview.Value.UpdateCount);
        Assert.Equal(1, preview.Value.InvalidCount);
        Assert.Single(this.TestDb.Pharmacies);
        Assert.Equal("Old Name Pharmacy", existingPharmacy.Name);
        A.CallTo(() => roleSync.UpdatePharmStaffAttributes(A<int>._, A<CancellationToken>._)).MustNotHaveHappened();

        // 2. Apply (Apply = true) creates missing, updates existing, and syncs staff for renamed pharmacy
        var applied = await handler.HandleAsync(new PharmacyJsonSync.Command
        {
            Apply = true,
            Pharmacies = payload,
            AdminUsername = "admin@idir"
        });

        Assert.True(applied.IsSuccess);
        Assert.True(applied.Value.Applied);
        Assert.Equal(2, this.TestDb.Pharmacies.Count());
        Assert.Equal("Renamed Pharmacy", existingPharmacy.Name);
        Assert.Equal("2 New Rd", existingPharmacy.Address);

        var created = this.TestDb.Pharmacies.Single(p => p.PharmaCareCode == "BC00000202");
        Assert.Null(created.ManagerId);
        Assert.Equal("Brand New Pharmacy", created.Name);

        A.CallTo(() => roleSync.UpdatePharmStaffAttributes(manager.Id, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PharmacyJsonSync_WhenEmailPhoneFaxOmitted_PreservesExistingFieldsAndCreatesNewWithDefaults()
    {
        var existingPharmacy = new Pharmacy
        {
            Name = "Existing Pharmacy",
            Address = "100 Original St",
            Email = "keepme@pharm.ca",
            Phone = "250-555-0111",
            Fax = "250-555-0112",
            PharmaCareCode = "BC00000301"
        };
        this.TestDb.Pharmacies.Add(existingPharmacy);
        await this.TestDb.SaveChangesAsync();

        var roleSync = A.Fake<IRoleSynchronizationService>();
        var handler = this.MockDependenciesFor<PharmacyJsonSync.CommandHandler>(roleSync);

        var minimalPayload = new List<PharmacyJsonSync.PharmacyPayloadItem>
        {
            new()
            {
                PharmaCareCode = "BC00000301",
                Name = "Existing Pharmacy",
                Address = "200 Updated St"
            },
            new()
            {
                PharmaCareCode = "BC00000302",
                Name = "Minimal New Pharmacy",
                Address = "300 New St"
            },
            new()
            {
                PharmaCareCode = "BC00000301"
            }
        };
        // Remove the duplicate test entry above and verify Unchanged when Name & Address already match too
        minimalPayload.RemoveAt(2);

        var applied = await handler.HandleAsync(new PharmacyJsonSync.Command
        {
            Apply = true,
            Pharmacies = minimalPayload,
            AdminUsername = "admin@idir"
        });

        Assert.True(applied.IsSuccess);
        Assert.Equal(1, applied.Value.CreateCount);
        Assert.Equal(1, applied.Value.UpdateCount);
        Assert.Equal(0, applied.Value.InvalidCount);

        // Existing pharmacy updated Address while keeping Email, Phone, and Fax as-is
        Assert.Equal("200 Updated St", existingPharmacy.Address);
        Assert.Equal("keepme@pharm.ca", existingPharmacy.Email);
        Assert.Equal("250-555-0111", existingPharmacy.Phone);
        Assert.Equal("250-555-0112", existingPharmacy.Fax);
        Assert.Single(applied.Value.Items.Single(i => i.PharmaCareCode == "BC00000301").Changes);

        // Re-running identical minimal payload reports both as Unchanged (still preserving Email, Phone, Fax)
        var secondPreview = await handler.HandleAsync(new PharmacyJsonSync.Command
        {
            Apply = false,
            Pharmacies = minimalPayload
        });
        Assert.True(secondPreview.IsSuccess);
        Assert.Equal(0, secondPreview.Value.CreateCount);
        Assert.Equal(0, secondPreview.Value.UpdateCount);
        Assert.Equal(2, secondPreview.Value.UnchangedCount);

        var created = this.TestDb.Pharmacies.Single(p => p.PharmaCareCode == "BC00000302");
        Assert.Equal("Minimal New Pharmacy", created.Name);
        Assert.Equal("300 New St", created.Address);
        Assert.Equal(string.Empty, created.Email);
        Assert.Equal(string.Empty, created.Phone);
        Assert.Equal(string.Empty, created.Fax);
    }

    [Fact]
    public async Task PharmacyCreate_RejectsDuplicatePharmaCareCode_AndSyncsManagerRoles()
    {
        var manager = this.TestDb.HasAParty(p =>
        {
            p.FirstName = "Pharm";
            p.LastName = "Lead";
            p.Cpn = "CPN-PHARM";
            p.Credentials = [new Credential { UserId = Guid.NewGuid(), IdentityProvider = IdentityProviders.BCServicesCard }];
        });

        var plrClient = A.Fake<IPlrClient>().ReturningAStandingsDigest(true, IdentifierType.Pharmacist);
        var roleSync = A.Fake<IRoleSynchronizationService>();
        var handler = this.MockDependenciesFor<PharmacyCreate.CommandHandler>(plrClient, roleSync);

        var firstResult = await handler.Handle(new PharmacyCreate.Command
        {
            Name = "Harbour Pharmacy",
            Address = "500 Wharf St",
            Email = "harbour@pharm.ca",
            PharmaCareCode = "BC00000500",
            ManagerId = manager.Id
        }, CancellationToken.None);

        Assert.True(firstResult.IsSuccess);
        A.CallTo(() => roleSync.UpdatePharmStaffAttributes(manager.Id, A<CancellationToken>._)).MustHaveHappenedOnceExactly();

        var duplicateCodeResult = await handler.Handle(new PharmacyCreate.Command
        {
            Name = "Different Name Pharmacy",
            Address = "501 Wharf St",
            Email = "other@pharm.ca",
            PharmaCareCode = "BC00000500"
        }, CancellationToken.None);

        Assert.False(duplicateCodeResult.IsSuccess);
    }
}
