import { apiClient } from './client';
import type { DeviceBindingDto } from './types';

/** Shared react-query key for this browser's registration binding — the POS
 *  gate, PosPage and PosEntryPages all observe it so a registration (or
 *  release from Settings) propagates everywhere at once. */
export const deviceBindingKey = ['device-binding'] as const;

/** This browser's binding, or null when it has never been registered —
 *  the backend answers 204 for that, which axios normalizes to "". */
export async function getCurrentBinding(): Promise<DeviceBindingDto | null> {
  const { data } = await apiClient.get<DeviceBindingDto | null>('/devices/current');
  return data && typeof data === 'object' ? data : null;
}

/** QueryFn used everywhere the binding is observed: fetches it AND syncs
 *  the registered terminal into localStorage['pos.terminalName'] — the POS
 *  pages read their terminal from there at mount, and the gate only renders
 *  them after this queryFn has run, so the lock is in place before the first
 *  frame (idempotent, same value on every refetch). */
export async function fetchDeviceBinding(): Promise<DeviceBindingDto | null> {
  const binding = await getCurrentBinding();
  if (binding) {
    try {
      localStorage.setItem('pos.terminalName', binding.terminalName);
    } catch {
      // storage denied — the POS pages fall back to their own default
    }
  }
  return binding;
}

/** First registration (no PIN needed) or a change of an existing lock
 *  (server demands the Settings PIN once configured — surfaced as a 400
 *  whose message mentions the PIN, which the gate uses to reveal its field). */
export async function bindDevice(terminalName: string, pin?: string): Promise<DeviceBindingDto> {
  const { data } = await apiClient.post<DeviceBindingDto>('/devices/bind', { terminalName, pin });
  return data;
}

/** Every registered device on this company (Settings → Terminals). */
export async function listDeviceBindings(): Promise<DeviceBindingDto[]> {
  const { data } = await apiClient.get<DeviceBindingDto[]>('/devices');
  return data;
}

/** Release a device from Settings so its POS re-prompts registration — the
 *  admin fix for a counter registered to the wrong register. PIN-gated like
 *  re-binding. */
export async function releaseDevice(id: string, pin?: string): Promise<void> {
  await apiClient.post(`/devices/${id}/release`, { pin });
}
