using System.Net;
using MasterPOS.Application.Masters;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Regression coverage for the soft-delete vs. unique-index mismatch in the
/// quick-add lookups. <c>IX_ProductGroups_CompanyId_Code</c> and
/// <c>IX_ProductGroups_CompanyId_Name</c> are PLAIN (unfiltered) unique
/// indexes, so a soft-deleted group still owns both its number and its name —
/// but the duplicate checks used to look at live rows only. Deleting a group
/// and then adding another one therefore reached SaveChanges and SQL Server
/// answered with a raw duplicate-key 500 instead of a message.
/// </summary>
[Collection(ApiCollection.Name)]
public class LookupTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task New_group_never_reissues_the_code_of_a_deleted_group()
    {
        var firstName = ApiTestFixture.Unique("Grp");
        var first = await Client.PostJsonAsync("/api/masters/groups", new CreateProductGroupRequest(firstName));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var deleted = await first.ReadAsAsync<ProductGroupDto>();

        var remove = await Client.DeleteAsync($"/api/masters/groups/{deleted.Id}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        var second = await Client.PostJsonAsync("/api/masters/groups", new CreateProductGroupRequest(ApiTestFixture.Unique("Grp")));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var created = await second.ReadAsAsync<ProductGroupDto>();

        Assert.True(created.Code > deleted.Code,
            $"Group code {created.Code} was re-issued to a group that was deleted while holding {deleted.Code}.");
    }

    [Fact]
    public async Task Reusing_a_deleted_groups_name_is_a_bad_request_not_a_500()
    {
        var name = ApiTestFixture.Unique("Grp");
        var first = await Client.PostJsonAsync("/api/masters/groups", new CreateProductGroupRequest(name));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var created = await first.ReadAsAsync<ProductGroupDto>();

        var remove = await Client.DeleteAsync($"/api/masters/groups/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        var again = await Client.PostJsonAsync("/api/masters/groups", new CreateProductGroupRequest(name));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Reusing_a_deleted_units_name_is_a_bad_request_not_a_500()
    {
        var name = ApiTestFixture.Unique("Uom");
        var first = await Client.PostJsonAsync("/api/masters/units", new CreateUnitRequest(name, null));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var created = await first.ReadAsAsync<UnitDto>();

        var remove = await Client.DeleteAsync($"/api/masters/units/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        var again = await Client.PostJsonAsync("/api/masters/units", new CreateUnitRequest(name, null));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }
}
