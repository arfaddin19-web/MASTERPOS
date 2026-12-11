using MasterPOS.Domain.Common;
using MasterPOS.Domain.Web;

namespace MasterPOS.Application.Web;

/// <summary>What the payment ladder of a web order SHOULD say.
///
/// <c>Web.Orders.PaymentStatus</c> only moves when the WEBSITE learns
/// something (a provider confirming a QR). A cash-on-delivery order settled at
/// the counter — rider collects, cashier closes the bill — teaches the website
/// nothing, so the stored value would keep saying "Pending" long after the
/// money arrived and the tracker would lie to the customer.
///
/// So the displayed status is derived: a stored Refunded/Failed always wins
/// (only the website can produce those), otherwise "the bill is fully paid"
/// reads as Paid regardless of who collected it.</summary>
public static class WebOrderStatus
{
    public static WebPaymentStatus EffectivePayment(WebOrder web)
    {
        if (web.PaymentStatus == WebPaymentStatus.Refunded
            || web.PaymentStatus == WebPaymentStatus.Failed)
            return web.PaymentStatus;

        var order = web.Order;
        if (order != null
            && order.Payments is { Count: > 0 }
            && order.AmountPaid >= order.GrandTotalAmount)
            return WebPaymentStatus.Paid;

        return web.PaymentStatus;
    }
}
