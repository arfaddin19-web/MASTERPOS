import { apiClient } from './client';
import type { PurchaseInvoiceDto, PurchaseReturnDto, ReturnableItemsDto } from './types';

export async function listInvoices(status?: string) {
  const { data } = await apiClient.get<PurchaseInvoiceDto[]>('/purchase/invoices', { params: { status } });
  return data;
}

export interface NextNumberResponse {
  invoiceNumber: string;
  serial: number;
  fiscalYear: string;
}

export interface NextReturnNumberResponse {
  returnNumber: string;
  serial: number;
  fiscalYear: string;
}

export async function getNextInvoiceNumber(date: string) {
  const { data } = await apiClient.get<NextNumberResponse>('/purchase/invoices/next-number', { params: { date } });
  return data;
}

export async function getInvoice(id: string) {
  const { data } = await apiClient.get<PurchaseInvoiceDto>(`/purchase/invoices/${id}`);
  return data;
}

export async function createInvoice(request: {
  supplierId: string;
  supplierReferenceNo?: string | null;
  invoiceDate: string;
  invoiceDateBs?: string | null;
  paymentTerms?: string | null;
  narration?: string | null;
  billType?: string;
  mode?: string | null;
  discountType?: string;
  discountValue?: number;
  ledgerAccountId?: string | null;
  subLedgerId?: string | null;
}) {
  const { data } = await apiClient.post<PurchaseInvoiceDto>('/purchase/invoices', request);
  return data;
}

export async function updateInvoiceHeader(
  invoiceId: string,
  request: {
    supplierId: string;
    invoiceDate: string;
    invoiceDateBs: string | null;
    supplierReferenceNo?: string | null;
    paymentTerms?: string | null;
    narration?: string | null;
    billType?: string;
    mode?: string | null;
    discountType?: string;
    discountValue?: number;
    ledgerAccountId?: string | null;
    subLedgerId?: string | null;
  },
) {
  const { data } = await apiClient.put<PurchaseInvoiceDto>(`/purchase/invoices/${invoiceId}`, request);
  return data;
}

export async function addInvoiceLine(
  invoiceId: string,
  request: { productId: string | null; unitId: string; quantity: number; rate: number; discountPercent: number; vatPercent: number; accountId?: string | null; description?: string | null; discountType?: string; discountValue?: number },
) {
  const { data } = await apiClient.post<PurchaseInvoiceDto>(`/purchase/invoices/${invoiceId}/lines`, request);
  return data;
}

export async function updateInvoiceLine(
  invoiceId: string,
  lineId: string,
  request: { unitId: string; quantity: number; rate: number; discountPercent: number; vatPercent: number; accountId?: string | null; description?: string | null; discountType?: string; discountValue?: number },
) {
  const { data } = await apiClient.put<PurchaseInvoiceDto>(`/purchase/invoices/${invoiceId}/lines/${lineId}`, request);
  return data;
}

export async function removeInvoiceLine(invoiceId: string, lineId: string) {
  const { data } = await apiClient.delete<PurchaseInvoiceDto>(`/purchase/invoices/${invoiceId}/lines/${lineId}`);
  return data;
}

export async function postInvoice(id: string) {
  const { data } = await apiClient.post<PurchaseInvoiceDto>(`/purchase/invoices/${id}/post`);
  return data;
}

export async function cancelInvoice(id: string) {
  const { data } = await apiClient.post<PurchaseInvoiceDto>(`/purchase/invoices/${id}/cancel`);
  return data;
}

export async function recordInvoicePayment(
  id: string,
  request: { amount: number; paymentMode?: string | null; chequeBankName?: string | null; chequeNumber?: string | null; chequeDate?: string | null; bankAccountId?: string | null },
) {
  const { data } = await apiClient.post<PurchaseInvoiceDto>(`/purchase/invoices/${id}/payments`, request);
  return data;
}

export async function listReturns(status?: string) {
  const { data } = await apiClient.get<PurchaseReturnDto[]>('/purchase/returns', { params: { status } });
  return data;
}

export async function getReturn(id: string) {
  const { data } = await apiClient.get<PurchaseReturnDto>(`/purchase/returns/${id}`);
  return data;
}

export async function getNextReturnNumber(date: string) {
  const { data } = await apiClient.get<NextReturnNumberResponse>('/purchase/returns/next-number', { params: { date } });
  return data;
}

export async function getReturnableItems(invoiceId: string) {
  const { data } = await apiClient.get<ReturnableItemsDto>('/purchase/returns/returnable-items', { params: { invoiceId } });
  return data;
}

export async function createReturn(request: {
  supplierId: string;
  originalPurchaseInvoiceId?: string | null;
  returnDate: string;
  returnDateBs?: string | null;
  narration?: string | null;
  mode?: string | null;
}) {
  const { data } = await apiClient.post<PurchaseReturnDto>('/purchase/returns', request);
  return data;
}

export async function updateReturnHeader(
  returnId: string,
  request: {
    supplierId: string;
    originalPurchaseInvoiceId?: string | null;
    returnDate: string;
    returnDateBs: string | null;
    narration?: string | null;
    mode?: string | null;
  },
) {
  const { data } = await apiClient.put<PurchaseReturnDto>(`/purchase/returns/${returnId}`, request);
  return data;
}

export async function addReturnLine(
  returnId: string,
  request: { productId: string | null; unitId: string; quantity: number; rate: number; vatPercent: number; discountPercent?: number; accountId?: string | null; description?: string | null; discountType?: string; discountValue?: number },
) {
  const { data } = await apiClient.post<PurchaseReturnDto>(`/purchase/returns/${returnId}/lines`, request);
  return data;
}

export async function updateReturnLine(
  returnId: string,
  lineId: string,
  request: { unitId: string; quantity: number; rate: number; vatPercent: number; discountPercent?: number; description?: string | null; discountType?: string; discountValue?: number },
) {
  const { data } = await apiClient.put<PurchaseReturnDto>(`/purchase/returns/${returnId}/lines/${lineId}`, request);
  return data;
}

export async function removeReturnLine(returnId: string, lineId: string) {
  const { data } = await apiClient.delete<PurchaseReturnDto>(`/purchase/returns/${returnId}/lines/${lineId}`);
  return data;
}

export async function postReturn(id: string) {
  const { data } = await apiClient.post<PurchaseReturnDto>(`/purchase/returns/${id}/post`);
  return data;
}

export async function cancelReturn(id: string) {
  const { data } = await apiClient.post<PurchaseReturnDto>(`/purchase/returns/${id}/cancel`);
  return data;
}
