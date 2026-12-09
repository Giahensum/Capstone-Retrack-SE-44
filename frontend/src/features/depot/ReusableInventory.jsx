import { Form, Input } from '@/components/forms/ValidatedForm';
import { useState } from 'react';
import { useDepotMutation, useDepotQuery, money, unitMoney, amount, number, date } from './depotApi';
import { QueryState, GridTable, Pager, inputClass, buttonClass, cellClass, Dialog, MutationError } from './components/DepotUI';
import BatchDetailSection from './components/BatchDetailSection';
import MoneyPreview from './components/MoneyPreview';

export default function ReusableInventory() {
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('AVAILABLE');
  const [view, setView] = useState('stock');
  const [selected, setSelected] = useState(null);
  const [showCosts, setShowCosts] = useState(false);
  const stock = useDepotQuery('stock/reusable', { page, search, status }, view === 'stock');
  const sales = useDepotQuery('stock/sales', { page, search }, view === 'sales');
  return <section className="space-y-4">
    <div className="flex flex-wrap items-center justify-between gap-3"><p className="text-sm text-d-on-surface-variant">Tivi, điện lạnh, nội thất… đã nhận và duyệt nhập. Ghi bán ngoài app sau khi giao hàng thực tế.</p><div className="flex gap-2">{[['stock', 'Hàng còn trong kho'], ['sales', 'Lịch sử bán ngoài']].map(([key, label]) => <button type="button" key={key} aria-pressed={view === key} className={view === key ? buttonClass : 'rounded-full border border-d-border-subtle px-4 py-2.5'} onClick={() => { setView(key); setPage(1); }}>{label}</button>)}</div></div>
    <label className="inline-flex gap-2 items-center text-sm text-d-on-surface-variant"><Input type="checkbox" checked={showCosts} onChange={e => setShowCosts(e.target.checked)} />Hiện giá vốn và chênh lệch (nâng cao)</label>
    <div className="grid gap-3 sm:grid-cols-2"><label>Tìm {view === 'stock' ? 'theo tên đồ' : 'tên đồ / ghi chú bán'}<Input type="search" maxLength={255} className={inputClass} value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} /></label>{view === 'stock' && <label>Tồn đồ cũ<select aria-label="Tồn đồ cũ" className={inputClass} value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="AVAILABLE">Còn hàng</option><option value="SOLD_OUT">Đã bán hết</option><option value="">Tất cả</option></select></label>}</div>
    {view === 'stock' ? <>
      <QueryState query={stock}><GridTable headers={['Món đồ / tình trạng', 'Nguồn', 'Đã nhận', 'Đã bán', 'Khả dụng', ...(showCosts ? ['Giá vốn / đơn vị'] : []), 'Thao tác']} empty={!stock.data?.items.length}>
        {stock.data?.items.map(x => <tr key={x.id}><td className={cellClass}><p className="font-semibold">{x.name}</p><p className="text-sm text-d-on-surface-variant">{x.conditionNote || 'Chưa kiểm tra / chưa ghi tình trạng'}</p></td><td className={cellClass}>{x.source}</td><td className={cellClass}>{number(x.receivedQuantity)} {x.unit}</td><td className={cellClass}>{number(x.soldQuantity)}</td><td className={cellClass}>{number(x.availableQuantity)} {x.unit}</td>{showCosts && <td className={cellClass}>{x.unitCost == null ? 'Chưa xác định' : unitMoney(amount(x, 'unitCost'))}</td>}<td className={cellClass}><button type="button" className={buttonClass} disabled={x.availableQuantity <= 0} onClick={() => setSelected(x)}>Ghi bán ngoài</button></td></tr>)}
      </GridTable><Pager page={page} setPage={setPage} total={stock.data?.totalCount} /></QueryState>
    </> : <QueryState query={sales}><GridTable headers={['Ngày ghi nhận', 'Món đồ', 'Lượng bán', 'Doanh thu', ...(showCosts ? ['Giá vốn phần bán', 'Chi phí bán', 'Chênh lệch trước thuế'] : []), 'Ghi chú']} empty={!sales.data?.items.length}>
      {sales.data?.items.map(x => <tr key={x.id}><td className={cellClass}>{date(x.createdAt)}</td><td className={cellClass}>{x.name}</td><td className={cellClass}>{number(x.quantity)}</td><td className={cellClass}>{money(x.revenue)}</td>{showCosts && <><td className={cellClass}>{x.costOfGoods == null ? 'Chưa xác định' : money(x.costOfGoods)}{x.hasReconciliation && <p className="text-xs text-d-primary mt-1">Sau đối soát: {x.adjustedCostOfGoods == null ? 'Chưa xác định' : money(x.adjustedCostOfGoods)}</p>}</td><td className={cellClass}>{money(x.sellingCost)}</td><td className={cellClass}>{x.pretaxDifference == null ? 'Chưa đủ giá vốn' : money(x.pretaxDifference)}</td></>}<td className={cellClass}>{x.note}</td></tr>)}
    </GridTable><Pager page={page} setPage={setPage} total={sales.data?.totalCount} /></QueryState>}
    <p className="text-sm text-d-on-surface-variant">Sổ hàng theo cái/bộ, ghi bán ngoài sau khi giao thực tế; không phải sàn bán đồ cũ hoặc xác nhận tiền ngân hàng. Hàng chưa bán không tính doanh thu.</p>
    {showCosts && <p className="text-sm text-d-on-surface-variant">Giá vốn gốc giữ nguyên; chênh lệch dùng vốn sau đối soát, chưa gồm thuế thu nhập và chi phí chưa ghi. Thiếu vốn không được coi là 0 để báo lãi.</p>}
    {selected && <ReuseSaleForm item={selected} onClose={() => setSelected(null)} />}
  </section>;
}
function ReuseSaleForm({ item, onClose }) {
  const [form, setForm] = useState({ operationId: crypto.randomUUID(), quantity: '1', unitPrice: '', sellingCost: '', note: '' });
  const save = useDepotMutation('post', `stock/reusable/${item.id}/sales`, onClose);
  const field = (key, value) => setForm({ ...form, [key]: value });
  const previewInput = { quantity: Number(form.quantity), unitPrice: Number(form.unitPrice), sellingCost: Number(form.sellingCost || 0) };
  const validPreview = form.unitPrice !== '' && Number.isSafeInteger(previewInput.quantity) && previewInput.quantity > 0 && previewInput.quantity <= item.availableQuantity &&
    [previewInput.unitPrice, previewInput.sellingCost].every(x => Number.isSafeInteger(x) && x >= 0 && x <= 1000000000000);
  return <Dialog title={`Ghi bán ngoài: ${item.name}`} busy={save.isPending} onClose={onClose}>
    <Form className="space-y-4" onSubmit={e => { e.preventDefault(); save.mutate({ body: { ...form, quantity: Number(form.quantity), unitPrice: Number(form.unitPrice), sellingCost: Number(form.sellingCost || 0) } }); }}>
      <p className="text-sm">Còn {number(item.availableQuantity)} {item.unit}. Thao tác xác nhận đã giao sẽ giảm tồn, không phải tạo yêu cầu hỏi mua.</p>
      <fieldset disabled={save.isPending} className="space-y-4"><label className="block">Lượng đã giao ({item.unit})<Input required type="number" min="1" max={item.availableQuantity} step="1" className={inputClass} value={form.quantity} onChange={e => field('quantity', e.target.value)} /></label>
        <label className="block">Giá bán / {item.unit} (₫)<Input currency required type="number" min="0" max="1000000000000" step="1" className={inputClass} value={form.unitPrice} onChange={e => field('unitPrice', e.target.value)} /></label>
        <BatchDetailSection title="Chi phí bán (tùy chọn)"><label className="block">Chi phí bán và khoản liên quan đã xác định (₫)<Input currency type="number" min="0" max="1000000000000" step="1" className={inputClass} value={form.sellingCost} onChange={e => field('sellingCost', e.target.value)} /></label><p className="rounded-xl bg-d-surface-accent p-3">Chênh lệch dự kiến trước thuế thu nhập: <MoneyPreview path={`reusable/${item.id}/sale-preview`} input={previewInput} valid={validPreview} valueKey="difference" emptyText="Chưa đủ dữ liệu giá vốn hoặc lượng bán" /></p></BatchDetailSection>
        <label className="block">Ghi chú giao nhận / chứng từ<Input required maxLength={1000} className={inputClass} value={form.note} onChange={e => field('note', e.target.value)} /></label>
      </fieldset>

      <MutationError mutation={save} /><div className="flex justify-end gap-3"><button type="button" disabled={save.isPending} className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container" onClick={onClose}>Hủy bỏ</button><button className={buttonClass} disabled={save.isPending}>{save.isPending ? 'Đang ghi…' : 'Xác nhận đã giao và ghi bán'}</button></div>
    </Form>
  </Dialog>;
}
