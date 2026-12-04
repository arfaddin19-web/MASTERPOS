import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  getProductBom,
  listProducts,
  setProductBom,
  updateProduct,
} from '../../api/masters';
import type { ProductBomLineDto, UpsertProductRequest } from '../../api/masters';
import type { ProductDto } from '../../api/types';
import { Banner, Switch, useBanner } from '../../components/Shared';
import { formatRs } from '../../lib/format';

const editBtnStyle: React.CSSProperties = {
  padding: '3px 9px',
  borderRadius: 6,
  fontSize: 11,
  fontWeight: 600,
  border: '1px solid var(--border)',
  cursor: 'pointer',
  background: 'var(--surface)',
  color: 'var(--text-dim)',
};

interface BomLine {
  key: string;
  componentProductId: string;
  quantity: string;
  unitName: string;
}

const toEditorLines = (lines: ProductBomLineDto[]): BomLine[] =>
  lines.map((l) => ({
    key: l.componentProductId,
    componentProductId: l.componentProductId,
    quantity: String(l.quantity),
    unitName: l.unitName,
  }));

/** A service item is only a recipe when its isRecipe flag is on; flipping it
 * means re-sending the whole (unchanged) product payload except that flag. */
const serviceRequest = (p: ProductDto, isRecipe: boolean): UpsertProductRequest => ({
  name: p.name,
  itemCode: p.itemCode,
  productType: p.productType,
  categoryId: p.categoryId,
  groupId: p.groupId,
  unitId: p.unitId,
  defaultWarehouseId: p.defaultWarehouseId,
  barcode: p.barcode,
  purchasePrice: p.purchasePrice,
  salePrice: p.salePrice,
  isVatApplicable: p.isVatApplicable,
  reorderLevel: p.reorderLevel,
  kotStation: p.kotStation,
  prepTimeMinutes: p.prepTimeMinutes,
  trackInPos: p.trackInPos,
  isActive: p.isActive,
  isRecipe,
  unitConversions: (p.unitConversions ?? []).map((c) => ({ unitId: c.unitId, factor: c.factor })),
});

export function BomTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const [search, setSearch] = useState('');
  const [activeId, setActiveId] = useState<string | null>(null);
  const [isRecipe, setIsRecipe] = useState(true);
  const [bomLines, setBomLines] = useState<BomLine[]>([]);

  const productsQuery = useQuery({ queryKey: ['masters-products'], queryFn: () => listProducts() });
  const rawQuery = useQuery({ queryKey: ['masters-products-raw'], queryFn: () => listProducts({ productType: 'Raw' }) });

  const services = useMemo(
    () => (productsQuery.data ?? []).filter((p) => p.productType === 'Service'),
    [productsQuery.data],
  );
  const recipeIds = useMemo(() => services.filter((s) => s.isRecipe).map((s) => s.id), [services]);
  const ingredientCandidates = useMemo(() => (rawQuery.data ?? []).filter((p) => p.isActive), [rawQuery.data]);

  const bomsQuery = useQuery({
    // The recipe SET is part of the key on purpose. Flipping "Recipe" on adds
    // an id to recipeIds, and with a constant key React Query kept serving the
    // previous fetch — the row then read "0 ing" even though the write had
    // succeeded (the reported "says saved but still shows 0 ing; only the
    // second Save takes it"). The invalidation fired while recipeIds still
    // lacked the new id, so it refetched WITHOUT it. A new key = a fresh fetch
    // with the current id list the moment the flag lands, so the badge can
    // never lag the flag. ['boms', …] still prefix-matches every
    // invalidateQueries({ queryKey: ['boms'] }) below, so a qty edit on an
    // existing recipe refreshes exactly as before.
    queryKey: ['boms', recipeIds],
    queryFn: async () => {
      const entries = await Promise.all(recipeIds.map((id) => getProductBom(id).then((lines) => [id, lines] as const)));
      return Object.fromEntries(entries) as Record<string, ProductBomLineDto[]>;
    },
    enabled: recipeIds.length > 0,
    staleTime: 30_000,
  });
  const bomMap = bomsQuery.data ?? {};

  const priceOf = useMemo(() => new Map((productsQuery.data ?? []).map((p) => [p.id, p.purchasePrice])), [productsQuery.data]);

  const costOf = (lines: ProductBomLineDto[] | BomLine[]): number => {
    let total = 0;
    for (const l of lines) {
      if (!l.componentProductId) continue;
      const qty = typeof l.quantity === 'string' ? Number(l.quantity) : l.quantity;
      if (!Number.isFinite(qty) || qty <= 0) continue;
      total += (priceOf.get(l.componentProductId) ?? 0) * qty;
    }
    return Math.round(total * 100) / 100;
  };

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return services.filter((s) => !q || s.name.toLowerCase().includes(q));
  }, [services, search]);

  const selected = (productsQuery.data ?? []).find((p) => p.id === activeId) ?? null;
  const editorCost = costOf(bomLines);

  function selectService(id: string) {
    const p = (productsQuery.data ?? []).find((x) => x.id === id);
    if (!p) return;
    setActiveId(id);
    setIsRecipe(p.isRecipe);
    setBomLines(p.isRecipe ? toEditorLines(bomMap[id] ?? []) : []);
    clear();
  }

  function closeEditor() {
    setActiveId(null);
    setBomLines([]);
    clear();
  }

  function addBomRow() {
    setBomLines((rows) => [
      ...rows,
      { componentProductId: '', quantity: '', unitName: '', key: `new-${rows.length}-${Date.now()}` },
    ]);
  }
  function updateBomRow(key: string, patch: Partial<BomLine>) {
    setBomLines((rows) => rows.map((r) => (r.key === key ? { ...r, ...patch } : r)));
  }
  function removeBomRow(key: string) {
    setBomLines((rows) => rows.filter((r) => r.key !== key));
  }
  function clearEditor() {
    setBomLines([]);
    clear();
  }

  const saveMutation = useMutation({
    mutationFn: async ({ andNext }: { andNext: boolean }) => {
      if (!selected) throw new Error('Nothing selected.');
      const validLines = bomLines.filter((l) => l.componentProductId && l.quantity !== '' && Number(l.quantity) > 0);
      const flipped = selected.isRecipe !== isRecipe;
      let saved: ProductBomLineDto[] | null = null;
      try {
        if (flipped) await updateProduct(selected.id, serviceRequest(selected, isRecipe));
        if (isRecipe) {
          saved = await setProductBom(
            selected.id,
            validLines.map((l) => ({ componentProductId: l.componentProductId, quantity: Number(l.quantity) })),
          );
        }
      } finally {
        // ORDER MATTERS — this invalidate is what grows recipeIds, i.e. what
        // mounts the recipes query under its NEW key. Run it BEFORE the BOM
        // write and that query fetches while the write is still in flight,
        // comes back empty, and nothing invalidates it afterwards: the row
        // then reads "0 ing" until a second Save — exactly the reported bug.
        // LAST, the fetch triggered by the flag change always runs after the
        // write that backs it, so the badge can only ever show the saved lines.
        if (flipped) await queryClient.invalidateQueries({ queryKey: ['masters-products'] });
      }
      if (saved) {
        await queryClient.invalidateQueries({ queryKey: ['boms'] });
        setBomLines(toEditorLines(saved));
      }
      succeed(andNext ? 'Saved — moved to next.' : `Recipe for "${selected.name}" saved.`);
      return andNext;
    },
    onSuccess: (andNext) => {
      if (!andNext || !selected) return;
      const idx = filtered.findIndex((s) => s.id === selected.id);
      const next = filtered[idx >= 0 && idx + 1 < filtered.length ? idx + 1 : 0];
      if (next) selectService(next.id);
    },
    onError: fail,
  });

  const rowCost = (p: ProductDto) => (p.isRecipe ? costOf(bomMap[p.id] ?? []) : null);

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="two-col">
        <div className="list-card" style={{ maxHeight: 560 }}>
          <div className="search-row" style={{ marginBottom: 10 }}>
            <input
              className="input"
              placeholder="Search service items…"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>
          <table className="list-compact">
            <thead>
              <tr>
                <th>Service Name</th>
                <th>Recipe</th>
                <th style={{ width: 90, textAlign: 'right' }}>Costing</th>
              </tr>
            </thead>
            <tbody>
              {filtered.map((s) => (
                <tr key={s.id} className={`row-clickable${s.id === activeId ? ' row-selected' : ''}`} onClick={() => selectService(s.id)}>
                  <td style={{ color: 'var(--text)', whiteSpace: 'nowrap' }}>{s.name}</td>
                  <td>
                    {!s.isRecipe ? (
                      <span className="muted" style={{ fontSize: 11 }}>
                        Not a recipe
                      </span>
                    ) : bomMap[s.id] === undefined ? (
                      // The recipe flag has landed but its lines are still in
                      // flight (a just-saved entry). Showing "0 ing" here was
                      // the misleading half of the bug: an empty recipe and an
                      // un-fetched one are different things.
                      <span className="muted" style={{ fontSize: 11 }}>
                        …
                      </span>
                    ) : (
                      <span className="badge badge-gold">{bomMap[s.id].length} ing</span>
                    )}
                  </td>
                  <td className="tabular" style={{ textAlign: 'right' }}>
                    {s.isRecipe && bomMap[s.id] !== undefined ? (
                      formatRs(rowCost(s) ?? 0)
                    ) : (
                      <span className="muted">—</span>
                    )}
                  </td>
                </tr>
              ))}
              {filtered.length === 0 && (
                <tr>
                  <td colSpan={3} className="muted" style={{ textAlign: 'center', padding: 30 }}>
                    No service items found.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>

        <div className="form-card compact">
          {!selected ? (
            <div className="muted" style={{ padding: 16 }}>
              Select a service item on the left to set its recipe.
            </div>
          ) : (
            <>
              <div className="form-head">
                <div>
                  <div className="form-title">{selected.name}</div>
                  <div className="form-sub">{selected.itemCode ?? 'no item code'}</div>
                </div>
                <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                  <span className="chip">Service</span>
                  <button className="icon-btn" title="Close" onClick={closeEditor}>
                    ✕
                  </button>
                </div>
              </div>

              <div className="field" style={{ marginTop: 14 }}>
                <label>Recipe</label>
                <div className="toggle-field">
                  <span>{isRecipe ? 'On — this is a recipe with ingredients' : 'Off — plain service line'}</span>
                  <Switch on={isRecipe} onToggle={() => setIsRecipe((v) => !v)} />
                </div>
              </div>

              {isRecipe && (
                <div className="field" style={{ marginTop: 10 }}>
                  <label>Bill of Materials</label>
                  <div className="bom-card" style={{ marginTop: 8 }}>
                    <div className="bom-head">
                      <div className="bom-title">Recipe · Bill of Materials (Raw ingredients only)</div>
                    </div>
                    <div className="bom-row" style={{ color: 'var(--text-faint)', fontSize: 10, textTransform: 'uppercase', letterSpacing: '.3px' }}>
                      <div>Ingredient</div>
                      <div>Qty</div>
                      <div>Unit</div>
                      <div></div>
                    </div>
                    {bomLines.map((line) => (
                      <div className="bom-row" key={line.key}>
                        <select
                          className="input"
                          value={line.componentProductId}
                          onChange={(e) => {
                            const id = e.target.value;
                            const prod = (productsQuery.data ?? []).find((p) => p.id === id);
                            updateBomRow(line.key, { componentProductId: id, unitName: prod?.unitName ?? '' });
                          }}
                        >
                          <option value="">Select ingredient…</option>
                          {ingredientCandidates.map((p) => (
                            <option key={p.id} value={p.id}>
                              {p.name}
                            </option>
                          ))}
                        </select>
                        <input
                          className="input"
                          type="number"
                          step="0.001"
                          min="0"
                          placeholder="Qty"
                          value={line.quantity}
                          onChange={(e) => updateBomRow(line.key, { quantity: e.target.value })}
                        />
                        <input className="input" value={line.unitName} readOnly />
                        <button className="bom-remove" onClick={() => removeBomRow(line.key)}>
                          ✕
                        </button>
                      </div>
                    ))}
                    <button className="bom-add" onClick={addBomRow}>
                      + Add Ingredient
                    </button>
                    <div className="bom-cost">
                      <span>Ingredient cost</span>
                      <span>{formatRs(editorCost)}</span>
                    </div>
                  </div>
                </div>
              )}

              <div className="form-foot" style={{ marginTop: 16 }}>
                <button
                  className="btn btn-primary"
                  style={{ flex: 1, justifyContent: 'center' }}
                  disabled={saveMutation.isPending}
                  onClick={() => saveMutation.mutate({ andNext: false })}
                >
                  {saveMutation.isPending ? <span className="spinner" /> : 'Save'}
                </button>
                <button
                  className="btn"
                  style={Object.assign({ flex: 1, justifyContent: 'center' }, editBtnStyle, { fontSize: 12, fontWeight: 600 })}
                  disabled={saveMutation.isPending}
                  onClick={() => saveMutation.mutate({ andNext: true })}
                >
                  Save &amp; Next
                </button>
                <button className="btn" style={{ flex: 1, justifyContent: 'center' }} onClick={clearEditor}>
                  Clear
                </button>
              </div>
            </>
          )}
        </div>
      </div>
    </>
  );
}