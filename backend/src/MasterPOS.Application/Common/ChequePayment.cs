using MasterPOS.Domain.Common;

namespace MasterPOS.Application.Common;

/// <summary>
/// Shared validation + (bankName, chequeNumber, chequeDate) normalisation for
/// Cheque/Pdc payments across the POS, party-payment and purchase flows, so
/// their rules never drift apart: only the two cheque modes carry these
/// details (and then require all three); every other mode must leave them
/// null.
/// </summary>
public static class ChequePayment
{
    public static bool IsCheque(PaymentMode mode) => mode is PaymentMode.Cheque or PaymentMode.Pdc;

    /// <summary>Throws AppException when the given mode/fields mismatch. Returns
    /// the normalised triple callers can store on the payment entity.</summary>
    public static (string BankName, string Number, DateOnly? Date) Validate(
        PaymentMode mode, string? bankName, string? chequeNumber, DateOnly? chequeDate)
    {
        if (IsCheque(mode))
        {
            if (string.IsNullOrWhiteSpace(bankName))
                throw new AppException("A cheque payment requires a bank name.");
            if (string.IsNullOrWhiteSpace(chequeNumber))
                throw new AppException("A cheque payment requires a cheque number.");
            if (chequeDate is null)
                throw new AppException("A cheque payment requires a cheque date.");
            return (bankName.Trim(), chequeNumber.Trim(), chequeDate.Value);
        }

        // Non-cheque modes are explicitly forbidden from carrying cheque detail —
        // a helpful guard against a client sending stale/overlapping fields.
        if (!string.IsNullOrWhiteSpace(bankName) || !string.IsNullOrWhiteSpace(chequeNumber) || chequeDate is not null)
            throw new AppException("Cheque details can only be provided for Cheque or Pdc payment modes.");

        return (string.Empty, string.Empty, null);
    }
}