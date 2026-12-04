import axios from 'axios';
import { apiClient } from './client';
import type { AuditLogEntryDto, AuditTrailEntryDto, BackupLogEntryDto, PaymentModeSettingDto, UpdatePaymentModeQrRequest, PrinterDto, GenerateFonepayQrRequest, FonepayQrCreatedDto, FonepayQrStatusDto } from './types';

export async function listPrinters(branchId?: string) {
  const { data } = await apiClient.get<PrinterDto[]>('/utility/printers', { params: { branchId } });
  return data;
}

export async function createPrinter(request: {
  branchId: string;
  name: string;
  printerType: 'Receipt' | 'Kot';
  station?: 'Kitchen' | 'Bar' | null;
  connectionInfo?: string | null;
  isEnabled: boolean;
}) {
  const { data } = await apiClient.post<PrinterDto>('/utility/printers', request);
  return data;
}

export async function updatePrinter(
  id: string,
  request: {
    branchId: string;
    name: string;
    printerType: 'Receipt' | 'Kot';
    station?: 'Kitchen' | 'Bar' | null;
    connectionInfo?: string | null;
    isEnabled: boolean;
  },
) {
  const { data } = await apiClient.put<PrinterDto>(`/utility/printers/${id}`, request);
  return data;
}

export async function deletePrinter(id: string) {
  await apiClient.delete(`/utility/printers/${id}`);
}

export async function listPaymentModes() {
  const { data } = await apiClient.get<PaymentModeSettingDto[]>('/utility/payment-modes');
  return data;
}

export async function setPaymentModeEnabled(code: string, isEnabled: boolean) {
  const { data } = await apiClient.patch<PaymentModeSettingDto>(`/utility/payment-modes/${code}`, { isEnabled });
  return data;
}

export async function createPaymentMode(code: string) {
  const { data } = await apiClient.post<PaymentModeSettingDto>('/utility/payment-modes', { code });
  return data;
}

export async function deletePaymentMode(code: string) {
  await apiClient.delete(`/utility/payment-modes/${code}`);
}

export async function updatePaymentModeQr(code: string, request: UpdatePaymentModeQrRequest) {
  const { data } = await apiClient.put<PaymentModeSettingDto>(`/utility/payment-modes/${code}/qr`, request);
  return data;
}

export async function setPaymentModeAccount(code: string, chartOfAccountId: string | null) {
  const { data } = await apiClient.put<PaymentModeSettingDto>(`/utility/payment-modes/${code}/account`, { chartOfAccountId });
  return data;
}

export async function generateFonepayQr(request: GenerateFonepayQrRequest) {
  const { data } = await apiClient.post<FonepayQrCreatedDto>('/utility/payment-modes/fonepay/qr', request);
  return data;
}

export async function checkFonepayQrStatus(prn: string) {
  const { data } = await apiClient.post<FonepayQrStatusDto>('/utility/payment-modes/fonepay/qr/status', { prn });
  return data;
}

export async function listAuditLog(params?: { fromDate?: string; toDate?: string; entityType?: string }) {
  const { data } = await apiClient.get<AuditLogEntryDto[]>('/utility/audit-log', { params });
  return data;
}

/** Structured, field-level trail (the IRD-required "old→new diff" view the
 * flat prose rows above can't show). Each entry carries old/new per changed
 * property so the UI renders the actual before→after diff, not a sentence.
 */
export async function listAuditLogChanges(params?: { fromDate?: string; toDate?: string; entityType?: string }) {
  const { data } = await apiClient.get<AuditTrailEntryDto[]>('/utility/audit-log/changes', { params });
  return data;
}

export async function listBackups() {
  const { data } = await apiClient.get<BackupLogEntryDto[]>('/utility/backups');
  return data;
}

export async function runBackup() {
  const { data } = await apiClient.post<BackupLogEntryDto>('/utility/backups');
  return data;
}

/** Saves a successful backup's .bak file. The API streams it as an octet-stream
 * attachment whose Content-Disposition carries the real backup filename
 * (e.g. MasterPOS_20260913_101500.bak) â€” fall back to a dated name if that
 * header is ever missing. Errors come back as JSON { message } bodies but with
 * responseType blob they arrive as Blobs, so read them back into a readable
 * Error instead of letting the user see a generic network failure. */
export async function downloadBackup(id: string) {
  try {
    const { data, headers } = await apiClient.get(`/utility/backups/${id}/download`, { responseType: 'blob' });
    const contentDisposition = headers['content-disposition'] as string | undefined;
    const filenameMatch = contentDisposition?.match(/filename="?([^";]+)"?/i);
    const filename = filenameMatch?.[1] ?? `MasterPOS-backup-${new Date().toISOString().slice(0, 10)}.bak`;
    const url = URL.createObjectURL(data);
    const link = document.createElement('a');
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
  } catch (err) {
    if (axios.isAxiosError(err) && err.response?.data instanceof Blob) {
      const text = await err.response.data.text();
      const parsed = JSON.parse(text) as { message?: string };
      if (parsed?.message) throw new Error(parsed.message);
    }
    throw err;
  }
}
