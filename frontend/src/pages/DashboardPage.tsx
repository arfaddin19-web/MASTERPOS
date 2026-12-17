import { useEffect, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { AppShell } from '../components/AppShell';
import { getProfitLoss, getReorderSuggestions, getSalesForecast, getSalesItemwise, getSalesSummary } from '../api/reports';
import { getLicense } from '../api/license';
import { LicenseWarningBanner } from '../components/LicenseWarningBanner';
import { listTables } from '../api/masters';
import { useAuth } from '../auth/AuthContext';
import { activeBranchId } from '../lib/branch';
import { IS_CANTEEN } from '../lib/edition';
import { formatRsCompact, todayIso } from '../lib/format';
import { formatBsDate, formatBsDateNepali, isoToBsStr, toBsDate } from '../lib/nepaliDate';
import type { SalesForecastDto } from '../api/types';

// Dashboard KPI cards round to whole rupees (unlike the 2-decimal formatRs
// used everywhere money needs to reconcile exactly, e.g. POS/Transactions).
function formatRs(n: number) {
  return `Rs. ${Math.round(n).toLocaleString('en-IN')}`;
}

function daysAgoIso(n: number) {
  const d = new Date();
  d.setDate(d.getDate() - n);
  return d.toISOString().slice(0, 10);
}

function greeting() {
  const hour = new Date().getHours();
  if (hour < 12) return 'Good morning';
  if (hour < 17) return 'Good afternoon';
  return 'Good evening';
}

const dayNum = (iso: string) => (isoToBsStr(iso).match(/\d+$/)?.[0] ?? '·');

/** Two-series SVG line chart: 14 actual days in gold behind "Today", a
 *  7-day forecast in blue out in front with a dashed divider between.
 *  Y-axis = even-step rupee amounts, X-axis = BS/AD day-of-month.
 *  Click any dot for the exact figure of that date. */
function ForecastLineChart({ data }: { data: SalesForecastDto }) {
  const history = data.history ?? [];
  const [sel, setSel] = useState<number | null>(null);
  if (history.length === 0) {
    return <div className="empty-state">Not enough sales history to chart a forecast yet.</div>;
  }

  // The chart fills whatever space the card gives it: measure the actual box
  // and size the viewBox to match, so the plot uses ALL of the card instead
  // of leaving blank space below a fixed-aspect SVG.
  const fillRef = useRef<HTMLDivElement>(null);
  const [box, setBox] = useState<{ w: number; h: number } | null>(null);
  useEffect(() => {
    const el = fillRef.current;
    if (!el) return;
    const update = () => {
      const r = el.getBoundingClientRect();
      if (r.width > 8 && r.height > 8) setBox({ w: r.width, h: r.height });
    };
    update();
    const ro = new ResizeObserver(update);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const W = box?.w ?? 660, H = box?.h ?? 360, PL = 48, PR = 10, PT = 16, PB = 50;
  const cells = [
    ...history.map((h) => ({ date: h.date, amount: h.amount, forecast: false })),
    ...data.rows.map((r) => ({ date: r.date, amount: r.predictedAmount, forecast: true })),
  ];
  const max = Math.max(1, ...cells.map((c) => c.amount));
  const n = cells.length;

  const STEP_NICES = [2, 4, 5, 8, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000, 20000, 25000, 50000, 100000];
  const step = STEP_NICES.find((s) => Math.ceil(max / s) <= 8) ?? Math.ceil(max / 8);
  const maxTick = step * Math.ceil(max / step);

  const xFor = (i: number) => PL + (i / Math.max(1, n - 1)) * (W - PL - PR);
  const yFor = (v: number) => PT + (1 - v / maxTick) * (H - PT - PB);

  const histPts = cells.slice(0, history.length).map((c, i) => `${xFor(i).toFixed(1)},${yFor(c.amount).toFixed(1)}`);
  const fcPts = [
    `${xFor(history.length - 1).toFixed(1)},${yFor(history[history.length - 1].amount).toFixed(1)}`,
    ...cells.slice(history.length).map((c, i) => `${xFor(history.length + i).toFixed(1)},${yFor(c.amount).toFixed(1)}`),
  ];

  const ticks = Array.from({ length: maxTick / step }, (_, k) => (k + 1) * step);
  const tickLbl = (v: number) => formatRsCompact(v).replace(/^Rs\.\s*/, '');

  const first = toBsDate(cells[0].date);
  const last = toBsDate(cells[n - 1].date);
  const adShort = (iso: string) => {
    const d = new Date(iso + 'T00:00:00');
    return `${d.toLocaleDateString('en-GB', { month: 'short' })} ${d.getDate()}`;
  };
  const xCap = `X: BS dates (day of month) -- ${first.monthName} ${first.day} - ${last.monthName} ${last.day} ${last.year} | AD ${adShort(cells[0].date)} - ${adShort(cells[n - 1].date)} ${new Date(cells[n - 1].date + 'T00:00:00').getFullYear()}`;
  const yCap = 'Y: amount in Nepali Rupees (NPR)';

  const plotMidY = PT + (H - PT - PB) / 2;
  const selCell = sel != null ? cells[sel] : null;

  return (
    <>
      <div className="dash-line-readout">
        {selCell ? (
          <>
            <span className="hl">Rs. {selCell.amount.toLocaleString('en-IN', { maximumFractionDigits: 2 })}</span>
            <span className="dim">{formatBsDate(selCell.date)} · {selCell.date} · {selCell.forecast ? 'Forecast' : 'Actual'}</span>
          </>
        ) : (
          <span className="dim">Click a dot for that date's exact figure.</span>
        )}
      </div>
      <div className="dash-chart-fill" ref={fillRef}>
        <svg className="dash-line" viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="xMidYMid meet" role="img" aria-label="Sales trend and forecast">
          {ticks.map((t, i) => (
            <line key={i} className="dash-line-grid" x1={PL} y1={yFor(t)} x2={W - PR} y2={yFor(t)} />
          ))}
          <line className="dash-line-grid" x1={PL} y1={yFor(0)} x2={W - PR} y2={yFor(0)} />
          {ticks.map((t, i) => (
            <text key={i} className="dash-line-y" x={PL - 8} y={yFor(t) + 3} textAnchor="end">{tickLbl(t)}</text>
          ))}
          <text className="dash-line-ylbl" textAnchor="middle" transform={`translate(13 ${plotMidY}) rotate(-90)`}>Amount (Rs.)</text>
          <line className="dash-line-div" x1={xFor(history.length - 1)} y1={PT} x2={xFor(history.length - 1)} y2={H - PB} />
          <polyline className="dash-line-hist" points={histPts.join(' ')} />
          <polyline className="dash-line-fc" points={fcPts.join(' ')} />
          {cells.map((c, i) => (
            <circle
              key={c.date}
              className={`${c.forecast ? 'dash-line-dot-f' : 'dash-line-dot-h'}${sel === i ? ' sel' : ''}`}
              cx={xFor(i)}
              cy={yFor(c.amount)}
              r={sel === i ? 5 : 3}
              role="button"
              aria-label={`${c.date} ${formatBsDate(c.date)} ${formatRsCompact(c.amount)}`}
              onClick={() => setSel(i)}
            >
              <title>{c.date} — {formatRsCompact(c.amount)}</title>
            </circle>
          ))}
          {cells.map((c, i) => (
            <text key={c.date} className={`dash-line-lbl${i === history.length - 1 ? ' today' : ''}`} x={xFor(i)} y={H - 32} textAnchor="middle">{i === history.length - 1 ? 'Today' : dayNum(c.date)}</text>
          ))}
          <text className="dash-line-cap" x={PL} y={H - 16} textAnchor="start">{xCap}</text>
          <text className="dash-line-cap" x={PL} y={H - 3} textAnchor="start">{yCap}</text>
        </svg>
      </div>
      <div className="fc-legend">
        <span className="fc-legend-item"><i className="fc-swatch fc-swatch-hist" /> Actual ({data.historyDays} days)</span>
        <span className="fc-legend-item"><i className="fc-swatch fc-swatch-fc" /> Forecast ({data.forecastDays} days)</span>
      </div>
    </>
  );
}

export function DashboardPage() {
  const { session } = useAuth();
  const today = todayIso();

  const salesQuery = useQuery({
    queryKey: ['sales-summary', today, activeBranchId(session?.defaultBranchId)],
    queryFn: () => getSalesSummary(today, today, activeBranchId(session?.defaultBranchId)),
  });
  const reorderQuery = useQuery({ queryKey: ['reorder-suggestions'], queryFn: getReorderSuggestions });

  // Canteen dashboard (IS_CANTEEN): the counter wants today's income vs
  // expense and its best sellers instead of the table/reorder widgets the
  // restaurant layout shows. Both queries are disabled elsewhere so a POS
  // build never pays for them.
  const incomeExpenseQuery = useQuery({
    queryKey: ['dashboard-pl-today', today],
    queryFn: () => getProfitLoss(today, today),
    enabled: IS_CANTEEN,
  });
  const topItemsQuery = useQuery({
    queryKey: ['dashboard-itemwise-today', today],
    queryFn: () => getSalesItemwise(today, today),
    enabled: IS_CANTEEN,
  });

  // Table-occupancy KPI: cafe AND hotel businesses run the restaurant
  // (a hotel bills room service to the folio), trading does not.
  const isCafe = session?.businessType === 'Cafe' || session?.businessType === 'Hotel';
  const tablesQuery = useQuery({
    queryKey: ['dashboard-tables', session?.defaultBranchId],
    queryFn: () => listTables(session?.defaultBranchId ?? undefined),
    enabled: isCafe && !IS_CANTEEN,
  });
  const tables = tablesQuery.data ?? [];
  const occupied = tables.filter((t) => t.status !== 'Vacant').length;

  const forecastFrom = daysAgoIso(13);
  const forecastQuery = useQuery({
    queryKey: ['sales-forecast', forecastFrom, today, 7],
    queryFn: () => getSalesForecast(forecastFrom, today, 7),
  });

  const reorderCount = reorderQuery.data?.length ?? 0;

  /** Today's itemwise lines are per order line — group them per product and
   *  rank by takings so "top selling" means the biggest sellers of the day,
   *  not whichever order happened to close last. */
  const topItems = (() => {
    const byProduct = new Map<string, { name: string; qty: number; amount: number }>();
    for (const line of topItemsQuery.data?.lines ?? []) {
      const current = byProduct.get(line.productId) ?? { name: line.productName, qty: 0, amount: 0 };
      current.qty += line.quantity;
      current.amount += line.amount;
      byProduct.set(line.productId, current);
    }
    return [...byProduct.values()].sort((a, b) => b.amount - a.amount).slice(0, 8);
  })();

  const licenseQuery = useQuery({ queryKey: ['license'], queryFn: getLicense });

  return (
    <AppShell
      title={`${greeting()}, ${session?.fullName ?? 'User'}`}
      titleClass="dash-title"
      topbarClass="topbar-dash"
      topbarExtra={<span className="chip np-date">{formatBsDateNepali(todayIso())}</span>}
    >
      <div className="dash-fill">
        <LicenseWarningBanner state={licenseQuery.data} />
        <div className="kpi-strip dash-kpi">
          <div className="card">
            <div className="kpi-label">Today's Sales</div>
            <div className="kpi-num tabular">
              {salesQuery.isLoading ? <span className="spinner" /> : formatRs(salesQuery.data?.grandTotal ?? 0)}
            </div>
          </div>
          <div className="card">
            <div className="kpi-label">Orders Today</div>
            <div className="kpi-num tabular">{salesQuery.isLoading ? <span className="spinner" /> : salesQuery.data?.orderCount ?? 0}</div>
          </div>
          {!IS_CANTEEN && (
            <div className="card">
              <div className="kpi-label">Tables Occupied</div>
              <div className="kpi-num tabular">
                {!isCafe ? '—' : tablesQuery.isLoading ? <span className="spinner" /> : occupied}
                {isCafe && <span className="kpi-num-sub"> / {tables.length}</span>}
              </div>
            </div>
          )}
          {IS_CANTEEN && (
            <>
              <div className="card">
                <div className="kpi-label">Income Today</div>
                <div className="kpi-num tabular">
                  {incomeExpenseQuery.isLoading ? <span className="spinner" /> : formatRs(incomeExpenseQuery.data?.totalIncome ?? 0)}
                </div>
              </div>
              <div className="card">
                <div className="kpi-label">Expense Today</div>
                <div className="kpi-num tabular">
                  {incomeExpenseQuery.isLoading ? <span className="spinner" /> : formatRs(incomeExpenseQuery.data?.totalExpenses ?? 0)}
                </div>
              </div>
            </>
          )}
          <div className="card">
            <div className="kpi-label">Low Stock Alert</div>
            <div className="kpi-num tabular">{reorderQuery.isLoading ? <span className="spinner" /> : reorderCount}</div>
            <div className="kpi-foot">
              <span className={'badge ' + (reorderCount > 0 ? 'badge-danger' : 'badge-success')}>
                {reorderCount > 0 ? 'Needs attention' : 'On track'}
              </span>
            </div>
          </div>
        </div>

      <div className="dash-two-col">
        <div className="dash-left">
          <div className="card dash-panel">
            <div className="card-head">
              <div className="card-title">Payment Mode — Today</div>
            </div>
            {salesQuery.data && salesQuery.data.byPaymentMode.length > 0 ? (
              <div className="stack">
                {salesQuery.data.byPaymentMode.map((row) => (
                  <div className="alert-row" key={row.paymentMode}>
                    <span>{row.paymentMode}</span>
                    <span className="tabular">{formatRs(row.amount)}</span>
                  </div>
                ))}
              </div>
            ) : (
              <div className="empty-state">No sales yet today.</div>
            )}
          </div>

          {IS_CANTEEN ? (
            <div className="card dash-panel">
              <div className="card-head">
                <div className="card-title">Top Selling Items — Today</div>
              </div>
              {topItemsQuery.isLoading ? (
                <div className="empty-state"><span className="spinner" /></div>
              ) : topItems.length > 0 ? (
                <div className="stack">
                  {topItems.map((item) => (
                    <div className="alert-row" key={item.name}>
                      <span style={{ display: 'flex', gap: 8, alignItems: 'center', minWidth: 0 }}>
                        <span className="badge badge-neutral">{item.qty}</span>
                        <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{item.name}</span>
                      </span>
                      <span className="tabular">{formatRs(item.amount)}</span>
                    </div>
                  ))}
                </div>
              ) : (
                <div className="empty-state">No items sold yet today.</div>
              )}
            </div>
          ) : (
            <div className="card dash-panel">
              <div className="card-head">
                <div className="card-title">Reorder Suggestions</div>
              </div>
              {reorderQuery.data && reorderQuery.data.length > 0 ? (
                <div className="stack">
                  {reorderQuery.data.slice(0, 5).map((row) => (
                    <div className="alert-row" key={row.productId}>
                      <span>{row.productName}</span>
                      <span className="badge badge-danger">short {row.shortBy}</span>
                    </div>
                  ))}
                </div>
              ) : (
                <div className="empty-state">Everything's above reorder level.</div>
              )}
            </div>
          )}
        </div>

        <div className="card dash-chart-card">
          <div className="card-head">
            <div className="card-title">Sales Trend &amp; Forecast</div>
            {forecastQuery.data && (
              <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                <span className={`badge ${forecastQuery.data.trendPercent >= 0 ? 'badge-success' : 'badge-danger'}`}>Trend {forecastQuery.data.trendPercent >= 0 ? '+' : ''}{forecastQuery.data.trendPercent}%</span>
                <span className="badge badge-neutral">next 7 days {formatRs(forecastQuery.data.totalPredicted)}</span>
              </div>
            )}
          </div>
          {forecastQuery.isLoading ? (
            <div className="empty-state"><span className="spinner" /></div>
          ) : forecastQuery.data ? (
            <ForecastLineChart data={forecastQuery.data} />
          ) : (
            <div className="empty-state">Forecast unavailable.</div>
          )}
        </div>
      </div>
      </div>
    </AppShell>
  );
}