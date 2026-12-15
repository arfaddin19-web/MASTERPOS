import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Banner, useBanner } from '../../components/Shared';
import * as hotel from '../../api/hotel';

const WINDOW_DAYS = 8;

function toIso(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
function fmtDate(iso: string): string {
  const d = new Date(`${iso}T00:00:00`);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

export function ExchangeRateTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const currenciesQuery = useQuery({ queryKey: ['hotel-currencies'], queryFn: () => hotel.listCurrencies(false) });
  const currencies = currenciesQuery.data ?? [];
  const base = currencies.find((c) => c.isBaseCurrency);
  const nonBase = currencies.filter((c) => !c.isBaseCurrency && c.isActive);

  const [currencyId, setCurrencyId] = useState('');
  const effectiveId = currencyId || nonBase[0]?.id || '';
  const currency = currencies.find((c) => c.id === effectiveId) ?? null;

  const today = toIso(new Date());
  const [rateDate, setRateDate] = useState(today);
  const [published, setPublished] = useState('');
  const [margin, setMargin] = useState('1.5');

  const ratesQuery = useQuery({
    queryKey: ['hotel-exchange-rates', effectiveId],
    queryFn: () => hotel.listExchangeRates(effectiveId),
    enabled: !!effectiveId,
  });
  const rates = useMemo(
    () => (ratesQuery.data ?? []).slice().sort((a, b) => b.rateDate.localeCompare(a.rateDate)),
    [ratesQuery.data],
  );

  useEffect(() => {
    const existing = rates.find((r) => r.rateDate === today);
    if (existing) { setPublished(String(existing.publishedRate)); setMargin(String(existing.marginPercent)); }
    else { setPublished(''); setMargin('1.5'); }
  }, [effectiveId, ratesQuery.data]); // eslint-disable-line react-hooks/exhaustive-deps

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['hotel-exchange-rates'] });

  const save = useMutation({
    mutationFn: () => {
      if (!effectiveId) throw new Error('Select a currency.');
      const body: hotel.UpsertExchangeRateRequest = {
        currencyId: effectiveId,
        rateDate,
        publishedRate: Number(published),
        marginPercent: Number(margin) || 0,
        rateSource: 'NRB',
      };
      if (!(body.publishedRate > 0)) throw new Error('Published rate must be greater than zero.');
      return hotel.upsertExchangeRate(body);
    },
    onSuccess: () => { invalidate(); succeed('Exchange rate saved.'); },
    onError: fail,
  });

  const appliedPreview = Number(published) > 0 ? Number(published) * (1 - (Number(margin) || 0) / 100) : 0;

  const remove = useMutation({
    mutationFn: (id: string) => hotel.deleteExchangeRate(id),
    onSuccess: () => { invalidate(); succeed('Rate deleted.'); },
    onError: fail,
  });

  const series = useMemo(() => {
    const byDate = new Map(rates.map((r) => [r.rateDate, r]));
    const rows: { id: string | null; date: string; status: 'Today' | 'Entered' | 'Carried' | 'None'; published: number | null; applied: number | null; small: string; pillClass: string }[] = [];
    for (let i = 0; i < WINDOW_DAYS; i++) {
      const d = new Date();
      d.setDate(d.getDate() - i);
      const iso = toIso(d);
      const exact = byDate.get(iso);
      if (exact) {
        rows.push({
          id: exact.id,
          date: iso,
          status: iso === today ? 'Today' : 'Entered',
          published: exact.publishedRate,
          applied: exact.appliedRate,
          small: `Published ${exact.publishedRate.toFixed(2)}`,
          pillClass: iso === today ? 'gn' : '',
        });
      } else {
        const carried = rates.find((r) => r.rateDate <= iso);
        rows.push({
          id: null,
          date: iso,
          status: carried ? 'Carried' : 'None',
          published: null,
          applied: carried?.appliedRate ?? null,
          small: carried ? 'No entry · last rate used' : 'No rate on or before this date',
          pillClass: 'am',
        });
      }
    }
    return rows;
  }, [rates, today]);

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="cols">
        <div className="mainc">
          <div className="tp">
            <span className="doc-sub">Exchange rate</span>
            <div className="tbs">
              <span className="pl" style={{ marginTop: 0 }}>Base currency: {base?.code ?? '—'}</span>
              <button className="bt" disabled={save.isPending || !effectiveId} onClick={() => save.mutate()}>
                {save.isPending ? <span className="spinner" /> : 'Save rate'}
              </button>
            </div>
          </div>

          <div className="cd">
            <h2>Today&apos;s rate</h2>
            <div className="tbs" style={{ marginBottom: 12 }}>
              {nonBase.map((c) => (
                <button key={c.id} type="button" className={`rm${c.id === effectiveId ? ' on' : ''}`} onClick={() => setCurrencyId(c.id)}>
                  {c.code}
                </button>
              ))}
              {nonBase.length === 0 && <span className="muted">Add a non-base currency first.</span>}
            </div>
            <div className="fm">
              <div className="fd"><label>Date</label><input className="input" type="date" value={rateDate} onChange={(e) => setRateDate(e.target.value)} /></div>
              <div className="fd">
                <label>Published rate ({base?.code ?? 'base'} for 1 {currency?.code ?? '—'})</label>
                <input className="input" type="number" step="0.0001" value={published} onChange={(e) => setPublished(e.target.value)} />
              </div>
              <div className="fd"><label>Margin below published (%)</label><input className="input" type="number" step="0.1" value={margin} onChange={(e) => setMargin(e.target.value)} /></div>
              <div className="fd"><label>Applied rate</label><input className="input" value={appliedPreview ? appliedPreview.toFixed(4) : ''} disabled readOnly /></div>
            </div>
          </div>

          <div className="cd">
            <h2>Recent rates · {currency?.code ?? '—'}</h2>
            {ratesQuery.isLoading ? (
              <span className="spinner" />
            ) : series.map((row) => (
              <div className="ck" key={row.date}>
                <div>
                  <b>{fmtDate(row.date)}</b>
                  <small>{row.small}</small>
                </div>
                <span className={`pl ${row.pillClass}`} style={{ marginTop: 0 }}>
                  {row.status === 'Today' ? 'Today' : row.status === 'Entered' ? 'Entered' : row.status === 'Carried' ? 'Carried forward' : 'No rate'}
                </span>
                <b className="tabular">{row.applied != null ? row.applied.toFixed(2) : '—'}</b>
                {row.id ? (
                  <button
                    type="button"
                    className="bt bo"
                    title="Delete this rate entry"
                    disabled={remove.isPending}
                    onClick={() => {
                      if (window.confirm(`Delete the rate for ${fmtDate(row.date)}?`)) remove.mutate(row.id!);
                    }}
                  >
                    ✕
                  </button>
                ) : (
                  <span />
                )}
              </div>
            ))}
          </div>
        </div>

        <div className="sd">
          <div className="cd">
            <h2>How it is used</h2>
            <small style={{ display: 'block', marginBottom: 6 }}>Foreign guest rates are quoted in {nonBase[0]?.code ?? 'USD'}.</small>
            <small style={{ display: 'block', marginBottom: 6 }}>Night audit and bills use the applied rate for that day.</small>
            <small style={{ display: 'block', marginBottom: 6 }}>The rate used is saved on every bill, so old bills never change.</small>
            <small style={{ display: 'block' }}>If no rate is entered for a day, the last rate is used.</small>
          </div>
        </div>
      </div>
    </>
  );
}
