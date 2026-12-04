import { apiClient } from './client';

export interface ReconciliationSavePayload {
  kind: string;
  asOfDate: string;
  refId: string | null;
  refName: string | null;
  bookBalance: number;
  depositsInTransit: number;
  outstandingIssued: number;
  closingBalance: number;
  adjustments: number;
  enteredBalance: number;
  isReconciled: boolean;
}

export interface ReconciliationSavedDto {
  id: string;
  kind: string;
  asOfDate: string;
  refId: string | null;
  refName: string | null;
  bookBalance: number;
  depositsInTransit: number;
  outstandingIssued: number;
  closingBalance: number;
  adjustments: number;
  enteredBalance: number;
  isReconciled: boolean;
  savedAtUtc: string;
  savedBy: string | null;
}

export async function listReconciliations(kind: string) {
  const { data } = await apiClient.get<ReconciliationSavedDto[]>('/reconciliation', { params: { kind } });
  return data;
}

export async function saveReconciliation(payload: ReconciliationSavePayload) {
  const { data } = await apiClient.post<ReconciliationSavedDto>('/reconciliation', payload);
  return data;
}

export async function deleteReconciliation(id: string) {
  await apiClient.delete(`/reconciliation/${id}`);
}