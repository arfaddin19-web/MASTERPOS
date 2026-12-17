namespace MasterPOS.Domain.Common;

// Every enum here maps 1:1 to a CHECK (... IN (...)) constraint in the
// database schema. Infrastructure/EfConfigurations stores them as the same
// NVARCHAR values via HasConversion<string>() — so the column stays
// readable directly in SSMS, and C# still gets compile-time safety instead
// of magic strings.

public enum BusinessType { Cafe, Trading, Hotel }

public enum TaxRegistrationType { Vat, Pan }

public enum PermissionModule { Billing, Masters, Inventory, Transactions, Reports, Workforce, Settings }

/// <summary>One permission row per app *page* (vs the old coarse 7 modules).
/// Every value maps to a UI section — see PermissionFeatures.ModuleFor()
/// in the Application layer — and the frontend mirrors this exact list so the
/// matrix editor, nav hiding and route guards all agree. Adding a value here
/// forces it into the matrix: RoleService validation requires every feature
/// to be present on every role write.</summary>
public enum PermissionFeature
{
    Order = 1, Billing = 2,
    Product = 3, Unit = 4, Category = 5, ProductGroup = 6, Bom = 7,
    Party = 8, Member = 9, Table = 10, Warehouse = 11, DiscountOffer = 12,
    Purchase = 13, PurchaseReturn = 14, StockTransfer = 15, StockAdjustment = 16, OpeningStock = 17, StockSettlement = 50,
    Report = 18,
    AccountLedger = 19, AccountSubLedger = 20, AccountGroup = 21,
    JournalVoucher = 22, PaymentVoucher = 23, ReceiptVoucher = 24,
    BalanceConfirmation = 25, BankReconciliation = 26, PartyReconciliation = 27,
    OpeningBalance = 52,
    Employee = 28, ShiftRoster = 29, Attendance = 30, Leave = 31, Advance = 32,
    SalaryStructure = 33, Payroll = 34,
    User = 35, Utility = 36, BusinessSetting = 37,
    Dashboard = 38,
    // Hotel (HMS)
    HotelRoomType = 39, HotelRoom = 40, HotelRatePlan = 41,
    HotelGuestCategory = 42, HotelCurrency = 43, HotelCancellationPolicy = 44,
    // Hotel (HMS) Phase 2 — Front Desk
    HotelGuest = 45, HotelReservation = 46, HotelFrontDesk = 47,
    HotelHousekeeping = 48, HotelNightAudit = 49,
    // Hotel (HMS) Banquet — halls, packages, event bookings
    HotelBanquet = 53,
    // Appointments (barber/salon booking)
    Appointment = 51,
}

/// <summary>Where an event booking stands: Booked (taken, awaiting
/// confirmation) → Confirmed → Completed, with Cancelled reachable from the
/// first two. Completed/Cancelled are terminal.</summary>
public enum BanquetBookingStatus { Booked, Confirmed, Completed, Cancelled }

public enum OrderType { DineIn, Takeaway, Delivery, Counter }

public enum OrderStatus { Open, PartiallyPaid, Paid, Cancelled, OnHold }

public enum KotStation { Kitchen, Bar }

/// <summary>While a ticket is grouped by station, the kind names the document
/// the station receives: Kitchen = KOT, Bar = BOT. Kept as its own column so
/// reports/print formats can distinguish them without hard-coding station
/// names.</summary>
public enum KotTicketKind { Kot, Bot }

/// <summary>
/// Drives which fields/tabs the product form shows and how a sale affects
/// stock. Inventory = sellable and/or a Service-Recipe's BOM ingredient.
/// Service = a service item that may optionally be a Recipe — a non-stock
/// line; when IsRecipe is set on the product it is a composite item built
/// from a BOM of Inventory components, and selling one deducts the
/// components, not itself. Consumable = stocked for internal operational use
/// only (thermal rolls, stationery) — never sold, never a BOM ingredient.
/// Raw = a stocked input (uncooked/raw material) that is never shown in the
/// POS, but is purchasable and inventoried.
/// </summary>
public enum ProductType { Inventory, Service, Consumable, Raw }

public enum KotLineStatus { Pending, Sent, Preparing, Ready, Served }

/// <summary>Cheque is a same-day/presented cheque; Pdc is a Post-Dated
/// Cheque held until its cheque date. Both require the cheque-detail fields
/// (bank name, cheque number, cheque date) on the payment record, and are
/// posted to the "Cheques in Hand" account rather than settled cash/bank at
/// recognition time. StaffCredit is the employee-dining voucher mode — the
/// meal isn't cash collected at the register, it accumulates as an open
/// due on the employee (drives the Staff Credit Receivable ledger, then
/// payroll recovery). Credit is the customer charged-to-account mode — the
/// bill carries no cash collected at the register, it becomes a receivable
/// against the named customer (Sundry Debtors) that a later Received party
/// payment settles. RoomCharge is the hotel guest's room-folio mode — the bill
/// is not settled at the register, it lands as a charge on the in-house
/// guest's folio (Sales.FolioCharges.SourceOrderId) and is collected at
/// check-out, so it books to Sundry Debtors exactly like Credit but names a
/// ROOM, not a Party.</summary>
public enum PaymentMode { Cash, Card, ESewa, Khalti, BankTransfer, Fonepay, Cheque, Pdc, StaffCredit, Credit, RoomCharge }

/// <summary>Shared by PurchaseInvoice, PurchaseReturn and JournalEntry.</summary>
public enum DocumentStatus { Draft, Posted, Cancelled }

/// <summary>What a purchase document may carry. Trading lines buy a Product
/// (stocked or Consumable). NonTrading lines pay an Expense-ledger account
/// (stationery, printing, shop supplies...). Mixed allows both kinds on one
/// document — for a single supplier bill that mixes goods and supplies.</summary>
public enum PurchaseInvoiceMode { Trading, NonTrading, Mixed }

public enum PartyType { Supplier, Customer, Both }

// ---- Online ordering (public website -> cloud tenant) ----

/// <summary>FULFILMENT progress of a web order — deliberately separate from
/// <see cref="OrderStatus"/>, which tracks payment. A customer can be Paid
/// (money in) while still Received/Preparing (food not out the door), so the
/// two ladders move independently and live in different tables.</summary>
public enum WebFulfilmentStatus { Received, Preparing, OutForDelivery, Delivered, Cancelled }

/// <summary>How a web order was (or is being) paid. Pending covers both "cash
/// on delivery, not collected yet" and "Fonepay QR shown, not scanned yet" —
/// the two are told apart by <c>WebOrder.FonepayPrn</c> being null.</summary>
public enum WebPaymentStatus { Pending, Paid, Failed, Refunded }

/// <summary>The payment method the CUSTOMER chose at checkout. <c>Cash</c> means
/// cash on delivery/handover — no money moves online, the rider or the counter
/// collects. <c>Fonepay</c>/<c>ESewa</c> mean an online attempt exists (see
/// <c>Web.PaymentAttempts</c>); the bill only counts as settled when an attempt
/// reports Paid.</summary>
public enum WebPaymentMethod { Cash, Fonepay, ESewa }

/// <summary>Lifecycle of ONE online payment attempt against a web order.
/// Initiated = the QR/payment page was created and nothing has arrived yet;
/// Paid = the provider confirmed and the money is recorded on the bill;
/// Failed = rejected or abandoned. A customer may try again, which starts a
/// NEW row — attempts are never reused, so the history stays honest.</summary>
public enum WebPaymentAttemptStatus { Initiated, Paid, Failed }

public enum BalanceType { Dr, Cr }

public enum AccountType { Asset, Liability, Equity, Income, Expense }

public enum DiscountType { Percent, Amount }

public enum StockReferenceType { PurchaseInvoice, PurchaseReturn, Order, SalesReturn, Adjustment, TransferOut, TransferIn, OpeningStock, Settlement }

public enum StockTransferStatus { Draft, InTransit, Completed, Cancelled }

public enum OpeningStockStatus { Draft, Posted }

public enum PartyPaymentDirection { Paid, Received }

public enum PartyPaymentReferenceType { PurchaseInvoice, PurchaseReturn, OpeningBalance }

public enum AttendanceStatus { Present, Late, Absent, OnLeave }

/// <summary>Monthly verification of an employee's attendance before it is fed
/// to payroll. Open = never finalized; Finalized = locked and usable by
/// payroll; Reopened = was finalized, then an authorized user reopened it for
/// corrections (tracked via ReopenedBy/At/Reason) — edits are allowed again,
/// and a fresh finalize flips it back to Finalized.</summary>
public enum AttendanceFinalizationStatus { Open, Finalized, Reopened }

public enum LeaveStatus { Pending, Approved, Rejected }

public enum AdvanceStatus { Open, PartiallyRecovered, Recovered }

/// <summary>The two kinds of debt an employee can owe the company, both
/// recovered from payroll the same way (FIFO across age): a cash Advance
/// drawn before payday, or a StaffCredit meal put on the employee's tab at
/// the register. Combined they are the employee's "due" balance.</summary>
public enum DuesType { Advance, StaffCredit }

/// <summary>The payroll run lifecycle: Draft (created, editable) → Calculated
/// (numbers fixed by the calculator) → Reviewed (checked by a reviewer) →
/// Approved (authorized by an approver) → Paid (money moved: advances and
/// staff-credit dues recovered, journal posted). A run can be Cancelled from
/// any pre-Approved stage — nothing has been disbursed yet. Approved freezes
/// the figures; Paid is terminal. The legacy 'Completed' status from before
/// the lifecycle was introduced maps to 'Paid'.</summary>
public enum PayrollRunStatus { Draft, Calculated, Reviewed, Approved, Paid, Cancelled }

public enum PayrollLineStatus { Ready, LeaveDeduction, AttendancePending }

/// <summary>Monthly is the regular payroll cycle; FestivalBonus is the
/// once-a-year Dashain-style bonus batch — same PayrollRun/PayrollRunLine
/// shape, a different, much simpler calculation (see PayrollRunService).</summary>
public enum PayrollRunType { Monthly, FestivalBonus }

/// <summary>Drives which Nepal income-tax slab table a TDS calculation
/// reads — the government publishes a wider "Couple" band than "Single".</summary>
public enum MaritalStatus { Single, Couple }

/// <summary>The kind of employment agreement captured by a contract — drives
/// how the contract is dated/valued in the Employee → Contract → Joining flow.</summary>
public enum EmployeeContractType { Probation, Permanent, FixedTerm, Temporary, Intern }

/// <summary>The two sides of the Salary Structure — Earning adds to monthly
/// pay, Deduction reduces it before net pay is computed.</summary>
public enum SalaryComponentType { Earning, Deduction }

public enum PrinterType { Receipt, Kot }

public enum BackupStatus { Success, Failed }

// ---------------------------------------------------------------------------
// Hotel (HMS) module enums. Same convention as above: the member name is the
// exact NVARCHAR value stored (HasConversion<string>() + a CHECK constraint).
// ---------------------------------------------------------------------------

/// <summary>Bed configuration of a Room Type (design recap 3.1).</summary>
public enum BedType { Single, Double, Twin, King }

/// <summary>Meal plan carried by a Rate Plan (recap 3.4). A label only in v1 —
/// no automatic revenue split.</summary>
public enum MealPlan { EP, CP, MAP, AP }

/// <summary>Unit the free-cancellation window is expressed in (recap 3.5).</summary>
public enum FreeCancelUnit { Days, Hours }

/// <summary>How a late-cancellation or no-show charge is computed (recap 3.5).</summary>
public enum CancellationChargeType { None, FirstNight, PercentOfStay, FixedAmount }

/// <summary>Guest identity document kind (HMS Phase 2 — Guest master).</summary>
public enum GuestIdType { Citizenship, Passport, DrivingLicense, Other }

/// <summary>Where a reservation came from (HMS Phase 2 — Front Desk).</summary>
public enum ReservationSource { WalkIn, Phone, Online, Agent, Other }

/// <summary>Reservation lifecycle. Confirmed/Hold → CheckedIn → CheckedOut;
/// Cancelled/NoShow are terminal. Tentative is an unpaid hold.</summary>
public enum ReservationStatus { Tentative, Confirmed, CheckedIn, CheckedOut, Cancelled, NoShow }

/// <summary>Live occupancy of a physical room (HMS Phase 2 — room board).</summary>
public enum RoomOccupancyStatus { Vacant, Occupied, OutOfOrder }

/// <summary>Housekeeping state of a room (HMS Phase 2 — housekeeping).</summary>
public enum RoomHousekeepingStatus { Clean, Dirty, Inspected }

/// <summary>A stay record created at check-in (HMS Phase 2 — Front Desk).</summary>
public enum RoomStayStatus { InHouse, CheckedOut, NoShow }

/// <summary>Lifecycle of a guest folio (the running bill of one stay).
/// Open while the guest is in house, Settled when the balance is cleared and
/// the stay checked out.</summary>
public enum FolioStatus { Open, Settled, Void }

/// <summary>What a folio charge represents — a room night posted by the night
/// audit, a restaurant/bar transfer, laundry, an extra service or a manual
/// miscellaneous posting.</summary>
public enum FolioChargeType { Room, Restaurant, Laundry, Service, Other }

/// <summary>How a folio payment was tendered (design recap — bill settlement).
/// Company = "credit to company" (settled to the guest's company account).</summary>
public enum FolioPaymentMode { Cash, Card, Qr, Company, Bank, Other }

/// <summary>Lifecycle of a client booking (appointment module). Booked →
/// Completed is the happy path; Cancelled (client or shop called it off) and
/// NoShow (client never arrived) are terminal states kept for the status
/// report. Only non-Cancelled bookings block an overlapping time slot.</summary>
public enum AppointmentStatus { Booked, Completed, Cancelled, NoShow }
