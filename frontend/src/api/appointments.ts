import { apiClient } from './client';
import type {
  AppointmentDto,
  AppointmentOptionsDto,
  AppointmentRegisterDto,
  AppointmentRequest,
  AppointmentSummaryDto,
} from './types';

// Appointment (barber/salon booking) endpoints. Query params mirror the
// backend: DateOnly as "yyyy-MM-dd", TimeOnly as "HH:mm:ss".

export interface AppointmentListParams {
  fromDate?: string;
  toDate?: string;
  status?: string;
  staffName?: string;
  search?: string;
}

export async function listAppointments(params?: AppointmentListParams): Promise<AppointmentDto[]> {
  const { data } = await apiClient.get<AppointmentDto[]>('/appointments', { params });
  return data;
}

export async function getAppointment(id: string): Promise<AppointmentDto> {
  const { data } = await apiClient.get<AppointmentDto>(`/appointments/${id}`);
  return data;
}

export async function createAppointment(request: AppointmentRequest): Promise<AppointmentDto> {
  const { data } = await apiClient.post<AppointmentDto>('/appointments', request);
  return data;
}

export async function updateAppointment(id: string, request: AppointmentRequest): Promise<AppointmentDto> {
  const { data } = await apiClient.put<AppointmentDto>(`/appointments/${id}`, request);
  return data;
}

export async function updateAppointmentStatus(id: string, status: string): Promise<AppointmentDto> {
  const { data } = await apiClient.put<AppointmentDto>(`/appointments/${id}/status`, { status });
  return data;
}

export async function deleteAppointment(id: string): Promise<void> {
  await apiClient.delete(`/appointments/${id}`);
}

export async function getAppointmentRegister(
  fromDate: string,
  toDate: string,
  params?: { status?: string; staffName?: string },
): Promise<AppointmentRegisterDto> {
  const { data } = await apiClient.get<AppointmentRegisterDto>('/appointments/reports/register', {
    params: { fromDate, toDate, ...params },
  });
  return data;
}

export async function getAppointmentSummary(fromDate: string, toDate: string): Promise<AppointmentSummaryDto> {
  const { data } = await apiClient.get<AppointmentSummaryDto>('/appointments/reports/summary', {
    params: { fromDate, toDate },
  });
  return data;
}

/** Distinct services/barbers ever booked — the pick-or-type dropdowns. */
export async function getAppointmentOptions(): Promise<AppointmentOptionsDto> {
  const { data } = await apiClient.get<AppointmentOptionsDto>('/appointments/options');
  return data;
}
