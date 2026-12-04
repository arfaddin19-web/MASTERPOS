import { apiClient } from './client';

export interface CbmsSyncResultDto {
  success: boolean;
  error: string | null;
  syncedAtUtc: string | null;
  responseCode?: string | null;
}

export async function retryCbmsBill(orderId: string) {
  const { data } = await apiClient.post<CbmsSyncResultDto>(`/cbms/bill/${orderId}/retry`);
  return data;
}

export async function retryCbmsReturn(returnId: string) {
  const { data } = await apiClient.post<CbmsSyncResultDto>(`/cbms/return/${returnId}/retry`);
  return data;
}