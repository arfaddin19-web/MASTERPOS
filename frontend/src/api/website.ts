import { apiClient } from './client';
import type { DeliveryZoneDto, WebOrderAdminDto } from './types';

// The website's ADMIN panel (Website → Orders / Delivery areas). Authenticated
// like every other staff API — the anonymous /api/web routes are the ones the
// public site uses (see aqsa-kitchen/js/order.js).

export interface DeliveryZoneInput {
  name: string;
  area?: string | null;
  fee: number;
  minOrder?: number | null;
  isActive?: boolean;
  sortOrder?: number;
}

export async function listWebOrders() {
  const { data } = await apiClient.get<WebOrderAdminDto[]>('/website/orders');
  return data;
}

/** Moves one web order along Received → Preparing → OutForDelivery →
 *  Delivered (or Cancelled, which also cancels the POS bill). */
export async function updateWebOrderFulfilment(id: string, status: string, note?: string) {
  await apiClient.patch(`/website/orders/${id}/fulfilment`, { status, note: note || null });
}

/** Takes the money back off a paid web order — the payments come off the POS
 *  bill through the ordinary removal path, so the books stay honest. */
export async function refundWebOrder(id: string) {
  await apiClient.post(`/website/orders/${id}/refund`);
}

export async function listDeliveryZones() {
  const { data } = await apiClient.get<DeliveryZoneDto[]>('/website/delivery-zones');
  return data;
}

export async function createDeliveryZone(input: DeliveryZoneInput) {
  const { data } = await apiClient.post<DeliveryZoneDto>('/website/delivery-zones', input);
  return data;
}

export async function updateDeliveryZone(id: string, input: DeliveryZoneInput) {
  const { data } = await apiClient.put<DeliveryZoneDto>(`/website/delivery-zones/${id}`, input);
  return data;
}

export async function deleteDeliveryZone(id: string) {
  await apiClient.delete(`/website/delivery-zones/${id}`);
}
