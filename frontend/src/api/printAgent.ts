import { apiClient } from './client';
import type { EnrollCodeDto, PrintAgentStatusDto } from './types';

/** Every enrolled print agent with its heartbeat (Settings → Terminals,
 *  slice 3e). Admin-only server-side; soft-dropped when released. */
export async function fetchPrintAgents(): Promise<PrintAgentStatusDto[]> {
  const { data } = await apiClient.get<{ agents: PrintAgentStatusDto[] }>(
    '/print/agent/status');
  return data.agents ?? [];
}

/** Mint a one-time 24h enrollment code (protocol §4.2). The plaintext code
 *  is returned ONLY here — the server keeps a hash — so the caller must
 *  show it to the human immediately; it is never re-fetchable. */
export async function mintEnrollmentCode(
  req: { branchId?: string; name?: string }): Promise<EnrollCodeDto> {
  const { data } = await apiClient.post<EnrollCodeDto>(
    '/print/agent/enroll-codes', req);
  return data;
}
