using System.Net;
using MasterPOS.Application.Appointments;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>Appointment (barber/salon booking) module: manual entry, day
/// listing, overlap guard, status lifecycle and the two report reads.
/// All names/staff carry a unique suffix — the shared test DB keeps rows
/// between runs, so anything reused would collide with yesterday's leftovers.</summary>
[Collection(ApiCollection.Name)]
public class AppointmentTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static CreateAppointmentRequest Slot(
        int startH, int startM, int endH, int endM,
        string client, string service, string? staff, decimal? charge = null)
        => new(Today, new TimeOnly(startH, startM), new TimeOnly(endH, endM),
            client, null, service, staff, charge, null);

    [Fact]
    public async Task Appointment_can_be_created_listed_edited_completed_and_deleted()
    {
        var client = ApiTestFixture.Unique("Ramesh");
        var staff = ApiTestFixture.Unique("Bikram");

        var created = await (await Client.PostJsonAsync("/api/appointments",
            Slot(10, 0, 10, 30, client, "Haircut", staff, 250m)))
            .ReadAsAsync<AppointmentDto>();
        Assert.NotNull(created);
        Assert.Equal("Booked", created!.Status);
        Assert.Equal(250m, created.ChargeAmount);
        Assert.Equal(client, created.ClientName);

        // Day listing: the booking shows up in its date range.
        var list = await Client.GetJsonAsync<List<AppointmentDto>>(
            $"/api/appointments?fromDate={Today:yyyy-MM-dd}&toDate={Today:yyyy-MM-dd}");
        Assert.NotNull(list);
        Assert.Contains(list!, a => a.Id == created.Id);

        // Edit (moves within the same day — self-overlap must be ignored).
        var edited = await (await Client.PutJsonAsync($"/api/appointments/{created.Id}",
            new UpdateAppointmentRequest(Today, new TimeOnly(11, 0), new TimeOnly(11, 30),
                client, "9800000001", "Haircut + Shave", staff, 400m, "with beard")))
            .ReadAsAsync<AppointmentDto>();
        Assert.Equal(new TimeOnly(11, 0), edited!.StartTime);
        Assert.Equal("Haircut + Shave", edited.ServiceName);
        Assert.Equal(400m, edited.ChargeAmount);

        // Status lifecycle: Booked -> Completed; unknown status rejected.
        var completed = await (await Client.PutJsonAsync($"/api/appointments/{created.Id}/status",
            new UpdateAppointmentStatusRequest("Completed"))).ReadAsAsync<AppointmentDto>();
        Assert.Equal("Completed", completed!.Status);

        var badStatus = await Client.PutJsonAsync($"/api/appointments/{created.Id}/status",
            new UpdateAppointmentStatusRequest("Whatever"));
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);

        // Soft delete hides it from reads.
        var delete = await Client.DeleteAsync($"/api/appointments/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var gone = await Client.GetAsync($"/api/appointments/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Overlapping_slot_is_rejected_for_the_same_barber_but_allowed_for_another()
    {
        var staff = ApiTestFixture.Unique("Suraj");
        var otherStaff = ApiTestFixture.Unique("Dipak");
        var clientA = ApiTestFixture.Unique("Anil");

        // Blank-staff bookings bucket together by design, and this shared-DB
        // suite keeps rows between runs — so last run's unnamed 14:00 leftovers
        // would (correctly) block this run's unnamed creates. Free today's
        // unnamed slots first; every other row carries a unique staff name.
        var leftovers = await Client.GetJsonAsync<List<AppointmentDto>>(
            $"/api/appointments?fromDate={Today:yyyy-MM-dd}&toDate={Today:yyyy-MM-dd}&staffName=Unassigned");
        foreach (var old in leftovers!.Where(a => a.Status != "Cancelled"))
            await Client.PutJsonAsync($"/api/appointments/{old.Id}/status",
                new UpdateAppointmentStatusRequest("Cancelled"));

        var first = await (await Client.PostJsonAsync("/api/appointments",
            Slot(9, 0, 10, 0, clientA, "Beard trim", staff))).ReadAsAsync<AppointmentDto>();
        Assert.NotNull(first);

        // Same barber, half-overlapping -> blocked.
        var overlap = await Client.PostJsonAsync("/api/appointments",
            Slot(9, 30, 10, 30, ApiTestFixture.Unique("Balaram"), "Haircut", staff));
        Assert.Equal(HttpStatusCode.BadRequest, overlap.StatusCode);
        var overlapBody = await overlap.Content.ReadAsStringAsync();
        Assert.Contains("already booked", overlapBody, StringComparison.OrdinalIgnoreCase);

        // Different barber may take the very same slot.
        var parallel = await Client.PostJsonAsync("/api/appointments",
            Slot(9, 30, 10, 30, ApiTestFixture.Unique("Chetan"), "Hair colour", otherStaff));
        Assert.Equal(HttpStatusCode.OK, parallel.StatusCode);

        // Blank barber buckets together (single-barber shop): two unnamed
        // bookings may not overlap either.
        var unnamedOne = await Client.PostJsonAsync("/api/appointments",
            Slot(14, 0, 14, 30, ApiTestFixture.Unique("Devi"), "Head massage", null));
        Assert.Equal(HttpStatusCode.OK, unnamedOne.StatusCode);
        var unnamedOverlap = await Client.PostJsonAsync("/api/appointments",
            Slot(14, 15, 14, 45, ApiTestFixture.Unique("Dina"), "Haircut", null));
        Assert.Equal(HttpStatusCode.BadRequest, unnamedOverlap.StatusCode);

        // Cancelling frees the slot for rebooking.
        var cancel = await Client.PutJsonAsync($"/api/appointments/{first!.Id}/status",
            new UpdateAppointmentStatusRequest("Cancelled"));
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var rebooked = await Client.PostJsonAsync("/api/appointments",
            Slot(9, 15, 9, 45, ApiTestFixture.Unique("Farid"), "Haircut", staff));
        Assert.Equal(HttpStatusCode.OK, rebooked.StatusCode);
    }

    [Fact]
    public async Task Booking_validation_rejects_inverted_times_empty_fields_and_negative_charge()
    {
        var staff = ApiTestFixture.Unique("Gopal");

        var inverted = await Client.PostJsonAsync("/api/appointments",
            new CreateAppointmentRequest(Today, new TimeOnly(12, 0), new TimeOnly(11, 30),
                ApiTestFixture.Unique("Hari"), null, "Haircut", staff, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, inverted.StatusCode);

        var noClient = await Client.PostJsonAsync("/api/appointments",
            new CreateAppointmentRequest(Today, new TimeOnly(12, 0), new TimeOnly(12, 30),
                "   ", null, "Haircut", staff, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, noClient.StatusCode);

        var noService = await Client.PostJsonAsync("/api/appointments",
            new CreateAppointmentRequest(Today, new TimeOnly(12, 0), new TimeOnly(12, 30),
                ApiTestFixture.Unique("Ishaan"), null, "", staff, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, noService.StatusCode);

        var negative = await Client.PostJsonAsync("/api/appointments",
            new CreateAppointmentRequest(Today, new TimeOnly(12, 0), new TimeOnly(12, 30),
                ApiTestFixture.Unique("Jaya"), null, "Haircut", staff, -50m, null));
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

        // Reversed date range on the list endpoint.
        var badRange = await Client.GetAsync(
            $"/api/appointments?fromDate={Today:yyyy-MM-dd}&toDate={Today.AddDays(-2):yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);
    }

    [Fact]
    public async Task Reports_reflect_new_bookings_as_deltas()
    {
        var from = Today;
        var to = Today;
        var query = $"fromDate={from:yyyy-MM-dd}&toDate={to:yyyy-MM-dd}";

        var before = await Client.GetJsonAsync<AppointmentSummaryDto>($"/api/appointments/reports/summary?{query}");
        Assert.NotNull(before);

        var staffA = ApiTestFixture.Unique("Kiran");
        var staffB = ApiTestFixture.Unique("Laxmi");
        var client1 = ApiTestFixture.Unique("Manoj");
        var client2 = ApiTestFixture.Unique("Nirmala");
        var client3 = ApiTestFixture.Unique("Om");

        // A completed paid visit, a cancellation, and an open booking.
        var paid = await (await Client.PostJsonAsync("/api/appointments",
            Slot(15, 0, 15, 30, client1, "Haircut + shave", staffA, 300m))).ReadAsAsync<AppointmentDto>();
        Assert.NotNull(paid);
        var done = await Client.PutJsonAsync($"/api/appointments/{paid!.Id}/status",
            new UpdateAppointmentStatusRequest("Completed"));
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);

        var cancelled = await (await Client.PostJsonAsync("/api/appointments",
            Slot(16, 0, 16, 30, client2, "Hair colour", staffB, 800m))).ReadAsAsync<AppointmentDto>();
        Assert.NotNull(cancelled);
        var cancel = await Client.PutJsonAsync($"/api/appointments/{cancelled!.Id}/status",
            new UpdateAppointmentStatusRequest("Cancelled"));
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var open = await (await Client.PostJsonAsync("/api/appointments",
            Slot(17, 0, 17, 30, client3, "Haircut", staffA, 150m))).ReadAsAsync<AppointmentDto>();
        Assert.NotNull(open);

        var after = await Client.GetJsonAsync<AppointmentSummaryDto>($"/api/appointments/reports/summary?{query}");
        Assert.NotNull(after);
        Assert.Equal(before!.Total + 3, after!.Total);
        Assert.Equal(before.Revenue + 300m, after.Revenue); // only Completed carries revenue

        // Counts per status moved exactly as recorded.
        var completedRow = after.ByStatus.Single(s => s.Status == "Completed");
        Assert.Equal(before.ByStatus.Single(s => s.Status == "Completed").Count + 1, completedRow.Count);
        var cancelledRow = after.ByStatus.Single(s => s.Status == "Cancelled");
        Assert.Equal(before.ByStatus.Single(s => s.Status == "Cancelled").Count + 1, cancelledRow.Count);

        // Per-staff rollup: staffA has one completed paid + one open booking.
        var staffARow = after.ByStaff.SingleOrDefault(s => s.StaffName == staffA);
        Assert.NotNull(staffARow);
        Assert.Equal(2, staffARow!.Total);
        Assert.Equal(1, staffARow.Completed);
        Assert.Equal(300m, staffARow.Revenue);

        // Register (detail list) shows the same bookings with sane totals.
        var register = await Client.GetJsonAsync<AppointmentRegisterDto>($"/api/appointments/reports/register?{query}");
        Assert.NotNull(register);
        Assert.Contains(register!.Rows, r => r.ClientName == client1 && r.Status == "Completed" && r.ChargeAmount == 300m);
        Assert.Contains(register.Rows, r => r.ClientName == client2 && r.Status == "Cancelled");
        Assert.Contains(register.Rows, r => r.ClientName == client3 && r.Status == "Booked");
        Assert.Equal(register.Total,
            register.BookedCount + register.CompletedCount + register.CancelledCount + register.NoShowCount);

        // Register filter: only completed rows come back.
        var completedOnly = await Client.GetJsonAsync<AppointmentRegisterDto>(
            $"/api/appointments/reports/register?{query}&status=Completed");
        Assert.NotNull(completedOnly);
        Assert.All(completedOnly!.Rows, r => Assert.Equal("Completed", r.Status));
    }

    [Fact]
    public async Task Options_endpoint_lists_previously_used_services_and_barbers_until_deleted()
    {
        var staff = ApiTestFixture.Unique("OptBarber");
        var service = ApiTestFixture.Unique("OptService");

        var created = await (await Client.PostJsonAsync("/api/appointments",
            Slot(19, 0, 19, 30, ApiTestFixture.Unique("OptClient"), service, staff, 100m)))
            .ReadAsAsync<AppointmentDto>();
        Assert.NotNull(created);

        // Both names are offered for the pick-or-type dropdowns…
        var options = await Client.GetJsonAsync<AppointmentOptionsDto>("/api/appointments/options");
        Assert.NotNull(options);
        Assert.Contains(service, options!.Services);
        Assert.Contains(staff, options.Staff);

        // …and disappear once the only booking using them is deleted.
        var delete = await Client.DeleteAsync($"/api/appointments/{created!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var after = await Client.GetJsonAsync<AppointmentOptionsDto>("/api/appointments/options");
        Assert.NotNull(after);
        Assert.DoesNotContain(service, after!.Services);
        Assert.DoesNotContain(staff, after.Staff);
    }
}
