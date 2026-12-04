using System.Net;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Sales;
using MasterPOS.Application.Settings;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// Device ↔ terminal registration (the multi-terminal lock). A browser mints a
/// UUID, sends it as X-Device-Id, and registers once to a terminal; session
/// opens, order creation, bill closes and payouts from that device must then
/// carry the registered terminal — a second counter can't silently bill as
/// "Counter 1" and mix two drawers in Day End. Requests without the header
/// (scripts, stale cached builds) keep the legacy behaviour on purpose.
///
/// The Settings PIN is company-wide and persists in the shared test database,
/// so every bind here supplies the known test PIN ("4242"): it's ignored when
/// no PIN is configured or when the first device in the company registers
/// (both free by design), and it satisfies the gate once a sibling test has
/// configured it — making these tests order-independent.
/// </summary>
[Collection(ApiCollection.Name)]
public class DeviceBindingTests(ApiTestFixture fixture)
{
    private const string TestPin = "4242";

    private HttpClient Client => fixture.AdminClient;

    /// <summary>A fresh client sharing the admin session but carrying its own
    /// device identity — one per "counter PC".</summary>
    private HttpClient DeviceClient(string deviceId)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Add("X-Device-Id", deviceId);
        return client;
    }

    private static string NewDeviceId() => $"dev-{Guid.NewGuid():N}";

    private async Task<string> CreateTerminalAsync(string prefix)
    {
        var name = ApiTestFixture.Unique(prefix);
        var response = await Client.PostJsonAsync("/api/masters/terminals",
            new CreateTerminalRequest(fixture.BranchId, name));
        response.EnsureSuccessStatusCode();
        return name;
    }

    /// <summary>Closes every open session on the shared branch first — the
    /// one-session-per-cashier rule would otherwise make the next open fail
    /// with a non-device 400 regardless of what this test asserts. Runs at the
    /// start of each session-opening test so leftover state from a failed run
    /// can't poison a later one.</summary>
    private async Task CloseAllOpenSessionsAsync()
    {
        var open = await Client.GetJsonAsync<List<OpenSessionListDto>>("/api/pos-sessions/open");
        foreach (var session in open)
            await Client.PostJsonAsync($"/api/pos-sessions/{session.Id}/close",
                new CloseSessionRequest(session.FloatAmount, null));
    }

    [Fact]
    public async Task Unregistered_device_gets_204_then_binds_and_is_enforced()
    {
        var deviceId = NewDeviceId();
        using var counter = DeviceClient(deviceId);
        var registered = await CreateTerminalAsync("DevLock1");
        var other = await CreateTerminalAsync("DevLock2");

        // Never registered → 204 (the POS gate keys off exactly this).
        var before = await counter.GetAsync("/api/devices/current");
        Assert.Equal(HttpStatusCode.NoContent, before.StatusCode);

        // First registration binds the device to a terminal.
        var bind = await counter.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(registered, TestPin));
        Assert.Equal(HttpStatusCode.OK, bind.StatusCode);
        var bound = await bind.ReadAsAsync<DeviceBindingDto>();
        Assert.Equal(registered, bound.TerminalName);
        Assert.Equal(deviceId, bound.DeviceId);

        var after = await counter.GetAsync("/api/devices/current");
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        var current = await after.ReadAsAsync<DeviceBindingDto>();
        Assert.Equal(registered, current!.TerminalName);

        // Enforcement: a session on the OTHER terminal is rejected server-side
        // with a message naming the registered one — the lock does not depend
        // on the UI hiding the picker.
        await CloseAllOpenSessionsAsync();
        var wrongOpen = await counter.PostJsonAsync("/api/pos-sessions/open",
            new OpenSessionRequest(other, 0));
        Assert.Equal(HttpStatusCode.BadRequest, wrongOpen.StatusCode);
        var wrongBody = await wrongOpen.Content.ReadAsStringAsync();
        Assert.Contains("registered as", wrongBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(registered, wrongBody, StringComparison.Ordinal);

        // The registered terminal opens normally (positive path through the
        // same EnforceAsync hook).
        var rightOpen = await counter.PostJsonAsync("/api/pos-sessions/open",
            new OpenSessionRequest(registered, 0));
        Assert.Equal(HttpStatusCode.OK, rightOpen.StatusCode);
    }

    [Fact]
    public async Task Request_without_device_header_keeps_legacy_behaviour()
    {
        // No X-Device-Id at all (script / pre-upgrade cached build): asking
        // for "my binding" fails loudly instead of pretending to be unbound —
        // but every business flow keeps working exactly as before, because
        // enforcement no-ops without a device identity.
        var current = await Client.GetAsync("/api/devices/current");
        Assert.Equal(HttpStatusCode.BadRequest, current.StatusCode);
        Assert.Contains("device identity", await current.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var terminal = await CreateTerminalAsync("DevNoHdr");
        await CloseAllOpenSessionsAsync();

        var open = await Client.PostJsonAsync("/api/pos-sessions/open",
            new OpenSessionRequest(terminal, 0));
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);

        // Order stamping with a terminal name also passes — no header, no lock.
        var order = await Client.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null, null, terminal));
        Assert.Equal(HttpStatusCode.OK, order.StatusCode);
    }

    [Fact]
    public async Task Second_device_rebind_and_release_all_require_the_settings_pin()
    {
        // Make sure a Settings PIN exists (first-time set needs no current
        // PIN; a previous run's PIN is already "4242" — only this suite sets it).
        var status = await Client.GetJsonAsync<SettingsPinStatusDto>("/api/settings/pin/status");
        if (!status.Configured)
        {
            var set = await Client.PutJsonAsync("/api/settings/pin",
                new SetSettingsPinRequest(null, TestPin));
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var t1 = await CreateTerminalAsync("DevPin1");
        var t2 = await CreateTerminalAsync("DevPin2");

        // Device A registers (first device in the company is free; supplying
        // the PIN is harmless and covers the case where a sibling test already
        // registered one).
        using var deviceA = DeviceClient(NewDeviceId());
        var bindA = await deviceA.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t1, TestPin));
        Assert.Equal(HttpStatusCode.OK, bindA.StatusCode);

        // A SECOND device without the PIN is rejected…
        using var deviceB = DeviceClient(NewDeviceId());
        var denied = await deviceB.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t1, null));
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Contains("PIN", await denied.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // …wrong PIN still rejected…
        var wrongPin = await deviceB.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t1, "0000"));
        Assert.Equal(HttpStatusCode.BadRequest, wrongPin.StatusCode);

        // …the right PIN registers it.
        var ok = await deviceB.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t1, TestPin));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        // MOVING the device to another terminal is also PIN-gated…
        var moveDenied = await deviceB.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t2, null));
        Assert.Equal(HttpStatusCode.BadRequest, moveDenied.StatusCode);

        // …the right PIN moves it.
        var moved = await deviceB.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t2, TestPin));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var movedCurrent = await (await deviceB.GetAsync("/api/devices/current")).ReadAsAsync<DeviceBindingDto>();
        Assert.Equal(t2, movedCurrent!.TerminalName);

        // Settings can see every binding (the admin fix-path)…
        var list = await Client.GetJsonAsync<List<DeviceBindingDto>>("/api/devices");
        Assert.Contains(list, b => b.DeviceId == movedCurrent.DeviceId && b.TerminalName == t2);

        // …and release a device remotely, also PIN-gated.
        var bindingId = list.Single(b => b.DeviceId == movedCurrent.DeviceId).Id;
        var releaseDenied = await Client.PostJsonAsync($"/api/devices/{bindingId}/release",
            new UnbindDeviceRequest(null));
        Assert.Equal(HttpStatusCode.BadRequest, releaseDenied.StatusCode);
        var released = await Client.PostJsonAsync($"/api/devices/{bindingId}/release",
            new UnbindDeviceRequest(TestPin));
        Assert.Equal(HttpStatusCode.NoContent, released.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await deviceB.GetAsync("/api/devices/current")).StatusCode);

        // Self-unbind (the device itself, e.g. before a PC is reassigned)
        // follows the same PIN rule.
        var rebind = await deviceB.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(t2, TestPin));
        Assert.Equal(HttpStatusCode.OK, rebind.StatusCode);
        var unbindDenied = await deviceB.PostJsonAsync("/api/devices/unbind",
            new UnbindDeviceRequest(null));
        Assert.Equal(HttpStatusCode.BadRequest, unbindDenied.StatusCode);
        var unbound = await deviceB.PostJsonAsync("/api/devices/unbind",
            new UnbindDeviceRequest(TestPin));
        Assert.Equal(HttpStatusCode.NoContent, unbound.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await deviceB.GetAsync("/api/devices/current")).StatusCode);
    }

    [Fact]
    public async Task Order_payout_and_the_bill_close_money_path_respect_the_device_lock()
    {
        var registered = await CreateTerminalAsync("DevMoney1");
        var other = await CreateTerminalAsync("DevMoney2");

        var unit = await MastersTestHelpers.CreateUnitAsync(Client);
        var product = await MastersTestHelpers.CreateProductAsync(Client, unit.Id,
            "Device Lock Item", productType: "Service", salePrice: 200, isVatApplicable: false);

        using var counter = DeviceClient(NewDeviceId());
        var bind = await counter.PostJsonAsync("/api/devices/bind",
            new BindDeviceRequest(registered, TestPin));
        Assert.Equal(HttpStatusCode.OK, bind.StatusCode);

        // Order creation stamped with the WRONG terminal → rejected up-front.
        var wrongOrder = await counter.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null, null, other));
        Assert.Equal(HttpStatusCode.BadRequest, wrongOrder.StatusCode);
        var wrongOrderBody = await wrongOrder.Content.ReadAsStringAsync();
        Assert.Contains("registered as", wrongOrderBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(registered, wrongOrderBody, StringComparison.Ordinal);

        // Order on the registered terminal → created.
        var order = await (await counter.PostJsonAsync("/api/sales/orders",
            new CreateOrderRequest("Takeaway", null, null, null, null, registered)))
            .ReadAsAsync<OrderDto>();
        await counter.PostJsonAsync($"/api/sales/orders/{order.Id}/lines",
            new AddOrderLineRequest(product.Id, 1, null));

        // Bill-close money path: payment/close both run through
        // RequireOpenBeforeBillAsync, which enforces the device lock. An open
        // session on the registered terminal (opened by this same device) is
        // the legitimate setup…
        await CloseAllOpenSessionsAsync();
        var session = await counter.PostJsonAsync("/api/pos-sessions/open",
            new OpenSessionRequest(registered, 0));
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);

        var withLine = await counter.GetJsonAsync<OrderDto>($"/api/sales/orders/{order.Id}");
        var paid = await counter.PostJsonAsync($"/api/sales/orders/{order.Id}/payments",
            new AddPaymentRequest(withLine!.GrandTotalAmount, "Cash", null, null, null, null));
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        // …but closing while CLAIMING the other register is rejected at the
        // money gate, before any bill is issued.
        var wrongClose = await counter.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill",
            new CloseBillRequest("Pan", null, other));
        Assert.Equal(HttpStatusCode.BadRequest, wrongClose.StatusCode);
        var wrongCloseBody = await wrongClose.Content.ReadAsStringAsync();
        Assert.Contains("registered as", wrongCloseBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(registered, wrongCloseBody, StringComparison.Ordinal);

        // Closing on the registered terminal goes through.
        var closed = await counter.PostJsonAsync($"/api/sales/orders/{order.Id}/close-bill",
            new CloseBillRequest("Pan"));
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var closedOrder = await closed.ReadAsAsync<OrderDto>();
        Assert.Equal("Paid", closedOrder.Status);

        // Payouts follow the same lock: wrong terminal rejected before any
        // journal is posted…
        var wrongPayout = await counter.PostJsonAsync("/api/payouts",
            new CreatePayoutRequest(100m, "device lock test", null, other));
        Assert.Equal(HttpStatusCode.BadRequest, wrongPayout.StatusCode);
        Assert.Contains("registered as", await wrongPayout.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // …registered terminal posts normally.
        var rightPayout = await counter.PostJsonAsync("/api/payouts",
            new CreatePayoutRequest(100m, "device lock test", null, registered));
        Assert.Equal(HttpStatusCode.OK, rightPayout.StatusCode);
    }
}