import { apiClient } from './client';

/** The exact shapes the API's api/license endpoints return. */
export type LicenseStatus = 'NotConfigured' | 'NoLicense' | 'Malformed' | 'InvalidSignature' | 'WrongMachine' | 'NotYetValid' | 'Expired' | 'Valid';

export interface LicenseState {
  status: LicenseStatus;
  blockRequests: boolean;
  message: string;
  serial?: string | null;
  licensedTo?: string | null;
  expiresAt?: string | null;
  daysLeft?: number | null;
  publicKeyConfigured: boolean;
  machineHash?: string | null;
}

export const LICENSE_CONTACT = '9869093168';

/** Warning text the app shows from 7 days before expiry (login page + every
 * screen that wants it, e.g. the dashboard). Null = nothing to warn about
 * (not licensed, expired → handled by the lock screen, or > 7 days left). */
export function licenseWarning(state: LicenseState | null): string | null {
  if (!state) return null;
  if (state.status !== 'Valid' || state.publicKeyConfigured !== true) return null;
  if (state.daysLeft == null || state.daysLeft > 7) return null;
  const noun = state.daysLeft === 1 ? '1 day' : `${state.daysLeft} days`;
  const when = state.daysLeft === 0 ? 'today' : `in ${noun}`;
  return `Your license expires ${when}. Please contact MPOS at ${LICENSE_CONTACT} for renewal.`;
}

export async function getLicense(): Promise<LicenseState> {
  const { data } = await apiClient.get<LicenseState>('/license');
  return data;
}

/** Uploads a renewed license file (the JSON from the issuing tool). */
export async function uploadLicense(file: File): Promise<LicenseState> {
  const form = new FormData();
  form.append('file', file);
  const { data } = await apiClient.post<LicenseState>('/license', form);
  return data;
}