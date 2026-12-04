using System.Net;
using System.Net.Http.Headers;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

[Collection(ApiCollection.Name)]
public class MastersProductTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    [Fact]
    public async Task Recipe_product_is_rejected_with_zero_BOM_lines()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client, "Plate");
        var recipe = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Veg Thali", productType: "Recipe");

        var response = await Client.PutJsonAsync($"/api/masters/products/{recipe.Id}/bom",
            new SetProductBomRequest([]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Recipe_BOM_accepts_only_Inventory_type_ingredients_and_never_itself()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var rice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Rice", productType: "Inventory");
        var service = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Delivery Charge", productType: "Service");
        var recipe = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Veg Thali", productType: "Recipe");

        var serviceIngredient = await Client.PutJsonAsync($"/api/masters/products/{recipe.Id}/bom",
            new SetProductBomRequest([new SetProductBomLine(service.Id, 1)]));
        Assert.Equal(HttpStatusCode.BadRequest, serviceIngredient.StatusCode);

        var selfIngredient = await Client.PutJsonAsync($"/api/masters/products/{recipe.Id}/bom",
            new SetProductBomRequest([new SetProductBomLine(recipe.Id, 1)]));
        Assert.Equal(HttpStatusCode.BadRequest, selfIngredient.StatusCode);

        var validBom = await Client.PutJsonAsync($"/api/masters/products/{recipe.Id}/bom",
            new SetProductBomRequest([new SetProductBomLine(rice.Id, 0.2m)]));
        Assert.Equal(HttpStatusCode.OK, validBom.StatusCode);

        var readBack = await Client.GetJsonAsync<List<ProductBomLineDto>>($"/api/masters/products/{recipe.Id}/bom");
        var line = Assert.Single(readBack!);
        Assert.Equal(rice.Id, line.ComponentProductId);
        Assert.Equal(0.2m, line.Quantity);
    }

    [Fact]
    public async Task Setting_a_BOM_on_a_non_Recipe_product_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var rice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Rice", productType: "Inventory");
        var otherRice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Other Rice", productType: "Inventory");

        var response = await Client.PutJsonAsync($"/api/masters/products/{rice.Id}/bom",
            new SetProductBomRequest([new SetProductBomLine(otherRice.Id, 1)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Duplicate_barcode_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var barcode = ApiTestFixture.Unique("BC");

        var first = await Client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            ApiTestFixture.Unique("First"), ApiTestFixture.Unique("I"), "Inventory", null, null, unit.Id, null, barcode, 10, 15, true, 0, null, null, true, true, false, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await Client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            ApiTestFixture.Unique("Second"), ApiTestFixture.Unique("I"), "Inventory", null, null, unit.Id, null, barcode, 10, 15, true, 0, null, null, true, true, false, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task Duplicate_product_name_is_rejected_case_insensitively()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var name = ApiTestFixture.Unique("Chai");

        var first = await Client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            name, ApiTestFixture.Unique("I"), "Inventory", null, null, unit.Id, null, null, 10, 15, true, 0, null, null, true, true, false, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var created = await first.ReadAsAsync<ProductDto>();

        var duplicate = await Client.PostJsonAsync("/api/masters/products", new UpsertProductRequest(
            name.ToLowerInvariant(), ApiTestFixture.Unique("I"), "Inventory", null, null, unit.Id, null, null, 10, 15, true, 0, null, null, true, true, false, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        // The same product may keep its own name when edited (update excludes itself).
        var selfEdit = await Client.PutJsonAsync($"/api/masters/products/{created.Id}", new UpsertProductRequest(
            "  " + name + "  ", ApiTestFixture.Unique("I"), "Inventory", null, null, unit.Id, null, null, 10, 15, true, 0, null, null, true, true, false, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.OK, selfEdit.StatusCode);
    }

    [Fact]
    public async Task Product_with_transaction_history_freezes_master_fields_but_still_saves_prices_and_picture()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var warehouse = await MastersTestHelpers.CreateWarehouseAsync(Client, fixture.BranchId, "Lock Test Store");
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Lockable Rice");

        // Before any transaction history: full edit and delete both work.
        var editBefore = await Client.PutJsonAsync($"/api/masters/products/{product.Id}", new UpsertProductRequest(
            product.Name, product.ItemCode, product.ProductType, product.CategoryId, product.GroupId, product.UnitId,
            product.DefaultWarehouseId, product.Barcode, 111, 222, product.IsVatApplicable, product.ReorderLevel,
            product.KotStation, product.PrepTimeMinutes, product.TrackInPos, product.IsActive, product.IsRecipe, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.OK, editBefore.StatusCode);

        // Give it transaction history via Opening Stock — the same "an actual
        // stock-moving row exists" trigger the Masters module locks on.
        var openingStock = await Client.PostJsonAsync("/api/inventory/opening-stock", new CreateOpeningStockRequest(
            warehouse.Id, DateOnly.FromDateTime(DateTime.UtcNow), null, null, [new CreateOpeningStockLineRequest(product.Id, 10, 100)]));
        Assert.Equal(HttpStatusCode.OK, openingStock.StatusCode);

        // A HISTORY-FROZEN field still409s — a rename would rewrite what every
        // past document said.
        var frozenEdit = await Client.PutJsonAsync($"/api/masters/products/{product.Id}", new UpsertProductRequest(
            product.Name + " Renamed", product.ItemCode, product.ProductType, product.CategoryId, product.GroupId, product.UnitId,
            product.DefaultWarehouseId, product.Barcode, 333, 444, product.IsVatApplicable, product.ReorderLevel,
            product.KotStation, product.PrepTimeMinutes, product.TrackInPos, product.IsActive, product.IsRecipe, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.Conflict, frozenEdit.StatusCode);

        // …but everything a past document never read still saves: prices,
        // VAT, barcode, POS flags. (Historical value now lives in the FIFO
        // layers, not in PurchasePrice, so a price edit cannot rewrite it.)
        var allowedEdit = await Client.PutJsonAsync($"/api/masters/products/{product.Id}", new UpsertProductRequest(
            product.Name, product.ItemCode, product.ProductType, product.CategoryId, product.GroupId, product.UnitId,
            product.DefaultWarehouseId, product.Barcode, 333, 444, product.IsVatApplicable, product.ReorderLevel,
            product.KotStation, product.PrepTimeMinutes, product.TrackInPos, product.IsActive, product.IsRecipe, Array.Empty<UpsertProductUnitConversion>()));
        Assert.Equal(HttpStatusCode.OK, allowedEdit.StatusCode);
        var edited = await allowedEdit.ReadAsAsync<ProductDto>();
        Assert.Equal(333, edited.PurchasePrice);
        Assert.Equal(444, edited.SalePrice);

        // …and the picture, which the Masters screen uploads right AFTER the
        // update call — the old blanket 409 used to take the image and the
        // BOM down with it.
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "file", "p.png");
        var upload = await Client.PutAsync($"/api/masters/products/{product.Id}/image", form);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Assert.NotNull((await upload.ReadAsAsync<ProductDto>()).ImagePath);

        var deleteAfter = await Client.DeleteAsync($"/api/masters/products/{product.Id}");
        Assert.Equal(HttpStatusCode.Conflict, deleteAfter.StatusCode);

        var deactivate = await Client.PatchJsonAsync($"/api/masters/products/{product.Id}/active", new SetProductActiveRequest(false));
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        var deactivated = await deactivate.ReadAsAsync<ProductDto>();
        Assert.False(deactivated.IsActive);
        // The allowed edit's price survived the failed rename and the deactivate.
        Assert.Equal(333, deactivated.PurchasePrice);
    }

    [Fact]
    public async Task Deleting_a_nonexistent_product_is_404_not_409()
    {
        var response = await Client.DeleteAsync($"/api/masters/products/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_product_still_used_as_a_BOM_ingredient_is_409_not_404()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var rice = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Ingredient Rice", productType: "Inventory");
        var recipe = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Uses Rice", productType: "Recipe");
        await Client.PutJsonAsync($"/api/masters/products/{recipe.Id}/bom", new SetProductBomRequest([new SetProductBomLine(rice.Id, 1)]));

        var response = await Client.DeleteAsync($"/api/masters/products/{rice.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Uploading_a_product_picture_persists_and_serves_it_back()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Photo Rice");

        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52 };
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "file", "p.png");

        var upload = await Client.PutAsync($"/api/masters/products/{product.Id}/image", form);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var updated = await upload.ReadAsAsync<ProductDto>();
        Assert.NotNull(updated.ImagePath);
        Assert.EndsWith(".png", updated.ImagePath!, StringComparison.OrdinalIgnoreCase);

        // The DTO reports the picture and the protected GET serves the exact bytes back.
        var served = await Client.GetAsync($"/api/masters/products/{product.Id}/image");
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal(bytes, await served.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Uploading_a_non_image_file_is_rejected()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "No Photo");

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(new byte[] { 0x25, 0x50, 0x44, 0x46 });
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "f.pdf");

        var upload = await Client.PutAsync($"/api/masters/products/{product.Id}/image", form);

        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
        var served = await Client.GetAsync($"/api/masters/products/{product.Id}/image");
        Assert.Equal(HttpStatusCode.NotFound, served.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_product_picture_clears_it()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Remove Photo");

        using (var form = new MultipartFormDataContent())
        {
            var fileContent = new ByteArrayContent(new byte[] { 137, 80, 78, 71 });
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "file", "p.png");
            var upload = await Client.PutAsync($"/api/masters/products/{product.Id}/image", form);
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        }

        var deleted = await (await Client.DeleteAsync($"/api/masters/products/{product.Id}/image")).ReadAsAsync<ProductDto>();
        Assert.Null(deleted.ImagePath);

        var served = await Client.GetAsync($"/api/masters/products/{product.Id}/image");
        Assert.Equal(HttpStatusCode.NotFound, served.StatusCode);
    }

    [Fact]
    public async Task A_missing_picture_file_reads_as_not_found_instead_of_500()
    {
        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id, "Lost Photo");

        string imagePath;
        using (var form = new MultipartFormDataContent())
        {
            var fileContent = new ByteArrayContent(new byte[] { 137, 80, 78, 71 });
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "file", "p.png");
            var upload = await Client.PutAsync($"/api/masters/products/{product.Id}/image", form);
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
            var updated = await upload.ReadAsAsync<ProductDto>();
            imagePath = updated.ImagePath!;
        }

        // Simulate the deployed-server condition the cloud hit on 11/24/2026:
        // the DB still points at the picture, but the file is gone (a deploy
        // wiped Data/ under the app). The guarded GET must degrade to 404 --
        // an unguarded File.OpenRead threw IOException and escaped the
        // AppException catch, surfacing as a 500 on every POS product card.
        var onDisk = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "product-images", imagePath);
        Assert.True(System.IO.File.Exists(onDisk), $"expected the uploaded picture at {onDisk}");
        System.IO.File.Delete(onDisk);

        var served = await Client.GetAsync($"/api/masters/products/{product.Id}/image");
        Assert.Equal(HttpStatusCode.NotFound, served.StatusCode);
    }
}
