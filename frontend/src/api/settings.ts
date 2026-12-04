import { apiClient } from './client';
import type {
  BranchDto,
  CompanyProfileDto,
  CreateBranchRequest,
  CreateFiscalYearRequest,
  FiscalYearDto,
  PrintFormatSettingDto,
  SetSettingsPinRequest,
  SettingsPinStatusDto,
  UpdateBranchRequest,
  UpdateCompanyProfileRequest,
  UpdateFiscalYearRequest,
  UpsertPrintFormatRequest,
  VerifySettingsPinRequest,
} from './types';

export async function getCompanyProfile() {
  const { data } = await apiClient.get<CompanyProfileDto>('/settings/company-profile');
  return data;
}

export async function updateCompanyProfile(request: UpdateCompanyProfileRequest) {
  const { data } = await apiClient.put<CompanyProfileDto>('/settings/company-profile', request);
  return data;
}

export async function getPrintFormats() {
  const { data } = await apiClient.get<PrintFormatSettingDto[]>('/settings/print-formats');
  return data;
}

export async function updatePrintFormats(request: UpsertPrintFormatRequest[]) {
  const { data } = await apiClient.put<PrintFormatSettingDto[]>('/settings/print-formats', request);
  return data;
}

export async function getFiscalYears() {
  const { data } = await apiClient.get<FiscalYearDto[]>('/settings/fiscal-years');
  return data;
}

export async function createFiscalYear(request: CreateFiscalYearRequest) {
  const { data } = await apiClient.post<FiscalYearDto>('/settings/fiscal-years', request);
  return data;
}

export async function updateFiscalYear(id: string, request: UpdateFiscalYearRequest) {
  const { data } = await apiClient.put<FiscalYearDto>(`/settings/fiscal-years/${id}`, request);
  return data;
}

export async function setCurrentFiscalYear(id: string) {
  const { data } = await apiClient.put<FiscalYearDto>(`/settings/fiscal-years/${id}/current`);
  return data;
}

export async function deleteFiscalYear(id: string) {
  await apiClient.delete(`/settings/fiscal-years/${id}`);
}

export async function getSettingsPinStatus() {
  const { data } = await apiClient.get<SettingsPinStatusDto>('/settings/pin/status');
  return data;
}

export async function verifySettingsPin(request: VerifySettingsPinRequest) {
  await apiClient.post('/settings/pin/verify', request);
}

export async function setSettingsPin(request: SetSettingsPinRequest) {
  await apiClient.put('/settings/pin', request);
}

// ---- Branches (multi-branch, one business) ----

export async function listBranches() {
  const { data } = await apiClient.get<BranchDto[]>('/settings/branches');
  return data;
}

export async function createBranch(request: CreateBranchRequest) {
  const { data } = await apiClient.post<BranchDto>('/settings/branches', request);
  return data;
}

export async function updateBranch(id: string, request: UpdateBranchRequest) {
  const { data } = await apiClient.put<BranchDto>(`/settings/branches/${id}`, request);
  return data;
}

export async function deleteBranch(id: string) {
  await apiClient.delete(`/settings/branches/${id}`);
}

/** Copy the primary branch's items, parties and ledgers into an existing
 *  branch — the remedy for one created empty. Idempotent server-side. */
export async function fillBranchCatalogue(id: string) {
  const { data } = await apiClient.post<{ message: string }>(`/settings/branches/${id}/fill-catalogue`);
  return data.message;
}