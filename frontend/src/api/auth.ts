import { apiClient } from './client';
import type { LoginResponse } from './types';

/** `org` is the company's organisation code and only matters in Cloud mode —
 * the backend's OnPrem resolver ignores it entirely, so the field is simply
 * omitted (undefined → not serialized) when the login form is in OnPrem mode. */
export async function login(username: string, password: string, org?: string): Promise<LoginResponse> {
  const { data } = await apiClient.post<LoginResponse>('/auth/login', { username, password, org });
  return data;
}
