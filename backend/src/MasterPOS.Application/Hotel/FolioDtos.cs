namespace MasterPOS.Application.Hotel;

// ---------------------------------------------------------------------------
// Hotel / HMS — Folio (guest bill): posted charges, payments, balance and
// settlement (design recap — POS billing "Room" / bill & settle).
// ---------------------------------------------------------------------------

public class FolioChargeDto
{
    public Guid Id { get; set; }
    public string ChargeType { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? BusinessDate { get; set; }
    public Guid? SourceOrderId { get; set; }
    /// <summary>The charge this row reverses (null on an original posting).</summary>
    public Guid? SourceChargeId { get; set; }
    public DateTime PostedAtUtc { get; set; }
}

public class FolioPaymentDto
{
    public Guid Id { get; set; }
    public string PaymentMode { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public string? Notes { get; set; }
    /// <summary>The payment this row refunds (null on an original receipt).</summary>
    public Guid? RefundOfPaymentId { get; set; }
}

/// <summary>Reason carried by every folio correction (void charge, refund
/// payment, void folio) — the audit trail and the printed bill both show it.</summary>
public class FolioCorrectionRequest
{
    public string Reason { get; set; } = "";
}

/// <summary>Pays back a bill's excess credit (review D4) — reason mandatory,
/// the tender to refund in optional (defaults to Cash).</summary>
public class RefundExcessRequest
{
    public string Reason { get; set; } = "";
    public string? PaymentMode { get; set; }
    /// <summary>Required when PaymentMode is "Company".</summary>
    public Guid? CompanyPartyId { get; set; }
}

public class FolioDto
{
    public Guid Id { get; set; }
    public Guid RoomStayId { get; set; }
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = "";
    public string RoomNumber { get; set; } = "";
    public string RoomTypeName { get; set; } = "";
    public DateOnly? CheckInDate { get; set; }
    public DateOnly? ExpectedCheckOut { get; set; }
    public decimal NightlyRate { get; set; }
    public string Status { get; set; } = "";
    public DateTime OpenedAtUtc { get; set; }
    public DateTime? SettledAtUtc { get; set; }
    public decimal AdvanceAmount { get; set; }
    public decimal TotalCharges { get; set; }
    public decimal PaymentsTotal { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal Balance { get; set; }
    /// <summary>Company's service-charge % (0 = off) — hotel billing.</summary>
    public decimal ServiceChargePercent { get; set; }
    /// <summary>Service charge not yet posted as a line: what the settle will
    /// add (or remove, if charges were voided after it posted). Already
    /// included in TotalCharges/Balance — the guest sees the true amount due
    /// BEFORE settling; this drops to 0 once the real line exists.</summary>
    public decimal ServiceChargeAdjustment { get; set; }
    /// <summary>Company requires the minibar check before settling.</summary>
    public bool MinibarCheckRequired { get; set; }
    /// <summary>The shared group bill this folio belongs to, if any.</summary>
    public Guid? MasterFolioId { get; set; }
    /// <summary>Its name, for the bill's chip — null when standalone.</summary>
    public string? MasterFolioName { get; set; }
    public List<FolioChargeDto> Charges { get; set; } = new();
    public List<FolioPaymentDto> Payments { get; set; } = new();
}

public class FolioSummaryDto
{
    public Guid Id { get; set; }
    public Guid RoomStayId { get; set; }
    public string RoomNumber { get; set; } = "";
    public string GuestName { get; set; } = "";
    public string Status { get; set; } = "";
    /// <summary>The group bill this bill belongs to, if any — lets the
    /// "add bill" pickers exclude already-linked bills.</summary>
    public Guid? MasterFolioId { get; set; }
    public decimal TotalCharges { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal Balance { get; set; }
    public DateTime OpenedAtUtc { get; set; }
}

public class PostFolioChargeRequest
{
    public string? ChargeType { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public string? BusinessDate { get; set; }
    public Guid? SourceOrderId { get; set; }
}

public class AddFolioPaymentRequest
{
    public string? PaymentMode { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    /// <summary>Required when PaymentMode is "Company" — the corporate account
    /// the charge goes to (city ledger).</summary>
    public Guid? CompanyPartyId { get; set; }
}

public class SettleFolioRequest
{
    public string? PaymentMode { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    /// <summary>Required when the company has MinibarCheckRequired on.</summary>
    public bool MinibarChecked { get; set; }
    /// <summary>Required when PaymentMode is "Company" — the city-ledger
    /// account the settlement is charged to.</summary>
    public Guid? CompanyPartyId { get; set; }
}
