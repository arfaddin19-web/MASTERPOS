import { apiClient } from './client';
import type { TerminalDto } from './types';

export async function listTerminals(params?: { branchId?: string; activeOnly?: boolean }) {
  const { data } = await apiClient.get<TerminalDto[]>('/masters/terminals', { params });
  return data;
}

export async function createTerminal(request: { branchId: string; name: string }) {
  const { data } = await apiClient.post<TerminalDto>('/masters/terminals', request);
  return data;
}

export async function updateTerminal(id: string, request: { name: string }) {
  const { data } = await apiClient.put<TerminalDto>(`/masters/terminals/${id}`, request);
  return data;
}

export async function renameTerminal(id: string, name: string) {
  return updateTerminal(id, { name });
}

export async function setTerminalActive(id: string, isActive: boolean) {
  const { data } = await apiClient.put<TerminalDto>(`/masters/terminals/${id}/active`, { isActive });
  return data;
}

export async function deleteTerminal(id: string) {
  await apiClient.delete(`/masters/terminals/${id}`);
}