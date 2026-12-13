import { apiClient } from './client';
import type { LoginResponse } from './types';

/** `org` is the company's organisation code and only matters in Cloud mode —
 * the backend's OnPrem resolver ignores it entirely, so the field is simply
 * omitted (undefined → not serialized) when the login form is in OnPrem mode. */
export async function login(username: string, password: string, org?: string): Promise<LoginResponse> {
  const { data } = await apiClient.post<LoginResponse>('/auth/login', { username, password, org });
  return data;
}

/** Step 1 of self-service recovery: ask for a code.
 *
 * `org` is the Cloud-only tenant hint and travels exactly like it does on
 * login — ignored on a local install, required on a Cloud host (whose resolver
 * cannot know which company owns the username without it).
 *
 * The server replies with the SAME sentence whether the username exists, has
 * no email on file, or the send failed — so a returned message is NOT proof
 * that an account is there. A thrown error is always a server-wide condition
 * (SMTP not configured), identical for every caller. */
export async function requestPasswordReset(username: string, org?: string): Promise<string> {
  const { data } = await apiClient.post<{ message: string }>('/auth/forgot-password', { username, org });
  return data.message;
}

/** Step 2: trade the emailed code for a new password. Throws with the
 * server's message on a wrong/expired code or a password under 6 characters. */
export async function resetPasswordWithCode(
  username: string,
  code: string,
  newPassword: string,
  org?: string,
): Promise<string> {
  const { data } = await apiClient.post<{ message: string }>('/auth/reset-password', {
    username,
    code,
    newPassword,
    org,
  });
  return data.message;
}
