using MasterPOS.Application.Common;
using MasterPOS.Application.Reports;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Hotel;

/// <summary>Hotel / HMS reports. Room figures come from reservations (the only
/// place nightly rates live); the restaurant side delegates to the POS report
/// service so the two never compute VAT differently.</summary>
public interface IHotelReportService
{
    Task<OccupancyReportDto> GetOccupancyAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<ArrivalsDeparturesReportDto> GetArrivalsDeparturesAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<IReadOnlyList<InHouseRowDto>> GetInHouseAsync(CancellationToken ct = default);

    /// <summary>Passport/visa holders — with <paramref name="from"/>/<paramref name="to"/>
    /// only those who STAYED in the period (an inspection register), without
    /// them the standing list of everyone on file (review F15D).</summary>
    Task<IReadOnlyList<ForeignGuestRowDto>> GetForeignGuestsAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);
    Task<RevenueDepartmentReportDto> GetRevenueByDepartmentAsync(DateOnly from, DateOnly to, decimal vatRate = 13m, CancellationToken ct = default);
    Task<CancellationReportDto> GetCancellationsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<HotelVatSummaryDto> GetVatSummaryAsync(DateOnly from, DateOnly to, decimal vatRate = 13m, CancellationToken ct = default);
}

public class HotelReportService : IHotelReportService
{
    private readonly MasterPosDbContext _db;
    private readonly ICurrentUserContext _currentUser;
    private readonly IReportService _reports;

    public HotelReportService(MasterPosDbContext db, ICurrentUserContext currentUser, IReportService reports)
    {
        _db = db;
        _currentUser = currentUser;
        _reports = reports;
    }

    public async Task<OccupancyReportDto> GetOccupancyAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        (from, to) = Normalize(from, to);

        var availableRooms = await _db.Rooms.CountAsync(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted && r.IsActive, ct);
        var reservations = await LoadOccupancyReservationsAsync(from, to, ct);

        var rows = new List<OccupancyRowDto>();
        var totalOccupied = 0;
        var totalAvailable = 0;
        decimal totalRevenue = 0m;

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var active = reservations.Where(r => r.ArrivalDate <= date && date < r.DepartureDate).ToList();
            var occupied = active.Sum(r => r.Rooms.Count);
            var revenue = active.Sum(r => r.Rooms.Sum(rr => rr.NightlyRate));
            rows.Add(new OccupancyRowDto(
                date, availableRooms, occupied, Percent(occupied, availableRooms), revenue,
                occupied > 0 ? Math.Round(revenue / occupied, 2) : 0m,
                availableRooms > 0 ? Math.Round(revenue / availableRooms, 2) : 0m));
            totalOccupied += occupied;
            totalAvailable += availableRooms;
            totalRevenue += revenue;
        }

        return new OccupancyReportDto(
            from, to, totalAvailable, totalOccupied, Percent(totalOccupied, totalAvailable), totalRevenue,
            totalOccupied > 0 ? Math.Round(totalRevenue / totalOccupied, 2) : 0m,
            totalAvailable > 0 ? Math.Round(totalRevenue / totalAvailable, 2) : 0m,
            rows);
    }

    public async Task<ArrivalsDeparturesReportDto> GetArrivalsDeparturesAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        (from, to) = Normalize(from, to);

        var arrivals = await _db.Reservations.Include(r => r.Rooms)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && r.ArrivalDate >= from && r.ArrivalDate <= to
                && r.Status != ReservationStatus.Cancelled && r.Status != ReservationStatus.NoShow)
            .OrderBy(r => r.ArrivalDate).ThenBy(r => r.ReservationNumber)
            .ToListAsync(ct);

        var departures = await _db.Reservations.Include(r => r.Rooms)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && r.DepartureDate >= from && r.DepartureDate <= to
                && r.Status != ReservationStatus.Cancelled)
            .OrderBy(r => r.DepartureDate).ThenBy(r => r.ReservationNumber)
            .ToListAsync(ct);

        return new ArrivalsDeparturesReportDto(from, to, arrivals.Count, departures.Count,
            arrivals.Select(ToReservationRow).ToList(), departures.Select(ToReservationRow).ToList());
    }

    public async Task<IReadOnlyList<InHouseRowDto>> GetInHouseAsync(CancellationToken ct = default)
    {
        var stays = await _db.RoomStays
            .Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted && st.Status == RoomStayStatus.InHouse)
            .OrderBy(st => st.ExpectedCheckOut)
            .ToListAsync(ct);

        var roomIds = stays.Select(s => s.RoomId).Distinct().ToList();
        var rooms = await _db.Rooms.Include(r => r.RoomType)
            .Where(r => r.CompanyId == _currentUser.CompanyId && roomIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, ct);

        return stays.Select(st =>
        {
            rooms.TryGetValue(st.RoomId, out var room);
            var checkInDate = DateOnly.FromDateTime(st.CheckInAtUtc);
            return new InHouseRowDto(
                room?.RoomNumber ?? "",
                room?.RoomType?.Name ?? "",
                st.GuestName,
                st.CheckInAtUtc,
                st.ExpectedCheckOut,
                Math.Max(0, st.ExpectedCheckOut.DayNumber - checkInDate.DayNumber));
        }).ToList();
    }

    public async Task<IReadOnlyList<ForeignGuestRowDto>> GetForeignGuestsAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var q = _db.Guests
            .Where(g => g.CompanyId == _currentUser.CompanyId && !g.IsDeleted
                && (g.IdType == GuestIdType.Passport || g.VisaNumber != null || g.VisaType != null));

        if (from.HasValue || to.HasValue)
        {
            // Filter to guests with a STAY overlapping the period — the register
            // an inspection asks for ("who stayed between X and Y"), not just
            // everyone who ever had a passport on file (review F15D).
            var stayGuestIds = await _db.RoomStays
                .Where(st => st.CompanyId == _currentUser.CompanyId && !st.IsDeleted
                    && (!to.HasValue || st.CheckInAtUtc < to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue))
                    && (!from.HasValue || st.ExpectedCheckOut > from.Value))
                .Select(st => st.GuestId)
                .Distinct()
                .ToListAsync(ct);
            q = q.Where(g => stayGuestIds.Contains(g.Id));
        }

        var guests = await q.OrderBy(g => g.GuestName).ToListAsync(ct);

        return guests.Select(g => new ForeignGuestRowDto(
            g.GuestName, g.Nationality, g.IdType?.ToString(), g.IdNumber,
            g.VisaType, g.VisaNumber, g.VisaExpiry, g.Phone, g.Company)).ToList();
    }

    public async Task<RevenueDepartmentReportDto> GetRevenueByDepartmentAsync(DateOnly from, DateOnly to, decimal vatRate = 13m, CancellationToken ct = default)
    {
        (from, to) = Normalize(from, to);

        var roomRevenue = await RoomRevenueAsync(from, to, ct);
        var roomVat = Math.Round(roomRevenue * vatRate / 100m, 2);
        var sales = await _reports.GetSalesSummaryAsync(from, to, null, ct);
        var restaurantNet = sales.SubTotal - sales.Discount;
        var restaurantGross = restaurantNet + sales.Vat;
        var folio = await FolioOtherRevenueAsync(from, to, ct);

        var rows = new List<DepartmentRevenueRowDto>
        {
            new("Rooms", roomRevenue, roomVat, roomRevenue + roomVat),
            new("Restaurant & Bar", restaurantNet, sales.Vat, restaurantGross),
        };

        // One row per folio charge type that actually moved money in the
        // period — laundry/service/other/manual-restaurant billed to the room
        // used to appear in NO report (review F6 / 1.7). Zero types are
        // omitted so a hotel without laundry sees no laundry row.
        foreach (var type in FolioRowOrder)
        {
            if (!folio.TryGetValue(type, out var net) || net == 0m) continue;
            var vat = Math.Round(net * vatRate / 100m, 2);
            rows.Add(new DepartmentRevenueRowDto($"{type} (folio)", net, vat, net + vat));
        }

        return new RevenueDepartmentReportDto(from, to, vatRate,
            rows.Sum(r => r.NetRevenue), rows.Sum(r => r.Vat), rows.Sum(r => r.GrossRevenue), rows);
    }

    public async Task<CancellationReportDto> GetCancellationsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        (from, to) = Normalize(from, to);

        var list = await _db.Reservations.Include(r => r.Rooms)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && r.ArrivalDate >= from && r.ArrivalDate <= to
                && (r.Status == ReservationStatus.Cancelled || r.Status == ReservationStatus.NoShow))
            .OrderBy(r => r.ArrivalDate).ThenBy(r => r.ReservationNumber)
            .ToListAsync(ct);

        var rows = list.Select(r => new CancellationRowDto(
            r.ReservationNumber, r.GuestName, r.ArrivalDate, r.DepartureDate,
            r.Status.ToString(), r.Source.ToString(), r.CompanyOrAgent, r.Rooms.Count)).ToList();

        return new CancellationReportDto(from, to, rows.Count, rows);
    }

    public async Task<HotelVatSummaryDto> GetVatSummaryAsync(DateOnly from, DateOnly to, decimal vatRate = 13m, CancellationToken ct = default)
    {
        (from, to) = Normalize(from, to);

        var roomNet = await RoomRevenueAsync(from, to, ct);
        var roomVat = Math.Round(roomNet * vatRate / 100m, 2);
        var sales = await _reports.GetSalesSummaryAsync(from, to, null, ct);
        var restaurantNet = sales.SubTotal - sales.Discount;
        var folio = await FolioOtherRevenueAsync(from, to, ct);
        var folioNet = Math.Round(folio.Values.Sum(), 2);
        var folioVat = Math.Round(folioNet * vatRate / 100m, 2);

        return new HotelVatSummaryDto(from, to, vatRate,
            roomNet, roomVat, restaurantNet, sales.Vat,
            folioNet, folioVat,
            roomNet + restaurantNet + folioNet, roomVat + sales.Vat + folioVat);
    }

    // ---- helpers ----------------------------------------------------------

    /// <summary>Display order for the folio rows in Revenue by Department.</summary>
    private static readonly FolioChargeType[] FolioRowOrder =
        { FolioChargeType.Laundry, FolioChargeType.Service, FolioChargeType.Restaurant, FolioChargeType.Other };

    /// <summary>Manual guest-folio charges (Laundry / Service / Other /
    /// Restaurant posted on the bill) for the period — revenue that appeared
    /// in NO report before (review F6 / Round-1 1.7: the VAT summary and
    /// Revenue by Department both under-reported for IRD filing).
    ///
    /// Two exclusions keep every rupee counted exactly once:
    /// <c>SourceOrderId != null</c> charges ARE the POS sale already counted
    /// in "Restaurant & Bar" (the room-charge mirror), and Room charges are
    /// already the Rooms row (room revenue accrues from reservations).
    /// Negatives (voids / reversals) count too, so the figure is the true net
    /// posted in the period. <c>PostedAtUtc</c> is the only date these rows
    /// reliably carry — the Add-charge form does not set BusinessDate.</summary>
    private async Task<Dictionary<FolioChargeType, decimal>> FolioOtherRevenueAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var lo = from.ToDateTime(TimeOnly.MinValue);
        var hi = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var charges = await _db.FolioCharges
            .Where(c => c.CompanyId == _currentUser.CompanyId && !c.IsDeleted
                && c.SourceOrderId == null
                && c.ChargeType != FolioChargeType.Room
                && c.PostedAtUtc >= lo && c.PostedAtUtc < hi)
            .GroupBy(c => c.ChargeType)
            .Select(g => new { Type = g.Key, Net = g.Sum(c => c.Amount) })
            .ToListAsync(ct);
        return charges.ToDictionary(x => x.Type, x => x.Net);
    }

    private (DateOnly From, DateOnly To) Normalize(DateOnly from, DateOnly to)
    {
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 400) to = from.AddDays(400);
        return (from, to);
    }

    private Task<List<Reservation>> LoadOccupancyReservationsAsync(DateOnly from, DateOnly to, CancellationToken ct)
        => _db.Reservations.Include(r => r.Rooms)
            .Where(r => r.CompanyId == _currentUser.CompanyId && !r.IsDeleted
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.CheckedIn || r.Status == ReservationStatus.CheckedOut)
                && r.ArrivalDate <= to && r.DepartureDate > from)
            .ToListAsync(ct);

    private async Task<decimal> RoomRevenueAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var reservations = await LoadOccupancyReservationsAsync(from, to, ct);
        decimal total = 0m;
        foreach (var r in reservations)
        {
            var lo = r.ArrivalDate > from ? r.ArrivalDate : from;
            var hi = r.DepartureDate.AddDays(-1) < to ? r.DepartureDate.AddDays(-1) : to;
            var nights = hi.DayNumber - lo.DayNumber + 1;
            if (nights <= 0) continue;
            total += nights * r.Rooms.Sum(rr => rr.NightlyRate);
        }
        return Math.Round(total, 2);
    }

    private static decimal Percent(int value, int total)
        => total > 0 ? Math.Round((decimal)value / total * 100m, 2) : 0m;

    private static ReservationReportRowDto ToReservationRow(Reservation r) => new(
        r.ReservationNumber, r.GuestName, r.ArrivalDate, r.DepartureDate,
        Math.Max(0, r.DepartureDate.DayNumber - r.ArrivalDate.DayNumber),
        r.Rooms.Count, r.Status.ToString(), r.Source.ToString(), r.CompanyOrAgent);
}
