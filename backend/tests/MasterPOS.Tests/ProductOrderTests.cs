using System.Net;
using MasterPOS.Application.Masters;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>The POS card order (the counter screen's "Reorder" flow): the caller
/// sends the ids in the sequence the cards should appear, the server numbers them
/// 1..N, and the listing follows that order — everything never numbered stays
/// alphabetical and sorts after them.</summary>
[Collection(ApiCollection.Name)]
public class ProductOrderTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Reordering_the_pos_cards_numbers_them_and_the_listing_follows()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Order Probe Unit");
        var zulu = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Zzz Order Probe");
        var alpha = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Aaa Order Probe");
        var mike = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Mmm Order Probe");

        // Default listing is alphabetical and no serial exists yet — that is
        // what every counter sees before anyone presses Reorder.
        var before = await Client.GetJsonAsync<ProductDto[]>("/api/masters/products");
        var initial = before.Where(p => p.Id is var id && (id == zulu.Id || id == alpha.Id || id == mike.Id)).ToList();
        Assert.Equal(new[] { alpha.Name, mike.Name, zulu.Name }, initial.Select(p => p.Name));
        Assert.All(initial, p => Assert.Null(p.SortOrder));

        // The counter drags Zzz to the front.
        var reorder = await Client.PutJsonAsync("/api/masters/products/order",
            new SetProductOrderRequest([zulu.Id, mike.Id, alpha.Id]));
        Assert.Equal(HttpStatusCode.NoContent, reorder.StatusCode);

        var after = await Client.GetJsonAsync<ProductDto[]>("/api/masters/products");
        var arranged = after.Where(p => p.Id == zulu.Id || p.Id == alpha.Id || p.Id == mike.Id).ToList();
        Assert.Equal(new[] { zulu.Name, mike.Name, alpha.Name }, arranged.Select(p => p.Name));
        Assert.Equal(new[] { 1, 2, 3 }, arranged.Select(p => p.SortOrder ?? -1).ToArray());

        // An item the reorder never listed keeps a null serial and therefore
        // sorts AFTER every numbered card — a product created later joins at
        // the end of the counter's layout instead of jumping into the middle.
        var late = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "New Order Probe");
        var final = await Client.GetJsonAsync<ProductDto[]>("/api/masters/products");
        Assert.Null(final.Single(p => p.Id == late.Id).SortOrder);
        Assert.True(
            final.ToList().FindIndex(p => p.Id == late.Id) > final.ToList().FindIndex(p => p.Id == zulu.Id),
            "an unnumbered item must sort after the numbered ones");

        // An unknown id is refused rather than silently renumbering a subset.
        var bad = await Client.PutJsonAsync("/api/masters/products/order",
            new SetProductOrderRequest([zulu.Id, Guid.NewGuid()]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
