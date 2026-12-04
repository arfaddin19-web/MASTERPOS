import { apiClient } from './client';
import type {
  AddStockTransferLineRequest,
  CarryForwardPreviewDto,
  CreateOpeningStockRequest,
  CreateStockTransferRequest,
  NextOpeningStockNumberDto,
  NextStockAdjustmentNumberDto,
  NextStockSettlementNumberDto,
  NextStockTransferNumberDto,
  OpeningStockDto,
  StockAdjustmentCountDto,
  StockAdjustmentDto,
  StockBalanceDto,
  StockLedgerEntryDto,
  StockSettlementDto,
  StockSummaryRowDto,
  StockTransferDto,
  UpdateStockTransferHeaderRequest,
  UpdateStockTransferLineRequest,
} from './types';

export async function listAdjustments(params?: { status?: string; productId?: string; warehouseId?: string }) {
  const { data } = await apiClient.get<StockAdjustmentDto[]>('/inventory/adjustments', { params });
  return data;
}

export async function getAdjustment(id: string) {
  const { data } = await apiClient.get<StockAdjustmentDto>(`/inventory/adjustments/${id}`);
  return data;
}

export async function getNextAdjustmentNumber(date: string) {
  const { data } = await apiClient.get<NextStockAdjustmentNumberDto>('/inventory/adjustments/next-number', { params: { date } });
  return data;
}

export async function getAdjustmentCountSheet(warehouseId: string, productIds?: string[]) {
  const { data } = await apiClient.get<StockAdjustmentCountDto[]>('/inventory/adjustments/count-sheet', {
    params: {
      warehouseId,
      productIds: productIds && productIds.length > 0 ? productIds.join(',') : undefined,
    },
  });
  return data;
}

export async function createAdjustment(request: {
  warehouseId: string;
  adjustmentDate: string;
  adjustmentDateBs?: string | null;
  narration?: string | null;
  lines: { productId: string; countedQuantity: number }[];
}) {
  const { data } = await apiClient.post<StockAdjustmentDto>('/inventory/adjustments', request);
  return data;
}

export async function listSettlements(params?: { status?: string; productId?: string; warehouseId?: string }) {
  const { data } = await apiClient.get<StockSettlementDto[]>('/inventory/settlements', { params });
  return data;
}

export async function getSettlement(id: string) {
  const { data } = await apiClient.get<StockSettlementDto>(`/inventory/settlements/${id}`);
  return data;
}

export async function getNextSettlementNumber(date: string) {
  const { data } = await apiClient.get<NextStockSettlementNumberDto>('/inventory/settlements/next-number', { params: { date } });
  return data;
}

export async function getSettlementSheet(warehouseId: string, productIds?: string[]) {
  const { data } = await apiClient.get<StockAdjustmentCountDto[]>('/inventory/settlements/settle-sheet', {
    params: {
      warehouseId,
      productIds: productIds && productIds.length > 0 ? productIds.join(',') : undefined,
    },
  });
  return data;
}

export async function createSettlement(request: {
  warehouseId: string;
  settlementDate: string;
  settlementDateBs?: string | null;
  reason?: string | null;
  narration?: string | null;
  lines: { productId: string; writeOffQuantity: number; reason?: string | null }[];
}) {
  const { data } = await apiClient.post<StockSettlementDto>('/inventory/settlements', request);
  return data;
}

export async function listTransfers(status?: string) {
  const { data } = await apiClient.get<StockTransferDto[]>('/inventory/transfers', { params: { status } });
  return data;
}

export async function getTransfer(id: string) {
  const { data } = await apiClient.get<StockTransferDto>(`/inventory/transfers/${id}`);
  return data;
}

export async function getNextTransferNumber(date: string) {
  const { data } = await apiClient.get<NextStockTransferNumberDto>('/inventory/transfers/next-number', { params: { date } });
  return data;
}

export async function createTransfer(request: CreateStockTransferRequest) {
  const { data } = await apiClient.post<StockTransferDto>('/inventory/transfers', request);
  return data;
}

export async function updateTransferHeader(id: string, request: UpdateStockTransferHeaderRequest) {
  const { data } = await apiClient.put<StockTransferDto>(`/inventory/transfers/${id}`, request);
  return data;
}

export async function addTransferLine(id: string, request: AddStockTransferLineRequest) {
  const { data } = await apiClient.post<StockTransferDto>(`/inventory/transfers/${id}/lines`, request);
  return data;
}

export async function updateTransferLine(id: string, lineId: string, request: UpdateStockTransferLineRequest) {
  const { data } = await apiClient.put<StockTransferDto>(`/inventory/transfers/${id}/lines/${lineId}`, request);
  return data;
}

export async function removeTransferLine(id: string, lineId: string) {
  const { data } = await apiClient.delete<StockTransferDto>(`/inventory/transfers/${id}/lines/${lineId}`);
  return data;
}

export async function postTransfer(id: string) {
  const { data } = await apiClient.post<StockTransferDto>(`/inventory/transfers/${id}/post`);
  return data;
}

export async function confirmTransfer(id: string) {
  const { data } = await apiClient.post<StockTransferDto>(`/inventory/transfers/${id}/confirm`);
  return data;
}

export async function cancelTransfer(id: string) {
  const { data } = await apiClient.post<StockTransferDto>(`/inventory/transfers/${id}/cancel`);
  return data;
}

export async function listOpeningStock() {
  const { data } = await apiClient.get<OpeningStockDto[]>('/inventory/opening-stock');
  return data;
}

export async function getOpeningStock(id: string) {
  const { data } = await apiClient.get<OpeningStockDto>(`/inventory/opening-stock/${id}`);
  return data;
}

export async function getNextOpeningStockNumber(date: string) {
  const { data } = await apiClient.get<NextOpeningStockNumberDto>('/inventory/opening-stock/next-number', { params: { date } });
  return data;
}

export async function getCarryForward(warehouseId: string, date: string) {
  const { data } = await apiClient.get<CarryForwardPreviewDto>('/inventory/opening-stock/carry-forward', {
    params: { warehouseId, date },
  });
  return data;
}

export async function createOpeningStock(request: CreateOpeningStockRequest) {
  const { data } = await apiClient.post<OpeningStockDto>('/inventory/opening-stock', request);
  return data;
}

export async function createOpeningStockDraft(request: CreateOpeningStockRequest) {
  const { data } = await apiClient.post<OpeningStockDto>('/inventory/opening-stock/carry-forward', request);
  return data;
}

export async function updateOpeningStock(id: string, request: CreateOpeningStockRequest) {
  const { data } = await apiClient.put<OpeningStockDto>(`/inventory/opening-stock/${id}`, request);
  return data;
}

export async function postOpeningStock(id: string) {
  const { data } = await apiClient.post<OpeningStockDto>(`/inventory/opening-stock/${id}/post`);
  return data;
}

export async function getLedger(params?: { productId?: string; warehouseId?: string; fromDate?: string; toDate?: string }) {
  const { data } = await apiClient.get<StockLedgerEntryDto[]>('/inventory/reports/ledger', { params });
  return data;
}

export async function getBalances(warehouseId?: string) {
  const { data } = await apiClient.get<StockBalanceDto[]>('/inventory/reports/balances', { params: { warehouseId } });
  return data;
}

export async function getStockSummary(fromDate: string, toDate: string, warehouseId?: string, productId?: string) {
  const { data } = await apiClient.get<StockSummaryRowDto[]>('/inventory/reports/stock-summary', { params: { fromDate, toDate, warehouseId, productId } });
  return data;
}
