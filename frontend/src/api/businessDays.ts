import { apiClient } from './client';
import type { BusinessDaySummaryDto, EndDayRequest } from './types';

export async function getBusinessDaySummary(businessDate: string) {
  const { data } = await apiClient.get<BusinessDaySummaryDto>('/business-days/summary', { params: { businessDate } });
  return data;
}

export async function endBusinessDay(request: EndDayRequest) {
  const { data } = await apiClient.post<BusinessDaySummaryDto>('/business-days/end', request);
  return data;
}

export async function reopenBusinessDay(businessDate: string) {
  const { data } = await apiClient.post<BusinessDaySummaryDto>('/business-days/reopen', null, { params: { businessDate } });
  return data;
}