import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { getPrintFormats, updatePrintFormats } from '../../api/settings';
import { Banner, useBanner } from '../../components/Shared';
import { PRINT_DOCUMENT_TYPES } from '../../lib/printFormat';
import type { PrintDocumentType, PrintFormatSettingDto, UpsertPrintFormatRequest } from '../../api/types';

const DOC_LABELS: Record<PrintDocumentType, string> = {
  Receipt: 'Receipt — POS tax invoice',
  Kot: 'Kitchen Order Ticket (KOT)',
  PurchaseInvoice: 'Purchase Invoice',
  PurchaseReturn: 'Purchase Return / Debit Note',
  StockTransfer: 'Stock Transfer Note',
  OpeningStock: 'Opening Stock Voucher',
  Journal: 'Journal Voucher',
  Payment: 'Payment / Receipt Voucher',
};

type Draft = PrintFormatSettingDto;

function toDraft(f: PrintFormatSettingDto): Draft {
  return { ...f };
}

export function PrintFormatTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();
  const formatsQuery = useQuery({ queryKey: ['print-formats'], queryFn: getPrintFormats });
  const [drafts, setDrafts] = useState<Record<PrintDocumentType, Draft> | null>(null);

  const set = (documentType: PrintDocumentType, patch: Partial<Draft>) =>
    setDrafts((prev) => ({
      ...(prev ?? toDraftMap(formatsQuery.data)),
      [documentType]: { ...(prev ?? toDraftMap(formatsQuery.data))[documentType], ...patch },
    }));

  const saveMutation = useMutation({
    mutationFn: (list: UpsertPrintFormatRequest[]) => updatePrintFormats(list),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['print-formats'] });
      setDrafts(null);
      succeed('Print formats saved.');
    },
    onError: fail,
  });

  const current = drafts ?? (formatsQuery.data ? toDraftMap(formatsQuery.data) : null);
  const allDrafts = current ? PRINT_DOCUMENT_TYPES.map((d) => current[d]) : [];

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      {formatsQuery.isLoading && <div className="page-sub">Loading…</div>}
      {formatsQuery.isError && <div className="error-text">Couldn't load the print format settings.</div>}

      {current && (
        <div className="stack" style={{ maxWidth: 920 }}>
          <div className="page-sub" style={{ marginBottom: 12 }}>
            These settings are reserved for the software provider. Each document type prints its own set of
            company details and paper size — receipts and KOTs default to 80mm thermal, office vouchers to A4.
          </div>

          {PRINT_DOCUMENT_TYPES.map((documentType) => (
            <div key={documentType} className="card">
              <div className="card-head">
                <div className="card-title">{DOC_LABELS[documentType]}</div>
              </div>
              <div className="grid2" style={{ marginBottom: 4 }}>
                <div className="field">
                  <label>Paper Format</label>
                  <select
                    className="input"
                    value={current[documentType].format}
                    onChange={(e) => set(documentType, { format: e.target.value as 'Thermal' | 'A4' })}
                  >
                    <option value="Thermal">Thermal (80mm)</option>
                    <option value="A4">A4</option>
                  </select>
                </div>
                <div className="field">
                  <label>Footer Note</label>
                  <input
                    className="input"
                    value={current[documentType].footerText ?? ''}
                    onChange={(e) => set(documentType, { footerText: e.target.value })}
                    placeholder="e.g. Thank you — please visit again"
                  />
                </div>
              </div>
              {[
                { key: 'showPhone' as const, label: 'Show phone' },
                { key: 'showAddress' as const, label: 'Show address' },
                { key: 'showVat' as const, label: 'Show VAT registration number' },
                { key: 'showPan' as const, label: 'Show PAN number' },
              ].map((t) => (
                <div key={t.key} className="payroll-row" style={{ marginBottom: 8 }}>
                  <div>
                    <div className="payroll-title">{t.label}</div>
                    <div className="payroll-desc">Printed under the company name at the top of this document.</div>
                  </div>
                  <div className="yn">
                    <button
                      type="button"
                      className={`yn-opt${current[documentType][t.key] ? ' on' : ''}`}
                      onClick={() => set(documentType, { [t.key]: true })}
                    >
                      Yes
                    </button>
                    <button
                      type="button"
                      className={`yn-opt${!current[documentType][t.key] ? ' on' : ''}`}
                      onClick={() => set(documentType, { [t.key]: false })}
                    >
                      No
                    </button>
                  </div>
                </div>
              ))}
            </div>
          ))}

          <button className="btn btn-primary" disabled={saveMutation.isPending} onClick={() => saveMutation.mutate(allDrafts)}>
            {saveMutation.isPending ? <span className="spinner" /> : 'Save Print Formats'}
          </button>
        </div>
      )}
    </>
  );
}

function toDraftMap(formats: PrintFormatSettingDto[] | undefined): Record<PrintDocumentType, Draft> {
  const map = {} as Record<PrintDocumentType, Draft>;
  for (const d of PRINT_DOCUMENT_TYPES) {
    const found = formats?.find((f) => f.documentType === d);
    map[d] = found ? toDraft(found) : { documentType: d, format: 'A4', showPhone: true, showAddress: true, showVat: true, showPan: true, footerText: null };
  }
  return map;
}