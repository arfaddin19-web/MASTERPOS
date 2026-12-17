#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MasterPOS.Application.Accounting;
using MasterPOS.Application.Common;
using MasterPOS.Application.Inventory;
using MasterPOS.Application.Masters;
using MasterPOS.Application.Utility;
using MasterPOS.Domain.Accounting;
using MasterPOS.Domain.Common;
using MasterPOS.Domain.Core;
using MasterPOS.Domain.Inventory;
using MasterPOS.Domain.Masters;
using MasterPOS.Domain.Sales;
using MasterPOS.Domain.Workforce;
using MasterPOS.Application.Hotel;
using MasterPOS.Domain.Hotel;
using MasterPOS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MasterPOS.Application.Sales;

public class OrderService : IOrderService
{
	private readonly MasterPosDbContext _db;

	private readonly ICurrentUserContext _currentUser;

	private readonly IAuditLogger _auditLogger;

	private readonly IBusinessDayService _businessDays;

	private readonly ICbmsService _cbms;

	private readonly IPosSessionService _sessions;

	private readonly ILoyaltySettingsService _loyaltySettings;

	private readonly IDeviceBindingService _devices;

	private readonly IStockValueService _stockValue;

	private readonly IHotelFolioService _hotelFolios;

	public OrderService(MasterPosDbContext db, ICurrentUserContext currentUser, IAuditLogger auditLogger, IBusinessDayService businessDays, ICbmsService cbms, IPosSessionService sessions, ILoyaltySettingsService loyaltySettings, IDeviceBindingService devices, IStockValueService stockValue, IHotelFolioService hotelFolios)
	{
		_db = db;
		_currentUser = currentUser;
		_auditLogger = auditLogger;
		_businessDays = businessDays;
		_cbms = cbms;
		_sessions = sessions;
		_loyaltySettings = loyaltySettings;
		_devices = devices;
		_stockValue = stockValue;
		_hotelFolios = hotelFolios;
	}

	public async Task<OrderDto> CreateAsync(CreateOrderRequest request, CancellationToken ct = default(CancellationToken))
	{
		// Device lock first: a browser registered to Counter 2 can't even open
		// an order as Counter 1 (no header / no binding → no-op).
		await _devices.EnforceAsync(request.TerminalName, ct);
		if (!Enum.TryParse<OrderType>(request.OrderType, ignoreCase: true, out var orderType))
		{
			throw new AppException("Unknown order type '" + request.OrderType + "'.");
		}
		Guid branchId = _currentUser.BranchId ?? throw new AppException("Your account has no default branch assigned.");
		await _businessDays.EnsureDateOpenAsync(_currentUser.CompanyId, branchId, DateOnly.FromDateTime(DateTime.UtcNow), "New bills", ct);
		DiningTable table = null;
		Guid? tableId = request.TableId;
		Guid tableId2 = default;
		int num;
		if (tableId.HasValue)
		{
			tableId2 = tableId.GetValueOrDefault();
			num = 1;
		}
		else
		{
			num = 0;
		}
		if (num != 0)
		{
			table = (await _db.DiningTables.SingleOrDefaultAsync((DiningTable t) => t.Id == tableId2 && t.CompanyId == _currentUser.CompanyId && !t.IsDeleted, ct)) ?? throw new AppException("The selected table does not exist.");
			if (table.Status != DiningTableStatus.Vacant)
			{
				throw new AppException("Table " + table.TableNumber + " is not vacant.");
			}
		}
		tableId = request.CustomerId;
		Guid customerId = default;
		int num2;
		if (tableId.HasValue)
		{
			customerId = tableId.GetValueOrDefault();
			num2 = 1;
		}
		else
		{
			num2 = 0;
		}
		bool flag = (byte)num2 != 0;
		bool flag2 = flag;
		if (flag2)
		{
			flag2 = !(await _db.Parties.AnyAsync((Party p) => p.Id == customerId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct));
		}
		if (flag2)
		{
			throw new AppException("The selected customer does not exist.");
		}
		if (orderType == OrderType.DineIn || request.TableId.HasValue)
		{
			await EnsureDiningFeatureAsync(ct);
		}
		Order order = new Order
		{
			CompanyId = _currentUser.CompanyId,
			BranchId = branchId
		};
		Order order2 = order;
		order2.OrderNumber = await GenerateOrderNumberAsync(ct);
		order.OrderType = orderType;
		order.TableId = request.TableId;
		order.GuestCount = request.GuestCount;
		order.CustomerId = request.CustomerId;
		order.Note = request.Note;
		order.TerminalName = request.TerminalName;
		order.CashierUserId = _currentUser.UserId;
		order.Status = OrderStatus.Open;
		Order order3 = order;
		_db.Orders.Add(order3);
		if (table != null)
		{
			table.Status = DiningTableStatus.Occupied;
		}
		await _db.SaveChangesAsync(ct);
		return ToDto(await GetOwnedOrderAsync(order3.Id, ct));
	}

	public async Task<OrderDto> GetAsync(Guid id, CancellationToken ct = default(CancellationToken))
	{
		return ToDto(await GetOwnedOrderAsync(id, ct));
	}

	public async Task<IReadOnlyList<OrderDto>> ListOpenAsync(CancellationToken ct = default(CancellationToken))
	{
		List<Order> orders = await (from o in _db.Orders.AsNoTracking()
			where o.CompanyId == _currentUser.CompanyId && !o.IsDeleted && (int)o.Status != 2 && (int)o.Status != 3
			// Multi-branch: an open order belongs to the branch that opened it,
			// so one counter never sees another location's bills. Null branch
			// (no switcher header and no login default) stays unscoped, which
			// keeps single-branch installs byte-for-byte identical.
			where _currentUser.BranchId == null || o.BranchId == _currentUser.BranchId
			// An ONLINE order is invisible until the money arrives. The
			// Fonepay/eSewa PRN has to reference an order that already exists,
			// so creating it before payment is unavoidable -- but showing it on
			// the open-orders list before it was paid put unpaid bills in front
			// of the counter (reported: an order placed with Fonepay, QR never
			// scanned, sitting in POS as PartiallyPaid). Cash is collected on
			// delivery and must show straight away, so only a NON-cash method
			// still awaiting payment is excluded.
			//
			// Both halves of "awaiting payment" are checked: the website's own
			// PaymentStatus (it may read Paid while the counter has tendered it
			// as cash) AND the absence of any tendered payment, because a bill
			// with money against it must be visible however the site's status
			// reads. Once either says paid, the order joins the list like any
			// other.
			where !((from w in _db.WebOrders
				where w.OrderId == o.Id
				      && w.PaymentMethod != null
				      && w.PaymentMethod != WebPaymentMethod.Cash
				      && w.PaymentStatus != WebPaymentStatus.Paid
				      && !_db.OrderPayments.Any(p => p.OrderId == o.Id && !p.IsDeleted)
				select w).Any())
			orderby o.OpenedAtUtc descending
			select o).ToListAsync(ct);
		List<Guid> orderIds = orders.Select((Order o) => o.Id).ToList();
		if (orderIds.Count == 0)
		{
			return Array.Empty<OrderDto>();
		}
		List<OrderLine> lines = await (from l in _db.OrderLines.AsNoTracking().Include((OrderLine l) => l.Product).ThenInclude((Product p) => p.Unit)
			where !l.IsDeleted && orderIds.Contains(l.OrderId)
			select l).ToListAsync(ct);
		List<OrderPayment> payments = await (from p in _db.OrderPayments.AsNoTracking()
			where !p.IsDeleted && orderIds.Contains(p.OrderId)
			select p).ToListAsync(ct);
		List<Guid> tableIds = (from o in orders
			where o.TableId.HasValue
			select o.TableId.Value).Distinct().ToList();
		List<DiningTable> list = ((tableIds.Count != 0) ? (await (from t in _db.DiningTables.AsNoTracking()
			where tableIds.Contains(t.Id)
			select t).ToListAsync(ct)) : new List<DiningTable>());
		List<DiningTable> tables = list;
		List<Guid> customerIds = (from o in orders
			where o.CustomerId.HasValue
			select o.CustomerId.Value).Distinct().ToList();
		List<Party> list2 = ((customerIds.Count != 0) ? (await (from p in _db.Parties.AsNoTracking()
			where customerIds.Contains(p.Id)
			select p).ToListAsync(ct)) : new List<Party>());
		List<Party> customers = list2;
		Dictionary<Guid, DiningTable> tableLookup = tables.ToDictionary((DiningTable t) => t.Id);
		Dictionary<Guid, Party> customerLookup = customers.ToDictionary((Party c) => c.Id);
		ILookup<Guid, OrderLine> linesByOrder = lines.ToLookup((OrderLine l) => l.OrderId);
		ILookup<Guid, OrderPayment> paymentsByOrder = payments.ToLookup((OrderPayment p) => p.OrderId);
		return orders.Select((Order o) => ToDto(o, tableLookup, customerLookup, linesByOrder, paymentsByOrder)).ToList();
	}

	public async Task<OrderDto> AddLineAsync(Guid orderId, AddOrderLineRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		if (request.Quantity <= 0m)
		{
			throw new AppException("Quantity must be greater than zero.");
		}
		Product product = (await _db.Products.SingleOrDefaultAsync((Product p) => p.Id == request.ProductId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct)) ?? throw new AppException("The selected product does not exist.");
		ProductType productType = product.ProductType;
		if ((uint)(productType - 2) <= 1u)
		{
			throw new AppException($"'{product.Name}' is a {product.ProductType} item — it can't be sold.");
		}
		if (!product.TrackInPos)
		{
			throw new AppException("'" + product.Name + "' is not enabled for POS.");
		}
		if (!product.IsActive)
		{
			throw new AppException("'" + product.Name + "' is inactive.");
		}
		// UnitPrice defaults to the shelf price. The website's delivery-charge
		// line passes an explicit amount (the zone's fee, computed server-side
		// from the area the customer picked); every other caller sends null and
		// prices exactly as before.
		var unitPrice = request.UnitPrice ?? product.SalePrice;
		if (unitPrice < 0m)
			throw new AppException("Price cannot be negative.");

		OrderLine line = new OrderLine
		{
			OrderId = order.Id,
			ProductId = product.Id,
			Quantity = request.Quantity,
			UnitPrice = unitPrice,
			Note = request.Note,
			KotStation = product.KotStation,
			KotStatus = KotLineStatus.Pending,
			LineTotalAmount = request.Quantity * unitPrice
		};
		_db.OrderLines.Add(line);
		await _db.SaveChangesAsync(ct);
		await AutoApplyBestOfferAsync(order, ct);
		await RecalculateTotalsAsync(orderId, ct);
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	public async Task<OrderDto> UpdateLineAsync(Guid orderId, Guid lineId, UpdateOrderLineRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		if (request.Quantity <= 0m)
		{
			throw new AppException("Quantity must be greater than zero.");
		}
		OrderLine line = order.Lines.SingleOrDefault((OrderLine l) => l.Id == lineId) ?? throw new AppException("Order line not found.");
		string reason = request.Reason?.Trim();
		if (IsKitchenReleased(line) && request.Quantity != line.Quantity)
		{
			// Released means the food has left the pass: the POS can no longer
			// take any off it, and it can't add more either — the kitchen already
			// counted this line out. Remarks alone are still fine.
			throw new AppException("'" + line.Product.Name + "' has already been released by the kitchen — its quantity can't be changed. Ask the kitchen to re-open it.");
		}
		if (line.KotStatus != KotLineStatus.Pending && request.Quantity < line.Quantity && string.IsNullOrWhiteSpace(reason))
		{
			throw new AppException("A reason is required to reduce the quantity of an item already sent to the kitchen.");
		}
		if (!string.IsNullOrWhiteSpace(reason))
		{
			line.CancelReason = reason;
		}
		line.Quantity = request.Quantity;
		line.Note = request.Note;
		line.LineTotalAmount = request.Quantity * line.UnitPrice;
		await _db.SaveChangesAsync(ct);
		await AutoApplyBestOfferAsync(order, ct);
		await RecalculateTotalsAsync(orderId, ct);
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	public async Task<OrderDto> UpdateNoteAsync(Guid orderId, UpdateOrderNoteRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		order.Note = request.Note?.Trim();
		await _db.SaveChangesAsync(ct);
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	public async Task<OrderDto> RemoveLineAsync(Guid orderId, Guid lineId, RemoveLineRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		OrderLine line = order.Lines.SingleOrDefault((OrderLine l) => l.Id == lineId) ?? throw new AppException("Order line not found.");
		string reason = request.Reason?.Trim();
		if (IsKitchenReleased(line))
		{
			// Released by the kitchen — the item has physically left the pass, so
			// it can no longer be taken off the bill at the POS.
			throw new AppException("'" + line.Product.Name + "' has already been released by the kitchen — it can't be cancelled. Ask the kitchen to re-open it.");
		}
		if (line.KotStatus != KotLineStatus.Pending && string.IsNullOrWhiteSpace(reason))
		{
			throw new AppException("A reason is required to remove an item already sent to the kitchen.");
		}
		if (!string.IsNullOrWhiteSpace(reason))
		{
			line.CancelReason = reason;
		}
		line.IsDeleted = true;
		await _db.SaveChangesAsync(ct);
		await AutoApplyBestOfferAsync(order, ct);
		await RecalculateTotalsAsync(orderId, ct);
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	public async Task<OrderDto> ApplyDiscountOfferAsync(Guid orderId, ApplyDiscountOfferRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		DiscountOffer offer = (await _db.DiscountOffers.SingleOrDefaultAsync((DiscountOffer o) => o.Id == request.DiscountOfferId && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct)) ?? throw new AppException("The selected discount offer does not exist.");
		if (!offer.IsActive)
		{
			throw new AppException("'" + offer.Name + "' is not active.");
		}
		DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
		DateOnly? validFrom = offer.ValidFrom;
		DateOnly from = default;
		int num;
		if (validFrom.HasValue)
		{
			from = validFrom.GetValueOrDefault();
			num = ((today < from) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		if (num != 0)
		{
			throw new AppException($"'{offer.Name}' isn't valid until {from:yyyy-MM-dd}.");
		}
		validFrom = offer.ValidTo;
		DateOnly to = default;
		int num2;
		if (validFrom.HasValue)
		{
			to = validFrom.GetValueOrDefault();
			num2 = ((today > to) ? 1 : 0);
		}
		else
		{
			num2 = 0;
		}
		if (num2 != 0)
		{
			throw new AppException($"'{offer.Name}' expired on {to:yyyy-MM-dd}.");
		}
		TimeOnly? dailyStartTime = offer.DailyStartTime;
		TimeOnly start = default;
		TimeOnly end = default;
		int num3;
		if (dailyStartTime.HasValue)
		{
			start = dailyStartTime.GetValueOrDefault();
			dailyStartTime = offer.DailyEndTime;
			if (dailyStartTime.HasValue)
			{
				end = dailyStartTime.GetValueOrDefault();
				num3 = 1;
			}
			else
			{
				num3 = 0;
			}
		}
		else
		{
			num3 = 0;
		}
		if (num3 != 0)
		{
			TimeOnly now = TimeOnly.FromDateTime(DateTime.Now);
			if (now < start)
			{
				throw new AppException($"'{offer.Name}' starts daily at {start:hh\\:mm}.");
			}
			if (now >= end)
			{
				throw new AppException($"'{offer.Name}' ended for today at {end:hh\\:mm}.");
			}
		}
		List<OrderLine> eligibleLines = await InScopeLinesAsync(order, offer, ct);
		if (eligibleLines.Count == 0)
		{
			throw new AppException("'" + offer.Name + "' doesn't apply to any item on this bill.");
		}
		order.DiscountManagedByUser = true;
		order.DiscountOfferId = offer.Id;
		order.DiscountOfferName = offer.Name;
		return await SetDiscountAsync(order, offer.DiscountType, offer.Value, eligibleLines, ct);
	}

	public async Task<OrderDto> ApplyManualDiscountAsync(Guid orderId, ApplyManualDiscountRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		if (!Enum.TryParse<DiscountType>(request.DiscountType, ignoreCase: true, out var type))
		{
			throw new AppException("Unknown discount type '" + request.DiscountType + "'.");
		}
		if (request.Value <= 0m)
		{
			throw new AppException("Value must be greater than zero.");
		}
		if (type == DiscountType.Percent && request.Value > 100m)
		{
			throw new AppException("A Percent discount can't exceed 100.");
		}
		order.DiscountManagedByUser = true;
		order.DiscountOfferId = null;
		order.DiscountOfferName = null;
		return await SetDiscountAsync(order, type, request.Value, order.Lines.Where((OrderLine l) => !l.IsDeleted).ToList(), ct);
	}

	public async Task<OrderDto> ClearDiscountAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		order.DiscountAmount = 0m;
		order.DiscountOfferId = null;
		order.DiscountOfferName = null;
		order.DiscountManagedByUser = true;
		await _db.SaveChangesAsync(ct);
		await RecalculateTotalsAsync(orderId, ct);
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	private async Task AutoApplyBestOfferAsync(Order order, CancellationToken ct)
	{
		if (order.DiscountManagedByUser || order.Status != OrderStatus.Open || (!order.DiscountOfferId.HasValue && order.DiscountAmount > 0m))
		{
			return;
		}
		List<DiscountOffer> offers = await _db.DiscountOffers.Where((DiscountOffer o) => o.CompanyId == _currentUser.CompanyId && !o.IsDeleted && o.IsActive).ToListAsync(ct);
		DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
		TimeOnly now = TimeOnly.FromDateTime(DateTime.Now);
		DiscountOffer best = null;
		List<OrderLine> bestLines = null;
		decimal bestDiscount = 0m;
		TimeOnly start = default;
		TimeOnly end = default;
		foreach (DiscountOffer offer in offers)
		{
			DateOnly? validFrom = offer.ValidFrom;
			int num;
			if (validFrom.HasValue)
			{
				DateOnly from = validFrom.GetValueOrDefault();
				num = ((today < from) ? 1 : 0);
			}
			else
			{
				num = 0;
			}
			if (num != 0)
			{
				continue;
			}
			validFrom = offer.ValidTo;
			int num2;
			if (validFrom.HasValue)
			{
				DateOnly to = validFrom.GetValueOrDefault();
				num2 = ((today > to) ? 1 : 0);
			}
			else
			{
				num2 = 0;
			}
			if (num2 != 0)
			{
				continue;
			}
			TimeOnly? dailyStartTime = offer.DailyStartTime;
			int num3;
			if (dailyStartTime.HasValue)
			{
				start = dailyStartTime.GetValueOrDefault();
				dailyStartTime = offer.DailyEndTime;
				if (dailyStartTime.HasValue)
				{
					end = dailyStartTime.GetValueOrDefault();
					num3 = 1;
				}
				else
				{
					num3 = 0;
				}
			}
			else
			{
				num3 = 0;
			}
			if (num3 != 0 && (now < start || now >= end))
			{
				continue;
			}
			List<OrderLine> eligible = await InScopeLinesAsync(order, offer, ct);
			if (eligible.Count == 0)
			{
				continue;
			}
			decimal subTotal = eligible.Sum((OrderLine l) => l.LineTotalAmount);
			if (!(subTotal <= 0m))
			{
				decimal amount = ((offer.DiscountType == DiscountType.Percent) ? Math.Round(subTotal * offer.Value / 100m, 2) : Math.Min(offer.Value, subTotal));
				if (amount > bestDiscount)
				{
					bestDiscount = amount;
					best = offer;
					bestLines = eligible;
				}
				start = default;
				end = default;
			}
		}
		if (best == null || bestLines == null || bestLines.Count == 0)
		{
			if (order.DiscountOfferId.HasValue)
			{
				order.DiscountAmount = 0m;
				order.DiscountOfferId = null;
				order.DiscountOfferName = null;
				await _db.SaveChangesAsync(ct);
			}
		}
		else
		{
			order.DiscountOfferId = best.Id;
			order.DiscountOfferName = best.Name;
			await SetDiscountAsync(order, best.DiscountType, best.Value, bestLines, ct);
		}
	}

	private async Task<OrderDto> SetDiscountAsync(Order order, DiscountType type, decimal value, List<OrderLine> eligibleLines, CancellationToken ct)
	{
		decimal subTotal = eligibleLines.Sum((OrderLine l) => l.LineTotalAmount);
		if (subTotal <= 0m)
		{
			throw new AppException("Add at least one item before applying a discount.");
		}
		order.DiscountAmount = ((type == DiscountType.Percent) ? Math.Round(subTotal * value / 100m, 2) : Math.Min(value, subTotal));
		await _db.SaveChangesAsync(ct);
		await RecalculateTotalsAsync(order.Id, ct);
		return ToDto(await GetOwnedOrderAsync(order.Id, ct));
	}

	private async Task<List<OrderLine>> InScopeLinesAsync(Order order, DiscountOffer offer, CancellationToken ct)
	{
		List<OrderLine> lines = order.Lines.Where((OrderLine l) => !l.IsDeleted).ToList();
		if (offer.ApplyToAllProducts)
		{
			return lines;
		}
		List<Guid> offerProductIds = await (from x in _db.OfferProducts
			where x.OfferId == offer.Id
			select x.ProductId).ToListAsync(ct);
		List<Guid> offerGroupIds = await (from x in _db.OfferProductGroups
			where x.OfferId == offer.Id
			select x.ProductGroupId).ToListAsync(ct);
		List<Guid> productIds = lines.Select((OrderLine l) => l.ProductId).Distinct().ToList();
		HashSet<Guid> inScope = (from p in await (from p in _db.Products
				where productIds.Contains(p.Id)
				select new { p.Id, p.GroupId }).ToListAsync(ct)
			where offerProductIds.Contains(p.Id) || (p.GroupId.HasValue && offerGroupIds.Contains(p.GroupId.Value))
			select p.Id).ToHashSet();
		return lines.Where((OrderLine l) => inScope.Contains(l.ProductId)).ToList();
	}

	public async Task<IReadOnlyList<KotPrintResultDto>> PrintKotAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		List<OrderLine> pendingLines = order.Lines.Where((OrderLine l) => l.KotStatus == KotLineStatus.Pending && l.KotStation.HasValue).ToList();
		if (pendingLines.Count == 0)
		{
			throw new AppException("Nothing new to send to the kitchen/bar.");
		}
		List<KotPrintResultDto> results = new List<KotPrintResultDto>();
		Dictionary<KotTicketKind, int> sequences = new Dictionary<KotTicketKind, int>();
		foreach (IGrouping<KotStation, OrderLine> group in from l in pendingLines
			group l by l.KotStation.Value)
		{
			bool isReprint = await _db.KotPrintLogs.AnyAsync((KotPrintLog k) => k.OrderId == orderId && (int)k.Station == (int)group.Key, ct);
			_db.KotPrintLogs.Add(new KotPrintLog
			{
				OrderId = orderId,
				Station = group.Key,
				PrintedByUserId = _currentUser.UserId,
				IsReprint = isReprint
			});
			KotTicket ticket = await AddKotTicketAsync(order, group.ToList(), isReprint, sequences, ct);
			foreach (OrderLine line in group)
			{
				line.KotStatus = KotLineStatus.Sent;
			}
			results.Add(new KotPrintResultDto(group.Key.ToString(), group.Count(), isReprint, ticket.TicketNumber));
		}
		await _db.SaveChangesAsync(ct);
		return results;
	}

	public async Task<IReadOnlyList<KotPrintResultDto>> ReprintKotAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		List<OrderLine> printableLines = order.Lines.Where((OrderLine l) => l.KotStation.HasValue).ToList();
		if (printableLines.Count == 0)
		{
			throw new AppException("Nothing to reprint — this order has no kitchen/bar lines.");
		}
		List<KotPrintResultDto> results = new List<KotPrintResultDto>();
		Dictionary<KotTicketKind, int> sequences = new Dictionary<KotTicketKind, int>();
		foreach (IGrouping<KotStation, OrderLine> group in from l in printableLines
			group l by l.KotStation.Value)
		{
			_db.KotPrintLogs.Add(new KotPrintLog
			{
				OrderId = orderId,
				Station = group.Key,
				PrintedByUserId = _currentUser.UserId,
				IsReprint = true
			});
			KotTicket ticket = await AddKotTicketAsync(order, group.ToList(), isReprint: true, sequences, ct);
			foreach (OrderLine line in group)
			{
				if (line.KotStatus == KotLineStatus.Pending)
				{
					line.KotStatus = KotLineStatus.Sent;
				}
			}
			results.Add(new KotPrintResultDto(group.Key.ToString(), group.Count(), IsReprint: true, ticket.TicketNumber));
		}
		await _db.SaveChangesAsync(ct);
		return results;
	}

	/// <summary>Creates the immutable ticket snapshot for one station group.
	/// The ticket number carries the order's internal number plus a per-kind
	/// sequence, e.g. KOT-ORD-10108-2 (a second kitchen punch) or
	/// BOT-ORD-10108-1.</summary>
	private async Task<KotTicket> AddKotTicketAsync(Order order, List<OrderLine> lines, bool isReprint,
		Dictionary<KotTicketKind, int> sequences, CancellationToken ct)
	{
		KotStation station = lines[0].KotStation!.Value;
		KotTicketKind kind = station == KotStation.Bar ? KotTicketKind.Bot : KotTicketKind.Kot;
		if (!sequences.TryGetValue(kind, out int sequence))
		{
			sequence = await _db.KotTickets.CountAsync((KotTicket t) => t.OrderId == order.Id && (int)t.Kind == (int)kind, ct) + 1;
		}
		sequences[kind] = sequence + 1;
		KotTicket ticket = new KotTicket
		{
			CompanyId = _currentUser.CompanyId,
			OrderId = order.Id,
			TicketNumber = (kind == KotTicketKind.Bot ? "BOT-" : "KOT-") + order.OrderNumber + "-" + sequence,
			Kind = kind,
			Station = station,
			IsReprint = isReprint,
			PrintedByUserId = _currentUser.UserId
		};
		foreach (OrderLine line in lines)
		{
			ticket.Lines.Add(new KotTicketLine
			{
				CompanyId = _currentUser.CompanyId,
				OrderLineId = line.Id,
				ProductId = line.ProductId,
				ItemName = line.Product?.Name ?? "(removed item)",
				Quantity = line.Quantity,
				Note = line.Note
			});
		}
		_db.KotTickets.Add(ticket);
		return ticket;
	}

	public async Task<IReadOnlyList<KotTicketDto>> ListKotTicketsAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		await GetOwnedOrderAsync(orderId, ct);
		return await (from t in _db.KotTickets.AsNoTracking()
			where t.OrderId == orderId && t.CompanyId == _currentUser.CompanyId && !t.IsDeleted
			orderby t.PrintedAtUtc, t.CreatedAtUtc
			select new KotTicketDto(
				t.Id, t.TicketNumber, t.Kind.ToString(), t.Station.ToString(), t.IsReprint, t.PrintedAtUtc,
				(from l in t.Lines
					where !l.IsDeleted
					select new KotTicketLineDto(l.Id, l.OrderLineId, l.ProductId, l.ItemName, l.Quantity, l.Note)).ToList()))
			.ToListAsync(ct);
	}

	public async Task<IReadOnlyList<KitchenTicketDto>> ListKitchenTicketsAsync(string station, CancellationToken ct = default(CancellationToken))
	{
		KotStation? target = null;
		if (!string.IsNullOrWhiteSpace(station))
		{
			if (!Enum.TryParse<KotStation>(station, true, out KotStation parsed))
			{
				throw new AppException("Unknown kitchen station — use 'Kitchen' or 'Bar'.");
			}
			target = parsed;
		}

		// The display screen shows everything that reached the kitchen and hasn't
		// been served yet: punched (Sent), in progress (Preparing) and just
		// released (Ready). Pending lines are deliberately absent — they haven't
		// been sent to the kitchen yet, and Paid/Cancelled orders are gone.
		var live = new[] { KotLineStatus.Sent, KotLineStatus.Preparing, KotLineStatus.Ready };
		List<Order> orders = await _db.Orders.AsNoTracking()
			// Two collection navigations (Lines + Table). SingleQuery would
			// cartesian them; split so the 8s board poll stays cheap.
			.AsSplitQuery()
			.Where((Order o) => o.CompanyId == _currentUser.CompanyId && !o.IsDeleted
				&& o.Status != OrderStatus.Paid && o.Status != OrderStatus.Cancelled)
			// The board is a branch view: with a branch active, "live" means
			// that counter's in-flight tickets, not every location's.
			.ForActiveBranch(_currentUser.BranchId, (Order o) => o.BranchId)
			.Include((Order o) => o.Lines.Where((OrderLine l) => !l.IsDeleted && l.KotStation.HasValue
				&& (target == null || l.KotStation == target.Value) && live.Contains(l.KotStatus)))
				.ThenInclude((OrderLine l) => l.Product)
			.Include((Order o) => o.Table)
			.ToListAsync(ct);

		// Oldest in-flight line first — a long-waiting ticket bubbles to the top.
		return orders.Where((Order o) => o.Lines.Count > 0)
			.OrderBy((Order o) => o.Lines.Min((OrderLine l) => l.CreatedAtUtc))
			.Select((Order o) => ToKitchenTicket(o, target))
			.ToList();
	}

	public async Task<KitchenTicketDto> ReleaseKitchenLineAsync(Guid orderId, Guid lineId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		OrderLine line = order.Lines.SingleOrDefault((OrderLine l) => l.Id == lineId) ?? throw new AppException("Order line not found.");
		if (!line.KotStation.HasValue)
		{
			throw new AppException("This item has no kitchen station — it isn't sent to the kitchen.");
		}
		if (line.KotStatus == KotLineStatus.Pending)
		{
			throw new AppException("This item hasn't been sent to the kitchen yet — punch the KOT first.");
		}
		if (line.KotStatus == KotLineStatus.Ready || line.KotStatus == KotLineStatus.Served)
		{
			return ToKitchenTicket(order, line.KotStation); // already released — idempotent
		}
		line.KotStatus = KotLineStatus.Ready;
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("Released", "Sales.Orders", order.Id, $"kitchen released " + line.Product?.Name + " on " + order.OrderNumber + " — can no longer be cancelled", ct);
		return ToKitchenTicket(order, line.KotStation);
	}

	public async Task<KitchenTicketDto> UnreleaseKitchenLineAsync(Guid orderId, Guid lineId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		OrderLine line = order.Lines.SingleOrDefault((OrderLine l) => l.Id == lineId) ?? throw new AppException("Order line not found.");
		if (line.KotStatus != KotLineStatus.Ready)
		{
			throw new AppException("This item isn't marked ready yet.");
		}
		line.KotStatus = KotLineStatus.Sent;
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("Reopened", "Sales.Orders", order.Id, $"kitchen re-opened " + line.Product?.Name + " on " + order.OrderNumber + " — back to the prep queue", ct);
		return ToKitchenTicket(order, line.KotStation);
	}

	/// <summary>Projects an order into a kitchen-display ticket. Ready (released)
	/// lines are kept — the screen shows them greyed in a "released" tray so the
	/// pass knows what has already gone out — but every Served line drops off.</summary>
	private static KitchenTicketDto ToKitchenTicket(Order o, KotStation? onlyStation)
	{
		List<KitchenLineDto> lines = o.Lines
			.Where((OrderLine l) => !l.IsDeleted && l.KotStation.HasValue && l.KotStatus != KotLineStatus.Served
				&& (onlyStation == null || l.KotStation == onlyStation.Value))
			.OrderBy((OrderLine l) => l.KotStatus == KotLineStatus.Ready ? 1 : 0)
			.ThenBy((OrderLine l) => l.CreatedAtUtc)
			.Select((OrderLine l) => new KitchenLineDto(l.Id, l.ProductId, l.Product?.Name ?? "(removed item)", l.Quantity, l.Note,
				l.KotStatus.ToString(), l.KotStation?.ToString(), l.KotStatus == KotLineStatus.Ready ? l.ModifiedAtUtc : null, l.Product?.PrepTimeMinutes))
			.ToList();
		return new KitchenTicketDto(o.Id, o.OrderNumber, o.OrderType.ToString(), o.Table?.TableNumber, o.GuestCount, o.OpenedAtUtc, o.Note, lines);
	}

	public async Task<OrderDto> AddPaymentAsync(Guid orderId, AddPaymentRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		OrderStatus status = order.Status;
		if ((uint)(status - 2) <= 1u)
		{
			throw new AppException("Order " + order.OrderNumber + " is already closed.");
		}
		if (order.Lines.Count == 0)
		{
			throw new AppException("Add at least one item before taking payment.");
		}
		await _sessions.RequireOpenBeforeBillAsync(order.TerminalName, ct);
		if (!Enum.TryParse<PaymentMode>(request.PaymentMode, ignoreCase: true, out var mode))
		{
			throw new AppException("Unknown payment mode '" + request.PaymentMode + "'.");
		}
		if (request.Amount <= 0m)
		{
			throw new AppException("Payment amount must be greater than zero.");
		}
		var (bankName, chequeNumber, chequeDate) = ChequePayment.Validate(mode, request.ChequeBankName, request.ChequeNumber, request.ChequeDate);
		if (mode == PaymentMode.Pdc && chequeDate.HasValue && chequeDate <= DateOnly.FromDateTime(DateTime.UtcNow))
		{
			throw new AppException("A post-dated cheque must have a cheque date in the future.");
		}
		if (mode == PaymentMode.Cheque && chequeDate.HasValue && chequeDate > DateOnly.FromDateTime(DateTime.UtcNow))
		{
			throw new AppException("A presented cheque cannot carry a future cheque date — use the Pdc mode instead.");
		}
		Guid? chargedEmployeeId = request.EmployeeId;
		if (mode == PaymentMode.StaffCredit)
		{
			Guid empId = default;
			int num;
			if (chargedEmployeeId.HasValue)
			{
				empId = chargedEmployeeId.GetValueOrDefault();
				num = ((1 == 0) ? 1 : 0);
			}
			else
			{
				num = 1;
			}
			if (num != 0)
			{
				throw new AppException("A Staff Credit payment requires the employee it is charged to.");
			}
			if (!(await _db.Employees.AnyAsync((Employee e) => e.Id == empId && e.CompanyId == _currentUser.CompanyId && e.IsActive && !e.IsDeleted, ct)))
			{
				throw new AppException("The selected employee does not exist or is inactive.");
			}
		}
		if (mode == PaymentMode.Credit)
		{
			Guid? customerId = request.CustomerId;
			Guid customerId2 = default;
			int num2;
			if (customerId.HasValue)
			{
				customerId2 = customerId.GetValueOrDefault();
				num2 = 1;
			}
			else
			{
				num2 = 0;
			}
			if (num2 == 0)
			{
				throw new AppException("A credit sale must name the customer it is charged to.");
			}
			if (!(await _db.Parties.AnyAsync((Party p) => p.Id == customerId2 && p.CompanyId == _currentUser.CompanyId && ((int)p.PartyType == 1 || (int)p.PartyType == 2) && !p.IsDeleted, ct)))
			{
				throw new AppException("The selected customer does not exist.");
			}
			order.CustomerId = customerId2;
		}
		// Room charge (POS bill → guest folio): resolve the stay and its folio
		// BEFORE any money is recorded, so a checked-out guest or a settled
		// folio can never leave a payment with nothing behind it.
		FolioDto roomFolio = null;
		if (mode == PaymentMode.RoomCharge)
		{
			if (request.RoomStayId is not { } stayId)
			{
				throw new AppException("A room charge must name the in-house stay it is charged to.");
			}
			RoomStay stay = await _db.RoomStays.FirstOrDefaultAsync((RoomStay s) => s.Id == stayId && s.CompanyId == _currentUser.CompanyId && !s.IsDeleted, ct) ?? throw new AppException("That room stay no longer exists.");
			if (stay.Status != RoomStayStatus.InHouse)
			{
				throw new AppException("That guest has already checked out — the room is no longer accepting charges.");
			}
			roomFolio = await _hotelFolios.GetOrCreateForStayAsync(stayId, ct);
			if (roomFolio.Status != "Open")
			{
				throw new AppException("That guest's folio is closed — the room is no longer accepting charges.");
			}
		}
		decimal alreadyPaid = order.Payments.Sum((OrderPayment p) => p.Amount);
		decimal remaining = order.GrandTotalAmount - alreadyPaid;
		if (request.Amount > remaining && mode != PaymentMode.Cash)
		{
			throw new AppException($"Payment of Rs. {request.Amount:0.00} exceeds the remaining balance of Rs. {remaining:0.00}.");
		}
		if (request.Amount > remaining && alreadyPaid + request.Amount < order.GrandTotalAmount)
		{
			throw new AppException($"Payment of Rs. {request.Amount:0.00} exceeds the remaining balance of Rs. {remaining:0.00}.");
		}
		// A room charge records money AND posts the matching folio charge in
		// ONE transaction: neither side may exist without the other (a payment
		// with no folio charge = the guest is never billed; a charge with no
		// payment = the bill reads unpaid while the room owes it).
		var roomTx = roomFolio is null ? null : await _db.Database.BeginTransactionAsync(ct);
		try
		{
			_db.OrderPayments.Add(new OrderPayment
			{
				OrderId = order.Id,
				Amount = request.Amount,
				PaymentMode = mode,
				PaidByLabel = (mode == PaymentMode.RoomCharge && roomFolio != null) ? ("Room " + roomFolio.RoomNumber) : request.PaidByLabel,
				EmployeeId = ((mode == PaymentMode.StaffCredit) ? chargedEmployeeId : ((Guid?)null)),
				CashierUserId = _currentUser.UserId,
				ChequeBankName = bankName,
				ChequeNumber = chequeNumber,
				ChequeDate = chequeDate
			});
			await _db.SaveChangesAsync(ct);
			order.Status = OrderStatus.PartiallyPaid;
			if (order.Table != null)
			{
				order.Table.Status = DiningTableStatus.PartiallyPaid;
			}
			await _db.SaveChangesAsync(ct);
			if (roomFolio != null)
			{
				await _hotelFolios.PostChargeAsync(roomFolio.Id, new PostFolioChargeRequest
				{
					ChargeType = FolioChargeType.Restaurant.ToString(),
					Description = "Room service — " + order.OrderNumber,
					Quantity = 1m,
					UnitPrice = request.Amount,
					SourceOrderId = order.Id
				}, ct);
			}
			if (roomTx != null)
			{
				await roomTx.CommitAsync(ct);
			}
		}
		finally
		{
			if (roomTx != null)
			{
				await roomTx.DisposeAsync();
			}
		}
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	public async Task<OrderDto> RemovePaymentAsync(Guid orderId, Guid paymentId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		OrderStatus status = order.Status;
		if ((uint)(status - 2) <= 1u)
		{
			throw new AppException("Order " + order.OrderNumber + " is already closed and cannot be edited.");
		}
		if (order.Lines.Count == 0)
		{
			throw new AppException("Add at least one item before taking payment.");
		}
		await _sessions.RequireOpenBeforeBillAsync(order.TerminalName, ct);
		OrderPayment payment = order.Payments.FirstOrDefault((OrderPayment p) => p.Id == paymentId) ?? throw new AppException("Payment not found on this order.");
		// A removed room-charge payment must not leave the guest billed for
		// money the POS no longer recognises — but the bill is corrected by a
		// linked REVERSAL (never a delete: the same corrections-by-reversal rule
		// the folio's own voids follow), and only while that bill is still open.
		// A settled folio is closed history and cannot be touched from here, so
		// the removal is refused outright with a clear message.
		FolioCharge roomCharge = null;
		if (payment.PaymentMode == PaymentMode.RoomCharge)
		{
			roomCharge = await _db.FolioCharges
				.Where((FolioCharge c) => c.SourceOrderId == order.Id && c.Amount == payment.Amount && !c.IsDeleted)
				.OrderByDescending((FolioCharge c) => c.PostedAtUtc)
				.FirstOrDefaultAsync(ct);
			if (roomCharge != null)
			{
				Folio folio = await _db.Folios.FirstOrDefaultAsync((Folio f) => f.Id == roomCharge.FolioId && !f.IsDeleted, ct);
				if (folio == null || folio.Status != FolioStatus.Open)
					throw new AppException("The guest's bill for this room charge is already settled — it can no longer be corrected at the counter.");
			}
		}
		_db.OrderPayments.Remove(payment);
		if (roomCharge != null)
		{
			_db.FolioCharges.Add(new FolioCharge
			{
				Id = Guid.NewGuid(),
				CompanyId = roomCharge.CompanyId,
				FolioId = roomCharge.FolioId,
				ChargeType = roomCharge.ChargeType,
				Description = "Reversal — room charge removed at the POS (" + order.OrderNumber + ")",
				Quantity = roomCharge.Quantity,
				UnitPrice = -roomCharge.UnitPrice,
				Amount = -roomCharge.Amount,
				BusinessDate = roomCharge.BusinessDate,
				SourceChargeId = roomCharge.Id,
				SourceOrderId = roomCharge.SourceOrderId,
				PostedAtUtc = DateTime.UtcNow,
			});
		}
		await _db.SaveChangesAsync(ct);
		if (!order.Payments.Any((OrderPayment p) => p.Id != paymentId))
		{
			_ = order.GrandTotalAmount;
		}
		else
		{
			_ = order.GrandTotalAmount - order.Payments.Where((OrderPayment p) => p.Id != paymentId).Sum((OrderPayment p) => p.Amount);
		}
		order.Status = (order.Payments.Where((OrderPayment p) => p.Id != paymentId).Any() ? OrderStatus.PartiallyPaid : OrderStatus.Open);
		if (order.Table != null)
		{
			order.Table.Status = ((order.Status == OrderStatus.Open) ? DiningTableStatus.Occupied : DiningTableStatus.PartiallyPaid);
		}
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("PaymentRemoved", "Sales.Orders", order.Id, $"removed a {payment.PaymentMode} payment of Rs. {payment.Amount:0.00} from order {order.OrderNumber}", ct);
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	public async Task<OrderDto> CloseBillAsync(Guid orderId, CloseBillRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		await _businessDays.EnsureDateOpenAsync(_currentUser.CompanyId, order.BranchId, DateOnly.FromDateTime(DateTime.UtcNow), "Billing", ct);
		OrderStatus status = order.Status;
		if ((uint)(status - 2) <= 1u)
		{
			throw new AppException("Order " + order.OrderNumber + " is already closed.");
		}
		if (order.Lines.Count == 0)
		{
			throw new AppException("Cannot close an empty order.");
		}
		await _sessions.RequireOpenBeforeBillAsync(string.IsNullOrWhiteSpace(request.TerminalName) ? order.TerminalName : request.TerminalName.Trim(), ct);
		order.BillType = NormalizeBillType(request.BillType);
		await RecalculateTotalsAsync(orderId, ct);
		await AssertStockAvailableAsync(order, ct);
		order.OrderDateBs = ValidateBsDate(request.OrderDateBs);
		decimal totalPaid = order.Payments.Sum((OrderPayment p) => p.Amount);
		if (totalPaid < order.GrandTotalAmount)
		{
			throw new AppException($"Order {order.OrderNumber} is not fully paid. Remaining: Rs. {order.GrandTotalAmount - totalPaid:0.00}");
		}
		FiscalYear fiscalYear = await FiscalYearResolver.ResolveCurrentAsync(_db, _currentUser.CompanyId, ct);
		// Closing is one atomic unit: lease the bill serial, deduct stock, post
		// the sales journal and stamp the bill. A crash can no longer leave a
		// paid bill without its stock movement or ledger entry. OrderNumber
		// stays ORD-... (the kitchen/table/audit history points at it); the
		// issued IRD serial goes in BillNo.
		await using var transaction = await _db.Database.BeginTransactionAsync(ct);
		order.BillNo = await NextBillNoAsync(order.BillType, fiscalYear, ct);
		order.FiscalYearId = fiscalYear.Id;
		bool hasValue = request.CustomerId.HasValue;
		bool flag = hasValue;
		if (flag)
		{
			flag = await _db.Parties.AnyAsync((Party p) => p.Id == request.CustomerId && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
		}
		if (flag)
		{
			order.CustomerId = request.CustomerId;
		}
		if (!string.IsNullOrWhiteSpace(request.TerminalName))
		{
			order.TerminalName = request.TerminalName.Trim();
		}
		order.Status = OrderStatus.Paid;
		order.ClosedAtUtc = DateTime.UtcNow;
		await DeductStockAsync(order, ct);
		foreach (OrderPayment payment in order.Payments.Where((OrderPayment p) => p.PaymentMode == PaymentMode.StaffCredit && p.EmployeeId.HasValue))
		{
			_db.EmployeeAdvances.Add(new EmployeeAdvance
			{
				EmployeeId = payment.EmployeeId.Value,
				DuesType = DuesType.StaffCredit,
				OrderId = order.Id,
				Amount = payment.Amount,
				AdvanceDate = DateOnly.FromDateTime(DateTime.UtcNow),
				Reason = "Staff credit — " + (order.BillNo ?? order.OrderNumber),
				Status = AdvanceStatus.Open
			});
		}
		if (order.Table != null)
		{
			order.Table.Status = DiningTableStatus.Vacant;
		}
		await _db.SaveChangesAsync(ct);
		if (await EarnLoyaltyPointsAsync(order, ct))
		{
			await _db.SaveChangesAsync(ct);
		}
		await _auditLogger.LogAsync("Closed", "Sales.Orders", order.Id, $"closed bill {order.BillNo} for order {order.OrderNumber} (Rs. {order.GrandTotalAmount:0.00})", ct);
		await PostSalesJournalAsync(order, ct);
		await transaction.CommitAsync(ct);
		try
		{
			CbmsSyncResultDto cbms = await _cbms.SyncSaleBillAsync(order.Id, ct);
			if ((object)cbms != null)
			{
				order.CbmsSynced = cbms.Success;
				order.CbmsSyncError = (cbms.Success ? null : cbms.Error);
				order.CbmsSyncedAtUtc = cbms.SyncedAtUtc;
				if (!cbms.Success)
				{
					order.CbmsRetryCount++;
				}
				await _db.SaveChangesAsync(ct);
			}
		}
		catch (Exception ex)
		{
			order.CbmsSynced = false;
			order.CbmsSyncError = ex.Message;
			order.CbmsSyncedAtUtc = DateTime.UtcNow;
			order.CbmsRetryCount++;
			await _db.SaveChangesAsync(ct);
		}
		return ToDto(await GetOwnedOrderAsync(orderId, ct));
	}

	private static string NormalizeBillType(string billType)
	{
		return string.Equals(billType, "Vat", StringComparison.OrdinalIgnoreCase) ? "Vat" : "Pan";
	}

	public async Task<BillSerialStateDto> GetBillSerialStateAsync(CancellationToken ct = default(CancellationToken))
	{
		Guid companyId = _currentUser.CompanyId;
		FiscalYear fiscalYear = await FiscalYearResolver.ResolveCurrentAsync(_db, companyId, ct);
		List<BillSerialCounter> counters = await (from c in _db.BillSerialCounters.AsNoTracking()
			where c.CompanyId == companyId && !c.IsDeleted && c.FiscalYearId == fiscalYear.Id
			select c).ToListAsync(ct);
		return new BillSerialStateDto(counters.FirstOrDefault((BillSerialCounter c) => c.Key == "SI")?.LastSerial ?? 0, counters.FirstOrDefault((BillSerialCounter c) => c.Key == "TI")?.LastSerial ?? 0, fiscalYear.Label);
	}

	public async Task<int> RegisterInvoicePrintAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		Guid companyId = _currentUser.CompanyId;
		int count = (await _db.Database.SqlQueryRaw<int>("DECLARE @cnt TABLE (Value int); UPDATE Sales.Orders SET InvoicePrintCount = InvoicePrintCount + 1 OUTPUT INSERTED.InvoicePrintCount INTO @cnt WHERE Id = {0} AND CompanyId = {1} AND Status = N'Paid' AND (BillNo IS NOT NULL OR OrderNumber LIKE N'SI-%' OR OrderNumber LIKE N'TI-%'); SELECT Value FROM @cnt;", new object[2] { orderId, companyId }).ToListAsync(ct)).SingleOrDefault();
		if (count == 0)
		{
			throw new AppException("Only a settled bill with a bill number can be reprinted.");
		}
		return count;
	}

	private async Task<string> NextBillNoAsync(string billType, FiscalYear fiscalYear, CancellationToken ct)
	{
		Guid companyId = _currentUser.CompanyId;
		string key = ((billType == "Vat") ? "TI" : "SI");
		BillSerialCounter counter = await _db.BillSerialCounters.SingleOrDefaultAsync((BillSerialCounter c) => c.CompanyId == companyId && c.Key == key && c.FiscalYearId == fiscalYear.Id && !c.IsDeleted, ct);
		if (counter == null)
		{
			counter = new BillSerialCounter
			{
				CompanyId = companyId,
				Key = key,
				FiscalYearId = fiscalYear.Id,
				LastSerial = 0
			};
			_db.BillSerialCounters.Add(counter);
			await _db.SaveChangesAsync(ct);
		}
		int leased = (await _db.Database.SqlQueryRaw<int>("UPDATE Sales.BillSerialCounters SET LastSerial = LastSerial + 1 OUTPUT INSERTED.LastSerial WHERE Id = {0}", new object[1] { counter.Id }).ToListAsync(ct)).SingleOrDefault();
		if (leased == 0)
		{
			throw new AppException("The bill serial counter for this fiscal year is busy. Try again.");
		}
		return $"{key}-{leased}-{fiscalYear.Label}";
	}

	private async Task PostSalesJournalAsync(Order order, CancellationToken ct)
	{
		List<OrderPayment> payments = await _db.OrderPayments.Where((OrderPayment p) => p.OrderId == order.Id).ToListAsync(ct);
		if (payments.Count == 0)
		{
			return;
		}
		ChartOfAccount cashAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cash", AccountType.Asset, ct);
		ChartOfAccount bankAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Bank", AccountType.Asset, ct);
		ChartOfAccount chequesInHandAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cheques in Hand", AccountType.Asset, ct);
		ChartOfAccount staffCreditAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Staff Credit Receivable", AccountType.Asset, ct);
		ChartOfAccount sundryDebtorsAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sundry Debtors", AccountType.Asset, ct);
		ChartOfAccount salesAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Sales Revenue", AccountType.Income, ct);
		ChartOfAccount vatAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "VAT Payable", AccountType.Liability, ct);
		ChartOfAccount roundingAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Rounding", AccountType.Income, ct);
		decimal revenue = order.SubTotalAmount - order.DiscountAmount - order.VatAmount;
		decimal change = Math.Round(payments.Sum((OrderPayment p) => p.Amount) - order.GrandTotalAmount, 2);
		List<(Guid AccountId, decimal Debit, decimal Credit, string Narration)> lines = new List<(Guid, decimal, decimal, string)>();
		foreach (OrderPayment payment in payments)
		{
			List<(Guid AccountId, decimal Debit, decimal Credit, string Narration)> list = lines;
			MasterPosDbContext db = _db;
			Guid companyId = _currentUser.CompanyId;
			string mode = payment.PaymentMode.ToString();
			ChartOfAccount fallback;
			if (payment.PaymentMode != PaymentMode.Cash)
			{
				if (ChequePayment.IsCheque(payment.PaymentMode))
				{
					fallback = chequesInHandAccount;
				}
				else if (payment.PaymentMode == PaymentMode.StaffCredit)
				{
					fallback = staffCreditAccount;
				}
				else
				{
					// Credit (a named customer) and RoomCharge (an in-house
					// guest's folio) are both receivables, never bank money —
					// the guest settles the folio at check-out.
					fallback = ((payment.PaymentMode == PaymentMode.Credit || payment.PaymentMode == PaymentMode.RoomCharge) ? sundryDebtorsAccount : bankAccount);
				}
			}
			else
			{
				fallback = cashAccount;
			}
			list.Add(((await PaymentModeLedgerService.GetAccountAsync(db, companyId, mode, fallback, ct)).Id, payment.Amount, 0m, $"{payment.PaymentMode} received"));
		}
		if (revenue > 0m)
		{
			lines.Add((salesAccount.Id, 0m, revenue, "Goods/services sold"));
		}
		if (order.VatAmount > 0m)
		{
			lines.Add((vatAccount.Id, 0m, order.VatAmount, "Sales VAT collected"));
		}
		if (order.RoundOffAmount > 0m)
		{
			lines.Add((roundingAccount.Id, 0m, order.RoundOffAmount, "Round-off uplift"));
		}
		else if (order.RoundOffAmount < 0m)
		{
			lines.Add((roundingAccount.Id, -order.RoundOffAmount, 0m, "Round-off reduction"));
		}
		// Perpetual inventory (decision 11/26/2026): the stock that just left
		// the shelf comes off the balance sheet at cost and lands in the P&L as
		// cost of sales, inside the SAME entry as the revenue it earned. The
		// cost is FIFO — it burns the oldest receipt layers, exactly the units
		// DeductStockAsync deducted, so what is credited off the ledger is
		// precisely what the stock movements took (a plain Service line
		// contributes nothing, a Recipe line costs its BOM components, a
		// Consumable was already expensed at purchase, and anything the
		// layers never covered falls back to the product's PurchasePrice).
		decimal cogs = await ComputeCostOfGoodsSoldAsync(order, ct);
		if (cogs > 0m)
		{
			ChartOfAccount stockAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Stock in Hand", AccountType.Asset, ct);
			ChartOfAccount cogsAccount = await AutopostJournalWriter.GetAccountAsync(_db, _currentUser.CompanyId, "Cost of Goods Sold", AccountType.Expense, ct);
			lines.Add((cogsAccount.Id, cogs, 0m, "Cost of goods sold"));
			lines.Add((stockAccount.Id, 0m, cogs, "Stock issued for this sale"));
		}
		if (change > 0m)
		{
			lines.Add((cashAccount.Id, 0m, change, "Cash change refunded"));
		}
		List<(Guid AccountId, decimal Debit, decimal Credit, string Narration)> valid = lines.Where(((Guid AccountId, decimal Debit, decimal Credit, string Narration) l) => l.Debit > 0m || l.Credit > 0m).ToList();
		if (valid.Count != 0)
		{
			string journalNumber = await AutopostJournalWriter.GenerateJournalNumberAsync(_db, _currentUser.CompanyId, ct);
			JournalEntry entry = AutopostJournalWriter.BuildEntry(_currentUser.CompanyId, order.BranchId, journalNumber, $"Sale {order.OrderNumber} — {order.Lines.Sum((OrderLine l) => l.Quantity)} item(s)", valid, VoucherTypes.Sales, order.BillNo ?? order.OrderNumber);
			order.JournalEntryId = entry.Id;
			_db.JournalEntries.Add(entry);
			await _db.SaveChangesAsync(ct);
			await _auditLogger.LogAsync("Posted", "Accounting.JournalEntries", entry.Id, $"auto-posted sales journal {journalNumber} (Rs. {order.GrandTotalAmount:0.00})", ct);
		}
	}

	/// <summary>Burns the FIFO layers this bill takes out of stock and returns
	/// what that cost (see IStockValueService). Mirrors DeductStockAsync line
	/// for line: a plain Service never touches the ledger, a Recipe burns its
	/// BOM components, a Consumable was expensed at purchase so it never
	/// enters value — and any units the layers never covered fall back to the
	/// product's PurchasePrice, so the credit is never Rs.0.</summary>
	private async Task<decimal> ComputeCostOfGoodsSoldAsync(Order order, CancellationToken ct)
	{
		decimal total = 0m;
		List<Guid> recipeProductIds = order.Lines
			.Where((OrderLine l) => l.Product.ProductType == ProductType.Service && l.Product.IsRecipe)
			.Select((OrderLine l) => l.ProductId)
			.Distinct()
			.ToList();
		Dictionary<Guid, List<(Product Component, decimal PerUnit)>> recipeParts = new Dictionary<Guid, List<(Product, decimal)>>();
		if (recipeProductIds.Count > 0)
		{
			List<ProductBom> components = await _db.ProductBoms
				.Include((ProductBom b) => b.ComponentProduct)
				.Where((ProductBom b) => recipeProductIds.Contains(b.FinishedProductId) && !b.IsDeleted)
				.ToListAsync(ct);
			foreach (var group in components.GroupBy((ProductBom b) => b.FinishedProductId))
			{
				recipeParts[group.Key] = group.Select((ProductBom b) => (b.ComponentProduct, b.Quantity)).ToList();
			}
		}
		foreach (OrderLine line in order.Lines)
		{
			Product product = line.Product;
			// A Consumable was expensed the moment it was bought (it is never
			// stocked - PurchaseInvoiceService skips its StockLedgerEntry), so
			// selling it must not credit Stock in Hand for value that was never
			// put in. Its cost is already in the P&L as that purchase.
			if (product.ProductType == ProductType.Consumable) continue;
			if (product.ProductType == ProductType.Service)
			{
				// A plain Service is never in stock; a Recipe burns components.
				if (!product.IsRecipe) continue;
				if (!recipeParts.TryGetValue(product.Id, out var parts)) continue;
				foreach (var (component, perUnit) in parts)
				{
					Guid componentWarehouse = component.DefaultWarehouseId
						?? throw new AppException("'" + component.Name + "' has no default warehouse - set one before selling '" + product.Name + "'.");
					total += await _stockValue.ConsumeAsync(componentWarehouse, component.Id,
						perUnit * line.Quantity, "Order", order.Id, ct);
				}
				continue;
			}
			Guid warehouseId = product.DefaultWarehouseId
				?? throw new AppException("'" + product.Name + "' has no default warehouse - set one before selling it.");
			total += await _stockValue.ConsumeAsync(warehouseId, product.Id, line.Quantity, "Order", order.Id, ct);
		}
		return Math.Round(total, 2);
	}

	public async Task<OrderDto> HoldAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		order.Status = OrderStatus.OnHold;
		if (order.Table != null && order.Table.Status != DiningTableStatus.Vacant)
		{
			order.Table.Status = DiningTableStatus.Vacant;
		}
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("Held", "Sales.Orders", order.Id, "held order " + order.OrderNumber + " — table freed", ct);
		return ToDto(order);
	}

	public async Task<OrderDto> ResumeAsync(Guid orderId, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		if (order.Status != OrderStatus.OnHold)
		{
			throw new AppException("Order " + order.OrderNumber + " is not on hold.");
		}
		order.Status = OrderStatus.Open;
		if (order.Table != null)
		{
			if (await _db.Orders.AnyAsync((Order o) => o.CompanyId == _currentUser.CompanyId && o.TableId == order.TableId && o.Id != order.Id && !o.IsDeleted && ((int)o.Status == 0 || (int)o.Status == 4 || (int)o.Status == 1), ct))
			{
				order.TableId = null;
				order.Table = null;
			}
			else if (order.Table.Status == DiningTableStatus.Vacant)
			{
				order.Table.Status = ((order.Payments.Count <= 0) ? DiningTableStatus.Occupied : DiningTableStatus.PartiallyPaid);
			}
		}
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("Resumed", "Sales.Orders", order.Id, "recalled held order " + order.OrderNumber, ct);
		return ToDto(order);
	}

	public async Task<OrderDto> CancelAsync(Guid orderId, CancelOrderRequest request, CancellationToken ct = default(CancellationToken))
	{
		Order order = await GetOwnedOrderAsync(orderId, ct);
		OrderStatus status = order.Status;
		if ((status != OrderStatus.Open && status != OrderStatus.OnHold) || 1 == 0)
		{
			throw new AppException("Bill " + order.OrderNumber + " has already been billed and can't be cancelled — issue a credit note (sales return) to correct it.");
		}
		if (order.Payments.Count > 0)
		{
			throw new AppException("Bill " + order.OrderNumber + " has payments recorded — it can't be cancelled; issue a credit note (sales return) instead.");
		}
		string reason = request.Reason?.Trim();
		if (string.IsNullOrWhiteSpace(reason))
		{
			throw new AppException("A reason is required to cancel an order.");
		}
		// GetOwnedOrderAsync already filters the Include to !IsDeleted.
		if (order.Lines.Any((OrderLine l) => IsKitchenReleased(l)))
		{
			// Whole-order cancel is the back door around the per-line block: it
			// would wipe released items off the bill. Ask the kitchen to re-open
			// what it already sent, then cancel.
			throw new AppException("Bill " + order.OrderNumber + " has items the kitchen has already sent — it can't be cancelled. Ask the kitchen to re-open the released items first.");
		}
		order.CancelReason = reason;
		order.Status = OrderStatus.Cancelled;
		order.ClosedAtUtc = DateTime.UtcNow;
		if (order.Table != null)
		{
			order.Table.Status = DiningTableStatus.Vacant;
		}
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("Cancelled", "Sales.Orders", order.Id, "cancelled order " + order.OrderNumber + " — " + reason, ct);
		return ToDto(order);
	}

	/// <summary>Background twin of <see cref="CancelAsync"/>: cancels every abandoned draft
	/// opened before the cutoff, guard for guard, so a stale-draft sweep can never do
	/// what a hand cancel would refuse. Deliberately bypasses GetOwnedOrderAsync /
	/// _currentUser (both need a request) -- see IOrderService.CancelStaleDraftsAsync.</summary>
	public async Task<StaleDraftSweepResult> CancelStaleDraftsAsync(DateTime openedBeforeUtc, string reason, CancellationToken ct = default(CancellationToken))
	{
		if (string.IsNullOrWhiteSpace(reason))
		{
			throw new AppException("A reason is required to cancel stale orders.");
		}

		// Unscoped on purpose: in a background scope the tenant/branch filters are
		// null, so this walks every company's drafts on the install-wide schedule
		// (PrintJobRetentionService stance -- see backend/README). Open + OnHold only:
		// PartiallyPaid carries money (never auto-cancelled) and Paid/Cancelled are terminal.
		List<Order> candidates = await _db.Orders
			.Where((Order o) => !o.IsDeleted
				&& (o.Status == OrderStatus.Open || o.Status == OrderStatus.OnHold)
				&& o.OpenedAtUtc < openedBeforeUtc)
			.Include((Order o) => o.Lines.Where((OrderLine l) => !l.IsDeleted))
			.Include((Order o) => o.Payments)
			.Include((Order o) => o.Table)
			.ToListAsync(ct);

		int withPayments = 0;
		int withReleased = 0;
		List<Order> toCancel = new List<Order>(candidates.Count);
		foreach (Order order in candidates)
		{
			// Exactly CancelAsync's two guards: money already recorded and items the
			// kitchen has released (or served) are never ours to throw away -- a human
			// settles those by hand (credit note / balance) and then cancels normally.
			if (order.Payments.Count > 0)
			{
				withPayments++;
				continue;
			}
			if (order.Lines.Any((OrderLine l) => IsKitchenReleased(l)))
			{
				withReleased++;
				continue;
			}
			toCancel.Add(order);
		}

		// Vacate tables only where no OTHER live order still sits on one: unlike the
		// single-order CancelAsync, a batch can find a stale draft whose table has since
		// been re-seated (transfer/split edge cases) -- never free a table under a live bill.
		HashSet<Guid> busyTables = new HashSet<Guid>();
		if (toCancel.Any((Order o) => o.Table != null))
		{
			List<Guid> tableIds = toCancel.Where((Order o) => o.TableId.HasValue)
				.Select((Order o) => o.TableId!.Value).Distinct().ToList();
			List<Guid> cancelIds = toCancel.Select((Order o) => o.Id).ToList();
			busyTables = (await _db.Orders
				.Where((Order o) => o.TableId != null && tableIds.Contains(o.TableId.Value)
					&& !cancelIds.Contains(o.Id)
					&& !o.IsDeleted
					&& (o.Status == OrderStatus.Open || o.Status == OrderStatus.OnHold || o.Status == OrderStatus.PartiallyPaid))
				.Select((Order o) => o.TableId!.Value)
				.Distinct()
				.ToListAsync(ct)).ToHashSet();
		}

		DateTime now = DateTime.UtcNow;
		foreach (Order order in toCancel)
		{
			order.Status = OrderStatus.Cancelled;
			order.CancelReason = reason;
			order.ClosedAtUtc = now;
			if (order.Table != null && !busyTables.Contains(order.TableId!.Value))
			{
				order.Table.Status = DiningTableStatus.Vacant;
			}
		}

		if (toCancel.Count > 0)
		{
			// One SaveChanges -> one transaction; AuditTrailInterceptor writes the
			// field-level trail (Status/CancelReason/ClosedAtUtc, table vacate) with the
			// order's OWN CompanyId and a null user -- the documented shape for a
			// background mutation. No prose AuditLog row: AuditLogEntry.UserId is
			// non-nullable and a background scope has no principal to attribute it to.
			await _db.SaveChangesAsync(ct);
		}

		return new StaleDraftSweepResult(toCancel.Count, withPayments, withReleased,
			toCancel.Select((Order o) => o.OrderNumber).ToList());
	}

	public async Task<OrderDto> TransferTableAsync(Guid orderId, TransferOrderRequest request, CancellationToken ct = default(CancellationToken))
	{
		await EnsureDiningFeatureAsync(ct);
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		if (!order.TableId.HasValue)
		{
			throw new AppException("Order " + order.OrderNumber + " is not seated on a table and can't be transferred.");
		}
		if (order.TableId == request.ToTableId)
		{
			throw new AppException("Order is already on that table.");
		}
		DiningTable target = (await _db.DiningTables.SingleOrDefaultAsync((DiningTable t) => t.Id == request.ToTableId && t.CompanyId == _currentUser.CompanyId && !t.IsDeleted, ct)) ?? throw new AppException("Target table not found.");
		if (target.Status != DiningTableStatus.Vacant)
		{
			throw new AppException("Table " + target.TableNumber + " is not vacant.");
		}
		DiningTable previous = order.Table;
		order.TableId = target.Id;
		order.Table = target;
		target.Status = ((order.Status != OrderStatus.PartiallyPaid) ? DiningTableStatus.Occupied : DiningTableStatus.PartiallyPaid);
		if (previous != null && previous.Id != target.Id)
		{
			previous.Status = DiningTableStatus.Vacant;
		}
		await _db.SaveChangesAsync(ct);
		await _auditLogger.LogAsync("Transferred", "Sales.Orders", order.Id, "moved order " + order.OrderNumber + " to table " + target.TableNumber, ct);
		return ToDto(order);
	}

	public async Task<OrderDto> MergeAsync(Guid orderId, MergeOrderRequest request, CancellationToken ct = default(CancellationToken))
	{
		await EnsureDiningFeatureAsync(ct);
		Order target = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(target);
		Order source = await GetOwnedOrderAsync(request.SourceOrderId, ct);
		EnsureModifiable(source);
		if (source.Id == target.Id)
		{
			throw new AppException("Can't merge an order into itself.");
		}
		if (source.BranchId != target.BranchId)
		{
			throw new AppException("Can only merge orders on the same branch.");
		}
		if (source.Payments.Count > 0 || target.Payments.Count > 0)
		{
			throw new AppException("Remove any payments before merging orders.");
		}
		foreach (OrderLine line in source.Lines.Where((OrderLine l) => !l.IsDeleted))
		{
			line.OrderId = target.Id;
		}
		source.Status = OrderStatus.Cancelled;
		source.ClosedAtUtc = DateTime.UtcNow;
		if (source.Table != null)
		{
			source.Table.Status = DiningTableStatus.Vacant;
		}
		await _db.SaveChangesAsync(ct);
		await AutoApplyBestOfferAsync(await GetOwnedOrderAsync(target.Id, ct), ct);
		await RecalculateTotalsAsync(target.Id, ct);
		await _auditLogger.LogAsync("Merged", "Sales.Orders", target.Id, "merged order " + source.OrderNumber + " into " + target.OrderNumber, ct);
		return ToDto(await GetOwnedOrderAsync(target.Id, ct));
	}

	public async Task<OrderDto> SplitAsync(Guid orderId, SplitOrderRequest request, CancellationToken ct = default(CancellationToken))
	{
		await EnsureDiningFeatureAsync(ct);
		Order order = await GetOwnedOrderAsync(orderId, ct);
		EnsureModifiable(order);
		if (order.Payments.Count > 0)
		{
			throw new AppException("Remove any payments before splitting the order.");
		}
		if (request.Lines.Count == 0)
		{
			throw new AppException("Select at least one line to move to the new order.");
		}
		Dictionary<Guid, OrderLine> linesById = order.Lines.Where((OrderLine l) => !l.IsDeleted).ToDictionary((OrderLine l) => l.Id);
		List<(OrderLine Line, decimal Quantity)> moves = new List<(OrderLine, decimal)>();
		foreach (SplitOrderLineMove move in request.Lines)
		{
			if (!linesById.TryGetValue(move.LineId, out var line))
			{
				throw new AppException("One or more selected lines no longer exist on this order.");
			}
			if (move.Quantity < 1m || move.Quantity > line.Quantity)
			{
				throw new AppException($"{line.Product.Name}: split quantity must be between 1 and {line.Quantity}.");
			}
			if (IsKitchenReleased(line))
			{
				// Moving a released line off this bill would shrink the bill for
				// food that has already left the kitchen — same block as a cancel.
				throw new AppException($"'{line.Product.Name}' has already been released by the kitchen — it can't be moved to another table.");
			}
			moves.Add((line, move.Quantity));
			line = null;
		}
		if (order.Lines.Where((OrderLine l) => !l.IsDeleted).All((OrderLine l) => moves.Any(((OrderLine Line, decimal Quantity) m) => m.Line == l && m.Quantity >= l.Quantity)))
		{
			throw new AppException("Every line is fully selected — there would be nothing left on the original order.");
		}
		DiningTable toTable = null;
		if (request.ToTableId.HasValue && request.ToTableId != order.TableId)
		{
			toTable = (await _db.DiningTables.SingleOrDefaultAsync((DiningTable t) => t.Id == request.ToTableId && t.CompanyId == _currentUser.CompanyId && !t.IsDeleted, ct)) ?? throw new AppException("Target table not found.");
			if (toTable.Status != DiningTableStatus.Vacant)
			{
				throw new AppException("Table " + toTable.TableNumber + " is not vacant.");
			}
		}
		Order order2 = new Order
		{
			Id = Guid.NewGuid(),
			CompanyId = _currentUser.CompanyId,
			BranchId = order.BranchId
		};
		Order order3 = order2;
		order3.OrderNumber = await GenerateOrderNumberAsync(ct);
		order2.OrderType = order.OrderType;
		order2.TableId = request.ToTableId ?? order.TableId;
		order2.GuestCount = request.GuestCount ?? order.GuestCount;
		order2.CustomerId = order.CustomerId;
		order2.Note = order.Note;
		// TerminalName gates the POS session (RequireOpenBeforeBillAsync) and
		// prints on the receipt / feeds the day-end tally. Dropping it would let
		// a split bill settle outside the cashier's open session.
		order2.TerminalName = order.TerminalName;
		// A user-managed discount must not be silently replaced by an auto-offer
		// on the new half (AutoApplyBestOfferAsync bails on DiscountManagedByUser).
		order2.DiscountManagedByUser = order.DiscountManagedByUser;
		order2.CashierUserId = _currentUser.UserId;
		order2.Status = OrderStatus.Open;
		Order split = order2;
		_db.Orders.Add(split);
		await _db.SaveChangesAsync(ct);
		foreach (var (line2, quantity) in moves)
		{
			if (quantity >= line2.Quantity)
			{
				line2.OrderId = split.Id;
				line2.Order = split;
				continue;
			}
			line2.Quantity -= quantity;
			line2.LineTotalAmount = line2.Quantity * line2.UnitPrice;
			_db.OrderLines.Add(new OrderLine
			{
				Id = Guid.NewGuid(),
				OrderId = split.Id,
				ProductId = line2.ProductId,
				Quantity = quantity,
				UnitPrice = line2.UnitPrice,
				Note = line2.Note,
				CancelReason = line2.CancelReason,
				KotStation = line2.KotStation,
				// Inherit, don't reset to Pending: this food was already sent to
				// the pass as part of the original quantity. Forcing Pending
				// would invent a KOT the kitchen never asked for and leave the
				// new bill looking un-printed.
				KotStatus = line2.KotStatus,
				LineTotalAmount = quantity * line2.UnitPrice
			});
		}
		if (toTable != null)
		{
			toTable.Status = DiningTableStatus.Occupied;
		}
		// Discount was applied against the PRE-split subtotal, so the share the
		// new half takes has to be measured against that same figure and against
		// the value actually moving across -- not against either order's
		// SubTotalAmount, which is only refreshed by RecalculateTotalsAsync
		// further down (the new order's is still 0 at this point).
		decimal preSplitSubTotal = order.SubTotalAmount;
		decimal movedSubTotal = moves.Sum(((OrderLine Line, decimal Quantity) m) => m.Quantity * m.Line.UnitPrice);
		await _db.SaveChangesAsync(ct);
		await AutoApplyBestOfferAsync(order, ct);
		// Splitting must not change what the customer owes: the two halves have
		// to add back up to the original total. Re-running the offer engine on
		// the new half could award a second discount (or none) against a
		// different subtotal, so carry the original discount across instead.
		if (order.DiscountAmount != 0m)
		{
			await CarryDiscountAcrossSplitAsync(order, split, preSplitSubTotal, movedSubTotal, ct);
		}
		else
		{
			split.DiscountAmount = 0m;
			split.DiscountManagedByUser = false;
			await _db.SaveChangesAsync(ct);
		}
		await AutoApplyBestOfferAsync(split, ct);
		await RecalculateTotalsAsync(order.Id, ct);
		await RecalculateTotalsAsync(split.Id, ct);
		await _auditLogger.LogAsync("Split", "Sales.Orders", order.Id, $"split {moves.Sum(((OrderLine Line, decimal Quantity) m) => m.Quantity)} item(s) out of {order.OrderNumber} into new order {split.OrderNumber}", ct);
		return ToDto(await GetOwnedOrderAsync(split.Id, ct));
	}

	private async Task DeductStockAsync(Order order, CancellationToken ct)
	{
		DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
		foreach (OrderLine line in order.Lines)
		{
			Product product = line.Product;
			if (product.ProductType == ProductType.Service && !product.IsRecipe)
			{
				continue;
			}
			if (product.ProductType == ProductType.Service)
			{
				foreach (ProductBom bomLine in await (from b in _db.ProductBoms.Include((ProductBom b) => b.ComponentProduct)
					where b.FinishedProductId == product.Id && !b.IsDeleted
					select b).ToListAsync(ct))
				{
					Guid warehouseId = bomLine.ComponentProduct.DefaultWarehouseId ?? throw new AppException($"'{bomLine.ComponentProduct.Name}' has no default warehouse — set one before selling '{product.Name}'.");
					_db.StockLedgerEntries.Add(new StockLedgerEntry
					{
						CompanyId = _currentUser.CompanyId,
						WarehouseId = warehouseId,
						ProductId = bomLine.ComponentProductId,
						MovementDate = today,
						QuantityOut = bomLine.Quantity * line.Quantity,
						ReferenceType = StockReferenceType.Order,
						ReferenceId = order.Id,
						CreatedByUserId = _currentUser.UserId
					});
				}
			}
			else
			{
				Guid warehouseId2 = product.DefaultWarehouseId ?? throw new AppException("'" + product.Name + "' has no default warehouse — set one before selling it.");
				_db.StockLedgerEntries.Add(new StockLedgerEntry
				{
					CompanyId = _currentUser.CompanyId,
					WarehouseId = warehouseId2,
					ProductId = product.Id,
					MovementDate = today,
					QuantityOut = line.Quantity,
					ReferenceType = StockReferenceType.Order,
					ReferenceId = order.Id,
					CreatedByUserId = _currentUser.UserId
				});
			}
		}
	}

	/// <summary>How many more units of each product can be sold right now, under
	/// exactly the rules <see cref="AssertStockAvailableAsync"/> enforces at settle
	/// time: the same ledger sums, the same AllowNegativeStock switch, and the same
	/// split (plain Service = nothing behind it, Recipe = its BOM ingredients,
	/// everything else = the product itself). A menu that shows an item as
	/// available can therefore never be contradicted when the cashier closes the
	/// bill.</summary>
	public async Task<IReadOnlyDictionary<Guid, StockAvailability>> GetStockAsync(
		Guid companyId, IReadOnlyCollection<Guid> productIds, CancellationToken ct)
	{
		var result = new Dictionary<Guid, StockAvailability>();
		if (productIds == null || productIds.Count == 0)
			return result;

		var ids = productIds.Distinct().ToList();

		// A shop that allows negative stock sells whatever it likes — close-bill
		// skips its check too, so the menu must not second-guess that choice.
		var allowNegative = await _db.Companies.AsNoTracking()
			.Where(c => c.Id == companyId)
			.Select(c => c.AllowNegativeStock)
			.SingleAsync(ct);
		if (allowNegative)
		{
			foreach (var id in ids)
				result[id] = new StockAvailability(true, null);
			return result;
		}

		var products = await _db.Products.AsNoTracking()
			.Where(p => ids.Contains(p.Id))
			.Select(p => new { p.Id, p.ProductType, p.IsRecipe })
			.ToListAsync(ct);
		var found = products.ToDictionary(p => p.Id);

		var stocked = new List<Guid>();
		var recipes = new List<Guid>();
		foreach (var id in ids)
		{
			if (!found.TryGetValue(id, out var p))
			{
				result[id] = new StockAvailability(false, 0m);   // vanished mid-request
				continue;
			}
			if (p.ProductType == ProductType.Service && !p.IsRecipe)
			{
				result[id] = new StockAvailability(true, null);   // nothing behind it
				continue;
			}
			if (p.ProductType == ProductType.Service)
				recipes.Add(id);
			else
				stocked.Add(id);
		}

		// Recipes are made of components; everything else is checked itself.
		List<(Guid FinishedProductId, Guid ComponentProductId, decimal Quantity)> bom;
		if (recipes.Count == 0)
		{
			bom = new List<(Guid FinishedProductId, Guid ComponentProductId, decimal Quantity)>();
		}
		else
		{
			var rows = await (from b in _db.ProductBoms.AsNoTracking()
							 where recipes.Contains(b.FinishedProductId) && !b.IsDeleted
							 select new { b.FinishedProductId, b.ComponentProductId, b.Quantity })
				.ToListAsync(ct);
			bom = rows.Select(x => (x.FinishedProductId, x.ComponentProductId, x.Quantity)).ToList();
		}

		var ledgerIds = stocked.Union(bom.Select(b => b.ComponentProductId)).ToList();
		var balances = ledgerIds.Count == 0
			? new Dictionary<Guid, decimal>()
			: await _db.StockLedgerEntries.AsNoTracking()
				.Where(e => e.CompanyId == companyId && ledgerIds.Contains(e.ProductId))
				.GroupBy(e => e.ProductId)
				.Select(g => new
				{
					g.Key,
					Balance = g.Sum(e => e.QuantityIn) - g.Sum(e => e.QuantityOut)
				})
				.ToDictionaryAsync(x => x.Key, x => x.Balance, ct);

		foreach (var id in stocked)
		{
			var onHand = balances.GetValueOrDefault(id);
			result[id] = new StockAvailability(onHand >= 1m, onHand);
		}

		foreach (var id in recipes)
		{
			var components = bom.Where(b => b.FinishedProductId == id).ToList();
			// A Recipe with no BOM behind it checks nothing — close-bill does
			// the same (no ingredients means nothing to deduct).
			if (components.Count == 0)
			{
				result[id] = new StockAvailability(true, null);
				continue;
			}
			// How many complete servings the ingredients allow.
			var units = decimal.MaxValue;
			foreach (var component in components)
			{
				if (component.Quantity <= 0) continue;
				var balance = balances.GetValueOrDefault(component.ComponentProductId);
				units = Math.Min(units, Math.Floor(balance / component.Quantity));
			}
			result[id] = new StockAvailability(units >= 1m, units == decimal.MaxValue ? (decimal?)null : units);
		}

		return result;
	}

	/// <summary>When Company.AllowNegativeStock is off, closing a bill must not leave
	/// any stocked product — or, for a Recipe line, any BOM ingredient — with less
	/// than the bill needs on hand. Mirrors DeductStockAsync's per-line semantics
	/// exactly (plain stocked lines check the product itself, Recipe lines check
	/// their scaled ingredients, plain Services check nothing) so a bill that passes
	/// here can never push stock negative when it deducts.</summary>
	private async Task AssertStockAvailableAsync(Order order, CancellationToken ct)
	{
		bool allowNegative = await _db.Companies.Where((Company c) => c.Id == _currentUser.CompanyId).Select((Company c) => c.AllowNegativeStock).SingleAsync(ct);
		if (allowNegative)
		{
			return;
		}
		Dictionary<Guid, decimal> needs = new Dictionary<Guid, decimal>();
		Dictionary<Guid, string> names = new Dictionary<Guid, string>();
		foreach (OrderLine line in order.Lines)
		{
			Product product = line.Product;
			if (product.ProductType == ProductType.Service && !product.IsRecipe)
			{
				continue;
			}
			if (product.ProductType == ProductType.Service)
			{
				var ingredients = await (from b in _db.ProductBoms
					where b.FinishedProductId == product.Id && !b.IsDeleted
					select new { b.ComponentProductId, b.ComponentProduct.Name, b.Quantity })
					.ToListAsync(ct);
				foreach (var item in ingredients)
				{
					needs.TryGetValue(item.ComponentProductId, out decimal current);
					needs[item.ComponentProductId] = current + item.Quantity * line.Quantity;
					names[item.ComponentProductId] = item.Name;
				}
			}
			else
			{
				needs.TryGetValue(product.Id, out decimal current2);
				needs[product.Id] = current2 + line.Quantity;
				names[product.Id] = product.Name;
			}
		}
		if (needs.Count == 0)
		{
			return;
		}
		List<Guid> productIds = needs.Keys.ToList();
		Dictionary<Guid, decimal> onHand = await _db.StockLedgerEntries.Where((StockLedgerEntry e) => e.CompanyId == _currentUser.CompanyId && productIds.Contains(e.ProductId)).GroupBy((StockLedgerEntry e) => e.ProductId).Select((IGrouping<Guid, StockLedgerEntry> g) => new { ProductId = g.Key, Balance = g.Sum((StockLedgerEntry e) => e.QuantityIn) - g.Sum((StockLedgerEntry e) => e.QuantityOut) }).ToDictionaryAsync((a) => a.ProductId, (a) => a.Balance, ct);
		List<string> shortItems = needs.Where((KeyValuePair<Guid, decimal> kv) => onHand.GetValueOrDefault(kv.Key) < kv.Value).Select((KeyValuePair<Guid, decimal> kv) => $"{names[kv.Key]} — needs {kv.Value:0.###}, only {onHand.GetValueOrDefault(kv.Key):0.###} in stock").ToList();
		if (shortItems.Count > 0)
		{
			throw new AppException("Can't close the bill — stock not available: " + string.Join("; ", shortItems) + ". Restock before billing, or allow negative stock in Settings → Business Profile.");
		}
	}

	/// <summary>Splits <paramref name="original"/>'s discount between it and the
	/// new half in proportion to each side's subtotal, then pins the remainder to
	/// the original so the two discounts sum exactly to what was applied before the
	/// split. Keeps "split then pay both halves" equal to "pay one bill".</summary>
	private async Task CarryDiscountAcrossSplitAsync(Order original, Order split, decimal preSplitSubTotal, decimal movedSubTotal, CancellationToken ct)
	{
		decimal originalDiscount = original.DiscountAmount;
		decimal splitShare = (preSplitSubTotal > 0m)
			? Math.Round(originalDiscount * movedSubTotal / preSplitSubTotal, 2)
			: 0m;
		// A share wider than the value actually moved out would invert the total.
		if (splitShare > movedSubTotal)
		{
			splitShare = movedSubTotal;
		}
		if (splitShare < 0m)
		{
			splitShare = 0m;
		}
		split.DiscountAmount = splitShare;
		// Keep the flag only while the split half keeps a real user discount, so
		// AutoApplyBestOfferAsync still gets a chance on a zero-discount half.
		split.DiscountManagedByUser = split.DiscountManagedByUser && splitShare > 0m;
		original.DiscountAmount = originalDiscount - splitShare;
		await _db.SaveChangesAsync(ct);
	}

	private async Task RecalculateTotalsAsync(Guid orderId, CancellationToken ct)
	{
		Order order = await _db.Orders.Include((Order o) => o.Lines.Where((OrderLine l) => !l.IsDeleted)).ThenInclude((OrderLine l) => l.Product).ThenInclude((Product p) => p.Unit)
			.SingleAsync((Order o) => o.Id == orderId, ct);
		Company company = await _db.Companies.SingleAsync((Company c) => c.Id == _currentUser.CompanyId, ct);
		List<OrderLine> liveLines = order.Lines.Where((OrderLine l) => !l.IsDeleted).ToList();
		decimal subTotal = liveLines.Sum((OrderLine l) => l.LineTotalAmount);
		decimal vatable = liveLines.Where((OrderLine l) => l.Product.IsVatApplicable).Sum((OrderLine l) => l.LineTotalAmount);
		decimal vatRate = ((order.BillType == "Pan") ? 0m : company.VatRatePercent);
		decimal vatableDiscount = ((subTotal > 0m) ? Math.Round(order.DiscountAmount * vatable / subTotal, 2) : 0m);
		decimal netVatable = vatable - vatableDiscount;
		decimal vat = Math.Round(netVatable * vatRate / (100m + vatRate), 2);
		decimal rawTotal = subTotal - order.DiscountAmount;
		decimal roundedTotal = Math.Round(rawTotal, 0, MidpointRounding.AwayFromZero);
		order.SubTotalAmount = subTotal;
		order.VatAmount = vat;
		order.RoundOffAmount = roundedTotal - rawTotal;
		order.GrandTotalAmount = roundedTotal;
		await _db.SaveChangesAsync(ct);
	}

	private async Task<string> GenerateOrderNumberAsync(CancellationToken ct)
	{
		Guid companyId = _currentUser.CompanyId;
		int next = (await (from o in _db.Orders
			where o.CompanyId == companyId && o.OrderNumber.StartsWith("ORD-")
			select o.OrderNumber).ToListAsync(ct)).Select((string n) => int.TryParse(n.AsSpan(4), out var result) ? result : 0).DefaultIfEmpty(10000).Max() + 1;
		return $"ORD-{next}";
	}

	private static void EnsureModifiable(Order order)
	{
		OrderStatus status = order.Status;
		if ((uint)(status - 2) <= 1u)
		{
			throw new AppException("Order " + order.OrderNumber + " is closed and can no longer be changed.");
		}
	}

	/// <summary>A line the kitchen has released (Ready) — or already served. It has
	/// left the pass, so the POS is barred from cancelling or reducing it.</summary>
	private static bool IsKitchenReleased(OrderLine line)
		=> line.KotStatus == KotLineStatus.Ready || line.KotStatus == KotLineStatus.Served;

	private async Task EnsureDiningFeatureAsync(CancellationToken ct)
	{
		// Cafe AND Hotel businesses run table service: a hotel's restaurant
		// bills to the room exactly like a cafe's dine-in.
		if (!(await (from c in _db.Companies
			where c.Id == _currentUser.CompanyId
			select c.BusinessType == BusinessType.Cafe || c.BusinessType == BusinessType.Hotel).SingleAsync(ct)))
		{
			throw new AppException("Table service is only available to Cafe and Hotel businesses.");
		}
	}

	private async Task<Order> GetOwnedOrderAsync(Guid id, CancellationToken ct)
	{
		return (await _db.Orders.Include((Order o) => o.Lines.Where((OrderLine l) => !l.IsDeleted)).ThenInclude((OrderLine l) => l.Product).ThenInclude((Product p) => p.Unit)
			.Include((Order o) => o.Payments)
			.Include((Order o) => o.Table)
			.Include((Order o) => o.Customer)
			.SingleOrDefaultAsync((Order o) => o.Id == id && o.CompanyId == _currentUser.CompanyId && !o.IsDeleted, ct)) ?? throw new AppException("Order not found.");
	}

	private async Task<bool> EarnLoyaltyPointsAsync(Order order, CancellationToken ct)
	{
		Party member = order.Customer;
		if (member is null && order.CustomerId.HasValue)
		{
			member = await _db.Parties.FirstOrDefaultAsync(
				(Party p) => p.Id == order.CustomerId.Value && p.CompanyId == _currentUser.CompanyId && !p.IsDeleted, ct);
		}
		if (member is null || member.IsMember != true || string.IsNullOrWhiteSpace(member.Grade))
		{
			return false;
		}
		if (!Enumerable.Contains(MemberGrades.All, member.Grade))
		{
			return false;
		}
		LoyaltySettingsDto scheme = await _loyaltySettings.GetAsync(ct);
		decimal earnRate;
		if (member.Grade == "Platinum")
		{
			earnRate = scheme.PlatinumEarnRate;
		}
		else if (member.Grade == "Gold")
		{
			earnRate = scheme.GoldEarnRate;
		}
		else
		{
			earnRate = scheme.SilverEarnRate;
		}
		if (earnRate <= 0m)
		{
			return false;
		}
		decimal baseAmount = order.SubTotalAmount - order.DiscountAmount;
		decimal points = Math.Round(baseAmount / earnRate, 2, MidpointRounding.AwayFromZero);
		if (points <= 0m)
		{
			return false;
		}
		member.LoyaltyPoints += points;
		await _auditLogger.LogAsync("Earned", "Masters.Parties", member.Id, $"earned {points:0.00} loyalty points on {order.OrderNumber} (Rs. {baseAmount:0.00} at 1pt per Rs. {earnRate:0.##}); balance now {member.LoyaltyPoints:0.00}", ct);
		return true;
	}

	private static string ValidateBsDate(string orderDateBs)
	{
		if (string.IsNullOrWhiteSpace(orderDateBs))
		{
			return null;
		}
		string text = orderDateBs.Trim();
		if (!Regex.IsMatch(text, "^\\d{4}/\\d{2}/\\d{2}$"))
		{
			throw new AppException("Order date (Bikram Sambat) must be in yyyy/MM/dd format.");
		}
		return text;
	}

	private static OrderDto ToDto(Order o)
	{
		return new OrderDto(o.Id, o.OrderNumber, o.OrderType.ToString(), o.TableId, o.Table?.TableNumber, o.GuestCount, o.CustomerId, o.Customer?.Name, o.Status.ToString(), o.SubTotalAmount, o.DiscountAmount, o.VatAmount, o.RoundOffAmount, o.GrandTotalAmount, o.AmountPaid, o.AmountRemaining, o.ChangeAmount, o.Note, o.CancelReason, o.BillType, o.BillNo, o.TerminalName, o.OpenedAtUtc, o.ClosedAtUtc, o.OrderDateBs, o.InvoicePrintCount, o.CbmsSynced, o.CbmsSyncError, (from l in o.Lines
			where !l.IsDeleted
			select new OrderLineDto(l.Id, l.ProductId, l.Product.Name, l.Quantity, l.UnitPrice, l.Note, l.KotStation?.ToString(), l.KotStatus.ToString(), l.LineTotalAmount, l.CancelReason, l.Product.Unit?.Name, l.Product.IsVatApplicable)).ToList(), o.Payments.Select((OrderPayment p) => new OrderPaymentDto(p.Id, p.Amount, p.PaymentMode.ToString(), p.PaidByLabel, p.PaidAtUtc, p.ChequeBankName, p.ChequeNumber, p.ChequeDate, p.EmployeeId)).ToList(), o.DiscountOfferId, o.DiscountOfferName);
	}

	private static OrderDto ToDto(Order o, IReadOnlyDictionary<Guid, DiningTable> tables, IReadOnlyDictionary<Guid, Party> customers, ILookup<Guid, OrderLine> linesByOrder, ILookup<Guid, OrderPayment> paymentsByOrder)
	{
		DiningTable diningTable = ((o.TableId.HasValue && tables.TryGetValue(o.TableId.Value, out DiningTable value)) ? value : null);
		Party party = ((o.CustomerId.HasValue && customers.TryGetValue(o.CustomerId.Value, out Party value2)) ? value2 : null);
		decimal num = paymentsByOrder[o.Id].Sum((OrderPayment p) => p.Amount);
		decimal amountRemaining = o.GrandTotalAmount - num;
		decimal changeAmount = ((o.GrandTotalAmount > 0m && num > o.GrandTotalAmount) ? (num - o.GrandTotalAmount) : 0m);
		return new OrderDto(o.Id, o.OrderNumber, o.OrderType.ToString(), o.TableId, diningTable?.TableNumber, o.GuestCount, o.CustomerId, party?.Name, o.Status.ToString(), o.SubTotalAmount, o.DiscountAmount, o.VatAmount, o.RoundOffAmount, o.GrandTotalAmount, num, amountRemaining, changeAmount, o.Note, o.CancelReason, o.BillType, o.BillNo, o.TerminalName, o.OpenedAtUtc, o.ClosedAtUtc, o.OrderDateBs, o.InvoicePrintCount, o.CbmsSynced, o.CbmsSyncError, (from l in linesByOrder[o.Id]
			where !l.IsDeleted
			select new OrderLineDto(l.Id, l.ProductId, l.Product.Name, l.Quantity, l.UnitPrice, l.Note, l.KotStation?.ToString(), l.KotStatus.ToString(), l.LineTotalAmount, l.CancelReason, l.Product.Unit?.Name, l.Product.IsVatApplicable)).ToList(), paymentsByOrder[o.Id].Select((OrderPayment p) => new OrderPaymentDto(p.Id, p.Amount, p.PaymentMode.ToString(), p.PaidByLabel, p.PaidAtUtc, p.ChequeBankName, p.ChequeNumber, p.ChequeDate, p.EmployeeId)).ToList(), o.DiscountOfferId, o.DiscountOfferName);
	}
}
