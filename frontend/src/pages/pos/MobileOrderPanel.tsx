import { useState, type ReactNode, type PointerEvent as ReactPointerEvent } from 'react';
import type { OrderDto, OrderType, ProductCategoryDto, ProductDto } from '../../api/types';
import type { KotCancellation } from '../../lib/printKot';
import { isKitchenReleased } from '../../lib/kotLock';
import { SearchIcon } from '../../components/icons';
import { IS_CANTEEN } from '../../lib/edition';
import { ProductImage } from '../../components/ProductImage';

function formatRs(n: number) {
  return `Rs. ${n.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

function gradientFor(seed: string) {
  let hash = 0;
  for (let i = 0; i < seed.length; i++) hash = (hash * 31 + seed.charCodeAt(i)) >>> 0;
  const hue = hash % 360;
  return `linear-gradient(150deg, oklch(72% 0.11 ${hue}), oklch(46% 0.08 ${hue}))`;
}

export interface MobileOrderPanelProps {
  orderType: OrderType;
  order: OrderDto | null;
  tableNumber?: string;
  onBackToTables?: () => void;
  search: string;
  onSearch: (v: string) => void;
  categories: ProductCategoryDto[];
  categoryId: string | null;
  onCategory: (id: string | null) => void;
  products: ProductDto[];
  productsLoading: boolean;
  lineQtyByProduct: Map<string, number>;
  onAdd: (p: ProductDto) => void;
  addPending: boolean;
  onStep: (lineId: string, delta: number) => void;
  pendingCancels: KotCancellation[];
  orderNoteDraft: string;
  onOrderNote: (v: string) => void;
  onOrderNoteBlur: () => void;
  lineNoteDrafts: Record<string, string>;
  onLineNoteChange: (id: string, v: string) => void;
  onLineNoteBlur: (id: string) => void;
  openNoteLineId: string | null;
  onToggleNote: (id: string) => void;
  payable: number;
  canCancelBill: boolean;
  onPrintKot: () => void;
  printPending: boolean;
  onCancelOrder: () => void;
  openOrders: OrderDto[];
  onResumeOrder: (o: OrderDto) => void;
  /** Extra row pinned at the top of the panel (the Actions panel on the
   *  canteen build) — rendered between the bar and the product search. */
  topActions?: ReactNode;
  /** Card-reorder mode (the POS screen's "Reorder"). The drag logic lives in
   *  PosPage — this panel only mirrors the desktop grid: same serial badge,
   *  same hint bar, same save-per-drop. */
  reorder?: ReorderControls;
}

/** PosPage's reorder state, handed to whichever grid is on screen. */
export interface ReorderControls {
  /** true while the counter is arranging cards */
  active: boolean;
  /** the arrangement being edited — null while inactive */
  list: ProductDto[] | null;
  /** index of the card being dragged, for the lifted styling */
  dragIndex: number | null;
  /** whether this role may reorder at all (Product.canEdit) */
  canStart: boolean;
  onStart: () => void;
  onFinish: () => void;
  onPointerDown: (e: ReactPointerEvent<HTMLButtonElement>, index: number) => void;
}

/** Phone-first order capture. Products + category rail stay full-screen so a
 *  new tap never hides the rest of the menu; the picked items live in a fixed
 *  bottom bar and a slide-up cart sheet, and the operator can jump back to the
 *  tables view at any time before an order is punched to the kitchen. */
export function MobileOrderPanel(p: MobileOrderPanelProps) {
  const [cartOpen, setCartOpen] = useState(false);
  const [openOrdersOpen, setOpenOrdersOpen] = useState(false);
  const itemCount = p.order?.lines.reduce((s, l) => s + l.quantity, 0) ?? 0;
  // Reorder mode renders the LOCAL arrangement: the products query only
  // reflects a save, so reading it mid-drag would snap the cards back.
  const shown = p.reorder?.active ? (p.reorder.list ?? []) : p.products;

  return (
    <div className="mpos">
      <div className="mpos-bar">
        <div className="mpos-bar-left">
          {p.onBackToTables && (
            <button className="mpos-back" aria-label="Back to tables" onClick={p.onBackToTables}>
              ←
            </button>
          )}
          <div className="mpos-context">
            <div className="mpos-context-title">{p.orderType === 'DineIn' ? `Table ${p.tableNumber ?? ''}` : p.orderType}</div>
            {p.order ? <div className="mpos-context-sub">#{p.order.orderNumber}</div> : <div className="mpos-context-sub">Tap items to add</div>}
          </div>
        </div>
        <div className="mpos-bar-right">
          <button className="mpos-open-btn" onClick={() => setOpenOrdersOpen((v) => !v)}>
            Open ({p.openOrders.length})
          </button>
        </div>
      </div>

      {openOrdersOpen && (
        <div className="mpos-openorders">
          {p.openOrders.length === 0 ? (
            <div className="page-sub" style={{ padding: 10 }}>No open orders.</div>
          ) : (
            p.openOrders.map((o) => (
              <button
                key={o.id}
                className="mpos-open-order"
                onClick={() => {
                  p.onResumeOrder(o);
                  setOpenOrdersOpen(false);
                }}
              >
                <span>
                  #{o.orderNumber}
                  {o.tableNumber ? ` · Table ${o.tableNumber}` : ` · ${o.orderType}`}
                </span>
                <span className="tabular">{formatRs(o.grandTotalAmount)}</span>
              </button>
            ))
          )}
        </div>
      )}

      {p.topActions}

      <div className="mpos-search">
        <SearchIcon />
        <input placeholder="Search product" value={p.search} onChange={(e) => p.onSearch(e.target.value)} />
      </div>

      <div className="cats">
        {p.reorder?.active ? (
          <>
            <span className="muted" style={{ fontSize: 12, alignSelf: 'center' }}>
              Drag the cards into the order you want — each one is renumbered 1…{p.reorder.list?.length ?? 0} and saved as you go.
            </span>
            <button className="cat-pill on" style={{ marginLeft: 'auto' }} onClick={p.reorder.onFinish}>
              Done
            </button>
          </>
        ) : (
          <>
            <button className={`cat-pill${p.categoryId === null ? ' on' : ''}`} onClick={() => p.onCategory(null)}>
              All Items
            </button>
            {p.categories.map((c) => (
              <button key={c.id} className={`cat-pill${p.categoryId === c.id ? ' on' : ''}`} onClick={() => p.onCategory(c.id)}>
                {c.name}
              </button>
            ))}
            {p.reorder?.canStart && (
              <button
                className="cat-pill"
                style={{ marginLeft: 'auto' }}
                onClick={p.reorder.onStart}
                title="Arrange the item cards — drag them into the order you want"
              >
                Reorder
              </button>
            )}
          </>
        )}
      </div>

      {p.productsLoading ? (
        <div className="empty-state">
          <span className="spinner" /> Loading products…
        </div>
      ) : shown.length === 0 ? (
        <div className="empty-state">No products match.</div>
      ) : (
        <div className="pgrid mpos-grid">
          {shown.map((prod, idx) => {
            const qty = p.lineQtyByProduct.get(prod.id);
            const ro = p.reorder;
            const dragging = !!ro?.active && ro.dragIndex === idx;
            return (
              <button
                key={prod.id}
                className={`pcard${dragging ? ' pcard-dragging' : ''}`}
                data-idx={ro?.active ? idx : undefined}
                onClick={ro?.active ? undefined : () => p.onAdd(prod)}
                disabled={!ro?.active && p.addPending}
                onPointerDown={ro?.active ? (e) => ro.onPointerDown(e, idx) : undefined}
                style={ro?.active ? { touchAction: 'none', cursor: 'grab' } : undefined}
              >
                {prod.productType === 'Service' && prod.isRecipe && <div className="precipe">Recipe</div>}
                {ro?.active ? (
                  // the serial this card is about to be written as
                  <div className="qbadge">{idx + 1}</div>
                ) : qty ? (
                  <div className="qbadge">{qty}</div>
                ) : null}
                {prod.imagePath ? (
                  <ProductImage productId={prod.id} imagePath={prod.imagePath} className="pimg-photo" />
                ) : (
                  <div className="pimg-photo" style={{ background: gradientFor(prod.name) }} />
                )}
                <div className="pname">{prod.name}</div>
                <div className="pprice">Rs. {prod.salePrice}</div>
              </button>
            );
          })}
        </div>
      )}

      {p.order && (
        <button className="mpos-cartbar" onClick={() => setCartOpen(true)}>
          <span className="mpos-cartbar-count">
            {itemCount} item{itemCount === 1 ? '' : 's'}
          </span>
          <span className="mpos-cartbar-total tabular">{formatRs(p.payable)}</span>
          <span className="mpos-cartbar-view">View ▸</span>
        </button>
      )}

      {cartOpen && p.order && (
        <div className="mpos-backdrop" onClick={() => setCartOpen(false)}>
          <div className="mpos-sheet" onClick={(e) => e.stopPropagation()}>
            <div className="mpos-sheet-head">
              <div className="mpos-sheet-title">
                {p.orderType === 'DineIn' ? `Table ${p.tableNumber ?? ''}` : p.orderType}
                {p.order && <span className="mpos-sheet-sub"> · #{p.order.orderNumber}</span>}
              </div>
              <button className="btn-ghost" style={{ border: 'none', background: 'none', fontSize: 16 }} onClick={() => setCartOpen(false)}>
                ✕
              </button>
            </div>

            <div className="mpos-sheet-items">
              {p.order.lines.length === 0 && (
                <div className="empty-state">
                  <span className="muted">No items yet — tap products to add them.</span>
                </div>
              )}
              {p.order.lines.map((line) => {
                const locked = isKitchenReleased(line);
                const pc = (p.pendingCancels ?? []).find((x) => x.lineId === line.id);
                const pendingQty = pc?.quantity ?? 0;
                const workingQty = line.quantity - pendingQty;
                const workingTotal = line.lineTotalAmount * (line.quantity > 0 ? workingQty / line.quantity : 0);
                return (
                  <div className="citem mpos-citem" key={line.id} style={{ opacity: pc ? 0.55 : undefined }}>
                    <div className="mpos-citem-main">
                      <div className="cimg" style={{ background: gradientFor(line.productName) }} />
                      <div className="mpos-citem-info">
                        <div className="cname">{line.productName}</div>
                        <div className="cunit">{formatRs(line.unitPrice)} each</div>
                      </div>
                      <div className="stepper">
                        <button className="step-btn" disabled={locked} onClick={() => p.onStep(line.id, -1)}>
                          –
                        </button>
                        <span className="cqty">{workingQty}</span>
                        <button className="step-btn" onClick={() => p.onStep(line.id, 1)}>
                          +
                        </button>
                      </div>
                      <div className="mpos-citem-total tabular">{formatRs(workingTotal)}</div>
                    </div>
                    {p.openNoteLineId === line.id ? (
                      <textarea
                        className="input"
                        rows={2}
                        autoFocus
                        placeholder="Item remarks (extra spicy, no onion…)"
                        value={p.lineNoteDrafts[line.id] ?? ''}
                        onChange={(e) => p.onLineNoteChange(line.id, e.target.value)}
                        onBlur={() => p.onLineNoteBlur(line.id)}
                      />
                    ) : (
                      <button
                        className="mpos-note-btn"
                        onClick={() => p.onToggleNote(line.id)}
                      >
                        <span className={line.note ? 'note-dot' : undefined} />
                        {line.note ? line.note : 'Add note'}
                      </button>
                    )}
                    {locked && (
                      <div className="cancel-tag kds-locked-tag" style={{ fontSize: 11 }}>
                        ✓ Sent from kitchen — can't be cancelled or reduced (tap + to order another)
                      </div>
                    )}
                    {!locked && pc && (
                      <div className="cancel-tag" style={{ fontSize: 11, color: 'var(--danger)' }}>
                        {pendingQty} item{pendingQty === 1 ? '' : 's'} pending cancel — will be removed on Print KOT
                      </div>
                    )}
                  </div>
                );
              })}
            </div>

            {/* Remarks on the current bill — optional, saved on blur (blank
                clears it). The canteen build dropped this line once; it is back
                because a credit sale needs a "what is this for" note on the
                bill, and the Sales Book now prints it in its Remarks column. */}
            <div className="note-block compact">
              <input
                className="input"
                placeholder={IS_CANTEEN ? 'Remarks (optional) — purpose of this bill / credit…' : 'Table / bill remarks…'}
                value={p.orderNoteDraft}
                onChange={(e) => p.onOrderNote(e.target.value)}
                onBlur={p.onOrderNoteBlur}
              />
            </div>

            <div className="mpos-sheet-total">
              <span>Total Payable</span>
              <span className="tabular">{formatRs(p.payable)}</span>
            </div>

            <div className="mpos-sheet-actions">
              <button className="btn btn-danger" disabled={!p.canCancelBill} onClick={p.onCancelOrder}>
                Cancel Order
              </button>
              {p.order.lines.length > 0 && (
                <button className="btn btn-primary" disabled={p.printPending} onClick={p.onPrintKot}>
                  {p.printPending ? <span className="spinner" /> : 'Print KOT'}
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}