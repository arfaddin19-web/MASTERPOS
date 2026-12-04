import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '../../auth/AuthContext';
import { createPrinter, deletePrinter, listPrinters, updatePrinter } from '../../api/utility';
import { fetchPrinters } from '../../api/print';
import { Banner, useBanner } from '../../components/Shared';

const PRINTER_ICON = (
  <svg width="16" height="16" viewBox="0 0 20 20" fill="none">
    <path d="M5.5 7V2.5h9V7M5.5 15.5h-2A1.5 1.5 0 0 1 2 14V9a1.5 1.5 0 0 1 1.5-1.5h13A1.5 1.5 0 0 1 17.5 9v5a1.5 1.5 0 0 1-1.5 1.5h-2" stroke="currentColor" strokeWidth="1.5" strokeLinejoin="round" />
    <rect x="5.5" y="12.5" width="9" height="5" stroke="currentColor" strokeWidth="1.5" />
  </svg>
);

// The Windows printer names available on this server, for the pickers. A row
// with no entry falls back to the OS default printer at print time.
function WindowsPrinterSelect(props: { value: string | null; onChange: (name: string | null) => void; windows: string[] | undefined; disabled?: boolean }) {
  const { value, onChange, windows, disabled } = props;
  return (
    <select className="input" value={value ?? ''} disabled={disabled} onChange={(e) => onChange(e.target.value || null)}>
      <option value="">— Windows default —</option>
      {(windows ?? []).map((w) => (
        <option key={w} value={w}>{w}</option>
      ))}
    </select>
  );
}

export function PrinterSetupTab() {
  const queryClient = useQueryClient();
  const { session } = useAuth();
  const { banner, fail, succeed, clear } = useBanner();
  const [printerName, setPrinterName] = useState('');
  const [printerType, setPrinterType] = useState<'Receipt' | 'Kot'>('Receipt');
  const [printerStation, setPrinterStation] = useState<'Kitchen' | 'Bar' | ''>('');
  const [windowsPrinter, setWindowsPrinter] = useState<string | null>(null);

  const printersQuery = useQuery({ queryKey: ['printers'], queryFn: () => listPrinters() });
  // Installed on THIS server's Windows, exposed by the API's own print endpoint.
  const windowsQuery = useQuery({ queryKey: ['windows-printers'], queryFn: () => fetchPrinters() });

  const createPrinterMutation = useMutation({
    mutationFn: () => {
      if (!printerName.trim()) throw new Error('Printer name is required.');
      if (!session?.defaultBranchId) throw new Error('No branch on this session.');
      return createPrinter({
        branchId: session.defaultBranchId,
        name: printerName.trim(),
        printerType,
        station: printerType === 'Kot' && printerStation ? printerStation : null,
        connectionInfo: windowsPrinter,
        isEnabled: true,
      });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['printers'] });
      succeed('Printer added.');
      setPrinterName('');
      setWindowsPrinter(null);
    },
    onError: fail,
  });

  // Editing only targets the Windows binding (the rest of the row is
  // create-time). Saving the binding is the move that actually routes slips.
  const updatePrinterMutation = useMutation({
    mutationFn: ({ id, connectionInfo }: { id: string; connectionInfo: string | null }) => {
      const existing = (printersQuery.data ?? []).find((p) => p.id === id);
      if (!existing) throw new Error('Printer row not found.');
      return updatePrinter(id, {
        branchId: existing.branchId,
        name: existing.name,
        printerType: existing.printerType,
        station: existing.station,
        connectionInfo,
        isEnabled: existing.isEnabled,
      });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['printers'] });
      succeed('Printer updated.');
    },
    onError: fail,
  });

  const deletePrinterMutation = useMutation({
    mutationFn: (id: string) => deletePrinter(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['printers'] });
    },
    onError: fail,
  });

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="page-sub" style={{ marginBottom: 12, maxWidth: 640 }}>
        Route your receipts and KOT slips to the physical printers on this server. Each row maps a
        document (Receipt or Kitchen/Bar KOT) to a Windows printer; rows left on <em>— Windows default —</em>{' '}
        print to the OS default printer.
      </div>
      <div className="card" style={{ maxWidth: 640 }}>
        <div className="card-head">
          <div className="card-title">Printers</div>
        </div>
        {(printersQuery.data ?? []).map((p) => (
          <div className="util-row" key={p.id} style={{ alignItems: 'center', gap: 11 }}>
            <div style={{ minWidth: 0, flexGrow: 1 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 11 }}>
                <div className="util-ico">{PRINTER_ICON}</div>
                <div>
                  <div className="util-name">{p.name}</div>
                  <div className="util-sub">
                    {p.printerType} {p.station ? `· ${p.station}` : ''} · {p.branchName}
                  </div>
                </div>
              </div>
            </div>
            <div style={{ width: 230, minWidth: 180 }}>
              <WindowsPrinterSelect
                value={p.connectionInfo}
                windows={windowsQuery.data?.printers}
                disabled={updatePrinterMutation.isPending}
                onChange={(name) => updatePrinterMutation.mutate({ id: p.id, connectionInfo: name })}
              />
            </div>
            <button className="close-x" onClick={() => deletePrinterMutation.mutate(p.id)}>
              ✕
            </button>
          </div>
        ))}
        {(printersQuery.data ?? []).length === 0 && <div className="page-sub">No printers configured yet.</div>}
        <div className="frow" style={{ marginTop: 14 }}>
          <div className="field" style={{ marginBottom: 0 }}>
            <label>Name</label>
            <input className="input" value={printerName} onChange={(e) => setPrinterName(e.target.value)} placeholder="e.g. Counter Receipt" />
          </div>
          <div className="field" style={{ marginBottom: 0 }}>
            <label>Type</label>
            <select className="input" value={printerType} onChange={(e) => setPrinterType(e.target.value as 'Receipt' | 'Kot')}>
              <option value="Receipt">Receipt</option>
              <option value="Kot">KOT</option>
            </select>
          </div>
        </div>
        {printerType === 'Kot' && (
          <div className="field" style={{ marginTop: 12 }}>
            <label>Station</label>
            <select className="input" value={printerStation} onChange={(e) => setPrinterStation(e.target.value as 'Kitchen' | 'Bar' | '')}>
              <option value="">—</option>
              <option value="Kitchen">Kitchen</option>
              <option value="Bar">Bar</option>
            </select>
          </div>
        )}
        <div className="field" style={{ marginTop: 12 }}>
          <label>Windows printer</label>
          <WindowsPrinterSelect value={windowsPrinter} windows={windowsQuery.data?.printers} onChange={setWindowsPrinter} />
        </div>
        <button className="btn btn-ghost btn-block" style={{ marginTop: 12 }} disabled={createPrinterMutation.isPending} onClick={() => createPrinterMutation.mutate()}>
          + Add Printer
        </button>
      </div>
    </>
  );
}