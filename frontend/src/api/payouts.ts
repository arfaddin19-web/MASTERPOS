import { apiClient } from './client';
import type { CreatePayoutRequest, PayoutDto } from './types';

export async function listPayouts(fromDate?: string, toDate?: string) {
  const { data } = await apiClient.get<PayoutDto[]>('/payouts', { params: { fromDate, toDate } });
  return data;
}

export async function createPayout(request: CreatePayoutRequest) {
  const { data } = await apiClient.post<PayoutDto>('/payouts', request);
  return data;
}

export async function voidPayout(id: string) {
  const { data } = await apiClient.delete<PayoutDto>(`/payouts/${id}`);
  return data;
}