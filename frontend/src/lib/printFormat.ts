import { useQuery } from '@tanstack/react-query';
import { getCompanyProfile, getPrintFormats } from '../api/settings';
import type { CompanyProfileDto, PrintDocumentType, PrintFormatSettingDto } from '../api/types';

export interface PrintCompanyInfo {
  /** Trading name; falls back to whatever string is given. */
  name: string;
  phone?: string | null;
  address?: string | null;
  vatRegistrationNumber?: string | null;
  panNumber?: string | null;
}

/** What a printed document shows, controlled per document type under Utilities → Print Format. */
export interface PrintReceiptConfig {
  format?: 'Thermal' | 'A4';
  showPhone?: boolean;
  showAddress?: boolean;
  showVat?: boolean;
  showPan?: boolean;
  footer?: string | null;
}

/** Options accepted by the A4 office-voucher printers (purchase, journal, payment). */
export interface PrintDocOptions {
  company?: PrintCompanyInfo | null;
  config?: PrintReceiptConfig | null;
}

export const PRINT_DOCUMENT_TYPES: readonly PrintDocumentType[] = [
  'Receipt',
  'Kot',
  'PurchaseInvoice',
  'PurchaseReturn',
  'StockTransfer',
  'OpeningStock',
  'Journal',
  'Payment',
];

/** Office vouchers default to A4; customer-facing receipts/KOTs to 80mm thermal. */
const DEFAULT_FORMAT: Record<PrintDocumentType, 'Thermal' | 'A4'> = {
  Receipt: 'Thermal',
  Kot: 'Thermal',
  PurchaseInvoice: 'A4',
  PurchaseReturn: 'A4',
  StockTransfer: 'A4',
  OpeningStock: 'A4',
  Journal: 'A4',
  Payment: 'A4',
};

export function defaultPrintFormat(documentType: PrintDocumentType): PrintFormatSettingDto {
  return {
    documentType,
    format: DEFAULT_FORMAT[documentType],
    showPhone: true,
    showAddress: true,
    showVat: true,
    showPan: true,
    footerText: null,
  };
}

export function usePrintFormats() {
  return useQuery({ queryKey: ['print-formats'], queryFn: getPrintFormats });
}

export function printFormatsByType(formats: PrintFormatSettingDto[] | undefined): Record<PrintDocumentType, PrintFormatSettingDto> {
  const map = {} as Record<PrintDocumentType, PrintFormatSettingDto>;
  for (const documentType of PRINT_DOCUMENT_TYPES) {
    map[documentType] = formats?.find((f) => f.documentType === documentType) ?? defaultPrintFormat(documentType);
  }
  return map;
}

function esc(s: string): string {
  return s
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

/** Company block printed at the top of a document, from Settings → Business Profile. */
export function profileCompanyInfo(p: CompanyProfileDto | undefined): PrintCompanyInfo {
  return {
    name: p?.registeredName?.trim() || p?.companyName || '',
    phone: p?.phone || null,
    address: p?.address || null,
    vatRegistrationNumber: p?.vatRegistrationNumber || null,
    panNumber: p?.panNumber || null,
  };
}

export function formatToConfig(f: PrintFormatSettingDto | undefined): PrintReceiptConfig {
  return {
    format: f?.format ?? 'Thermal',
    showPhone: f?.showPhone ?? true,
    showAddress: f?.showAddress ?? true,
    showVat: f?.showVat ?? true,
    showPan: f?.showPan ?? true,
    footer: f?.footerText?.trim() || null,
  };
}

/** Thermal company block lines. The VAT/PAN registration press follows the
 *  bill type (a VAT bill shows the VAT number, a PAN bill the PAN number). */
export function companyLines(c: PrintCompanyInfo | null | undefined, cfg: PrintReceiptConfig, billType: 'Pan' | 'Vat'): string[] {
  const out: string[] = [];
  if (!c) return out;
  if (c.name) out.push(c.name);
  if (cfg.showAddress !== false && c.address) out.push(c.address);
  if (cfg.showPhone !== false && c.phone) out.push(`Ph: ${c.phone}`);
  if (billType === 'Vat') {
    if (cfg.showVat !== false && c.vatRegistrationNumber) out.push(`VAT No: ${c.vatRegistrationNumber}`);
  } else if (cfg.showPan !== false && c.panNumber) {
    out.push(`PAN No: ${c.panNumber}`);
  }
  return out;
}

/** A4 document — contact lines rendered under the company title. */
export function a4CompanyBlock(c: PrintCompanyInfo | null | undefined, cfg: PrintReceiptConfig | null | undefined): string {
  const line = (s: string) => `<div style="font-size:11px;color:#555;line-height:1.35">${s}</div>`;
  const bits: string[] = [];
  if (!c || !cfg) return '';
  if (cfg.showAddress !== false && c.address) bits.push(line(esc(c.address)));
  if (cfg.showPhone !== false && c.phone) bits.push(line(`Ph: ${esc(c.phone)}`));
  if (cfg.showVat !== false && c.vatRegistrationNumber) bits.push(line(`VAT No: ${esc(c.vatRegistrationNumber)}`));
  if (cfg.showPan !== false && c.panNumber) bits.push(line(`PAN No: ${esc(c.panNumber)}`));
  return bits.length ? `<div style="margin-top:2px">${bits.join('')}</div>` : '';
}

/** Standard per-page wiring: cached company profile + print-format profiles. */
export function usePrintContext() {
  const profileQuery = useQuery({ queryKey: ['company-profile'], queryFn: getCompanyProfile });
  const formatsQuery = useQuery({ queryKey: ['print-formats'], queryFn: getPrintFormats });
  const formatsByType = printFormatsByType(formatsQuery.data);
  const company = profileCompanyInfo(profileQuery.data);
  const configFor = (documentType: PrintDocumentType): PrintReceiptConfig => formatToConfig(formatsByType[documentType]);
  return { company, configFor, formatsByType, isLoading: profileQuery.isLoading || formatsQuery.isLoading };
}