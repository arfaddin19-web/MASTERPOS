import { apiClient } from './client';

/** A plain-text slip destined for a thermal printer. The backend resolves the
 *  printer (named or Windows default), validates it exists, then enqueues —
 *  nothing blocks on the printer itself, so this call is fast and safe to
 *  await from a bill-closing mutation. */
export interface PrintJobRequest {
  printer?: string | null;
  text: string;
  copies?: number;
  cut?: boolean;
  /** Optional payment-QR payload (Fonepay dynamic pay URL / the like). When
   *  present the backend rasterises the QR onto the foot of the slip. */
  qrPayload?: string | null;
}

export interface PrintersInfo {
  defaultPrinter: string | null;
  printers: string[];
}

/** Direct-to-printer slip: POST the raw 44-column text, get back which printer
 *  it went to. Rejects immediately (ApiErrorBody.message) if the requested
 *  printer isn't installed or the box has no default printer — the caller
 *  surfaces that so a KOT that never printed is never silently swallowed. */
export async function sendPrintJob(req: PrintJobRequest): Promise<{ queued: boolean; printer: string }> {
  const { data } = await apiClient.post<{ queued: boolean; printer: string }>('/print', req);
  return data;
}

export async function fetchPrinters(): Promise<PrintersInfo> {
  const { data } = await apiClient.get<PrintersInfo>('/print/printers');
  return data;
}