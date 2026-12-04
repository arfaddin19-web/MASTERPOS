import { apiClient } from './client';
import type { BillableSaleDto, BillSerialState, DiscountOfferDto, KitchenTicketDto, NextCreditNoteNumberDto, OrderDto, ReturnableBillDto, SalesReturnDto } from './types';

export async function getBillSerialState() {
  const { data } = await apiClient.get<BillSerialState>('/sales/orders/bill-serial-state');
  return data;
}

export async function listBillableSales(date: string) {
  const { data } = await apiClient.get<BillableSaleDto[]>('/sales/returns/billable', { params: { date } });
  return data;
}

export async function getReturnableBill(orderId: string) {
  const { data } = await apiClient.get<ReturnableBillDto>(`/sales/returns/billable/${orderId}`);
  return data;
}

export async function getNextCreditNoteNumber() {
  const { data } = await apiClient.get<NextCreditNoteNumberDto>('/sales/returns/next-number');
  return data;
}

export async function postSalesReturn(orderId: string, reason: string, lines: { orderLineId: string; quantity: number }[]) {
  const { data } = await apiClient.post<SalesReturnDto>('/sales/returns', { orderId, reason, lines });
  return data;
}

export async function listSalesReturns(fromDate?: string, toDate?: string) {
  const { data } = await apiClient.get<SalesReturnDto[]>('/sales/returns', { params: { fromDate, toDate } });
  return data;
}

export async function getSalesReturn(id: string) {
  const { data } = await apiClient.get<SalesReturnDto>(`/sales/returns/${id}`);
  return data;
}

/** Atomically increments the credit note's print count (original + reprints)
 *  and returns the new count the slip's "Copy of Invoice (n)" label derives
 *  from — the credit-note twin of registerInvoicePrint for bills. */
export async function registerCreditNotePrint(id: string) {
  const { data } = await apiClient.post<number>(`/sales/returns/${id}/register-print`);
  return data;
}

export async function listOpenOrders() {
  const { data } = await apiClient.get<OrderDto[]>('/sales/orders');
  return data;
}

export async function getOrder(id: string) {
  const { data } = await apiClient.get<OrderDto>(`/sales/orders/${id}`);
  return data;
}

/** Atomically increments the settled bill's invoice print count (original +
 *  reprints) and returns the new count the slip's copy label derives from. */
export async function registerInvoicePrint(orderId: string) {
  const { data } = await apiClient.post<number>(`/sales/orders/${orderId}/register-invoice-print`);
  return data;
}

export async function createOrder(request: { orderType: string; tableId?: string | null; guestCount?: number | null; customerId?: string | null; note?: string | null; terminalName?: string | null }) {
  const { data } = await apiClient.post<OrderDto>('/sales/orders', request);
  return data;
}

export async function addLine(orderId: string, request: { productId: string; quantity: number; note?: string | null }) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/lines`, request);
  return data;
}

export async function updateLine(orderId: string, lineId: string, request: { quantity: number; note?: string | null; reason?: string | null }) {
  const { data } = await apiClient.put<OrderDto>(`/sales/orders/${orderId}/lines/${lineId}`, request);
  return data;
}

export async function removeLine(orderId: string, lineId: string, reason: string) {
  const { data } = await apiClient.delete<OrderDto>(`/sales/orders/${orderId}/lines/${lineId}`, { data: { reason } });
  return data;
}

export async function updateOrderNote(orderId: string, note: string | null) {
  const { data } = await apiClient.put<OrderDto>(`/sales/orders/${orderId}/note`, { note });
  return data;
}

export async function applyManualDiscount(orderId: string, discountType: 'Percent' | 'Amount', value: number) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/discount/manual`, { discountType, value });
  return data;
}

export async function applyDiscountOffer(orderId: string, discountOfferId: string) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/discount/offer`, { discountOfferId });
  return data;
}

export async function clearDiscount(orderId: string) {
  const { data } = await apiClient.delete<OrderDto>(`/sales/orders/${orderId}/discount`);
  return data;
}

export async function printKot(orderId: string) {
  const { data } = await apiClient.post(`/sales/orders/${orderId}/kot`);
  return data;
}

export async function reprintKot(orderId: string) {
  const { data } = await apiClient.post(`/sales/orders/${orderId}/kot/reprint`);
  return data;
}

/** Kitchen display feed: open orders with in-flight Sent/Preparing/Ready lines
 *  for the given station ('Kitchen' | 'Bar'), or both when omitted. */
export async function listKitchenTickets(station?: string | null) {
  const { data } = await apiClient.get<KitchenTicketDto[]>('/sales/kitchen/tickets', {
    params: station ? { station } : undefined,
  });
  return data;
}

/** Kitchen marks the line as done/released — the POS is then barred from
 *  cancelling or reducing it. */
export async function releaseKitchenLine(orderId: string, lineId: string) {
  const { data } = await apiClient.post<KitchenTicketDto>(`/sales/kitchen/orders/${orderId}/lines/${lineId}/release`);
  return data;
}

/** Undo an accidental release — back into the prep queue. */
export async function unreleaseKitchenLine(orderId: string, lineId: string) {
  const { data } = await apiClient.post<KitchenTicketDto>(`/sales/kitchen/orders/${orderId}/lines/${lineId}/unrelease`);
  return data;
}

export async function addPayment(
  orderId: string,
  request: { amount: number; paymentMode: string; paidByLabel?: string | null; chequeBankName?: string | null; chequeNumber?: string | null; chequeDate?: string | null; employeeId?: string | null; customerId?: string | null; roomStayId?: string | null },
) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/payments`, request);
  return data;
}

export async function holdOrder(orderId: string) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/hold`);
  return data;
}

export async function resumeOrder(orderId: string) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/resume`);
  return data;
}

export async function cancelOrder(orderId: string, reason: string) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/cancel`, { reason });
  return data;
}

export async function closeBill(orderId: string, billType: 'Pan' | 'Vat', customerId?: string | null, terminalName?: string | null) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/close-bill`, { billType, customerId: customerId || null, terminalName: terminalName || null });
  return data;
}

export async function removePayment(orderId: string, paymentId: string) {
  const { data } = await apiClient.delete<OrderDto>(`/sales/orders/${orderId}/payments/${paymentId}`);
  return data;
}

export async function transferOrder(orderId: string, toTableId: string) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/transfer`, { toTableId });
  return data;
}

export async function mergeOrder(targetOrderId: string, sourceOrderId: string) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${targetOrderId}/merge`, { sourceOrderId });
  return data;
}

export async function splitOrder(orderId: string, lines: { lineId: string; quantity: number }[], toTableId?: string | null, guestCount?: number | null) {
  const { data } = await apiClient.post<OrderDto>(`/sales/orders/${orderId}/split`, { lines, toTableId, guestCount });
  return data;
}

export async function listDiscountOffers(activeOnly = true) {
  const { data } = await apiClient.get<DiscountOfferDto[]>('/sales/discount-offers', { params: { activeOnly } });
  return data;
}

export interface UpsertDiscountOfferRequest {
  name: string;
  discountType: 'Percent' | 'Amount';
  value: number;
  validFrom?: string | null;
  validTo?: string | null;
  dailyStartTime?: string | null;
  dailyEndTime?: string | null;
  applyToAllProducts?: boolean;
  productIds?: string[];
  productGroupIds?: string[];
}

export async function createDiscountOffer(request: UpsertDiscountOfferRequest) {
  const { data } = await apiClient.post<DiscountOfferDto>('/sales/discount-offers', request);
  return data;
}

export async function updateDiscountOffer(id: string, request: UpsertDiscountOfferRequest) {
  const { data } = await apiClient.put<DiscountOfferDto>(`/sales/discount-offers/${id}`, request);
  return data;
}

export async function setDiscountOfferActive(id: string, isActive: boolean) {
  const { data } = await apiClient.patch<DiscountOfferDto>(`/sales/discount-offers/${id}/active`, { isActive });
  return data;
}

export async function deleteDiscountOffer(id: string) {
  await apiClient.delete(`/sales/discount-offers/${id}`);
}
