import { apiClient } from './client';
import type { ClosedSessionDto, CloseSessionRequest, OpenSessionListDto, OpenSessionRequest, PosSessionSummaryDto } from './types';

export async function openSession(request: OpenSessionRequest) {
  const { data } = await apiClient.post<PosSessionSummaryDto>('/pos-sessions/open', request);
  return data;
}

export async function listOpenSessions() {
  const { data } = await apiClient.get<OpenSessionListDto[]>('/pos-sessions/open');
  return data;
}

export async function getSessionSummary(terminalName: string) {
  const { data } = await apiClient.get<PosSessionSummaryDto | null>('/pos-sessions/summary', { params: { terminalName } });
  return data;
}

export async function closeSession(id: string, request: CloseSessionRequest) {
  const { data } = await apiClient.post<ClosedSessionDto>(`/pos-sessions/${id}/close`, request);
  return data;
}

export async function reopenSession(id: string) {
  const { data } = await apiClient.post<ClosedSessionDto>(`/pos-sessions/${id}/reopen`);
  return data;
}