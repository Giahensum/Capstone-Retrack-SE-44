import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useDepotQuery, money, number, amount as exactAmount } from '../depotApi';
import { GridTable, QueryState, Pager, cellClass, inputClass } from './DepotUI';
import BatchDetailModal from './BatchDetailModal';

const amount = value => value == null ? 'Chưa đủ dữ liệu' : money(value);
export default function CostTransactions({ period }) {
  const [page, setPage] = useState(1), [search, setSearch] = useState(''), [status, setStatus] = useState('');
  const [batchId, setBatchId] = useState(null);
  const query = useDepotQuery('reports/costs/transactions', { ...period, page, search, status });
  return <section className="space-y-4" aria-labelledby="cost-transactions-title">
    <div><h2 id="cost-transactions-title" className="text-xl font-semibold">Chi tiết từng giao dịch bán</h2><p className="mt-1 text-sm text-d-on-surface-variant">Chỉ giao dịch đủ điều kiện ghi nhận. Lô đang giao hoặc chờ xác nhận tiền chưa nằm trong tổng này.</p></div>
    <div className="grid sm:grid-cols-2 gap-3 rounded-2xl bg-white border border-d-border-subtle p-4">
      <label className="text-sm">Tìm mã lô / tên đồ cũ<input type="search" maxLength={255} className={inputClass} value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} /></label>
      <label className="text-sm">Dữ liệu giá vốn<select className={inputClass} value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="">Tất cả</option><option value="COMPLETE">Đủ dữ liệu</option><option value="INCOMPLETE">Thiếu dữ liệu / cần đối soát</option></select></label>
    </div>
    <p className="text-xs text-d-on-surface-variant">Bộ lọc trên chỉ áp dụng bảng giao dịch; các thẻ tổng hợp vẫn tính theo khoảng ngày đã chọn.</p>
    <QueryState query={query}>
      <GridTable headers={['Giao dịch', 'Lượng bán', 'Tiền hàng chưa VAT', 'Giá vốn phần bán', 'Chi phí bán', 'Chênh lệch', 'Đối chiếu']} empty={query.isSuccess && !query.data?.items.length}>
        {query.data?.items.map(x => <tr key={`${x.channel}-${x.id}`}>
          <td className={cellClass}><p className="font-semibold">{x.label}</p><p className="text-xs text-d-on-surface-variant">{x.channel === 'FACTORY' ? 'Lô nhà máy' : 'Đồ cũ bán ngoài'} · {new Date(x.date).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</p></td>
          <td className={cellClass + ' whitespace-nowrap'}>{number(x.quantity)} {x.unit}</td>
          {[exactAmount(x, 'netRevenue'), exactAmount(x, 'costOfGoods'), exactAmount(x, 'sellingCosts')].map((value, i) => <td key={i} className={cellClass + ' whitespace-nowrap'}>{amount(value)}</td>)}
          <td className={cellClass}><p className={`font-semibold ${x.pretaxDifference < 0 ? 'text-d-error' : 'text-d-primary'}`}>{amount(exactAmount(x, 'pretaxDifference'))}</p>{x.pretaxDifference != null && <p className="text-xs">{x.pretaxDifference < 0 ? 'Âm' : x.pretaxDifference > 0 ? 'Dương' : 'Hòa vốn'} theo chi phí đã ghi</p>}{x.pretaxDifference == null && <p className="text-xs">{[x.costOfGoods == null && 'Thiếu giá vốn', x.netRevenue == null && 'Thiếu tiền quyết toán', x.needsReconciliation && 'Chi phí cần đối soát'].filter(Boolean).join(' · ')}</p>}</td>
          <td className={cellClass}>{x.batchId ? <button type="button" className="min-h-11 font-semibold text-d-primary underline" onClick={() => setBatchId(x.batchId)}>Xem lô</button> : <Link className="inline-flex min-h-11 items-center font-semibold text-d-primary underline" to={`/depot/inventory?tab=history&receiptId=${x.receiptId}`}>Phiếu nguồn</Link>}</td>
        </tr>)}
      </GridTable>
      <Pager page={page} setPage={setPage} total={query.data?.totalCount} />
    </QueryState>
    {batchId && <BatchDetailModal id={batchId} onClose={() => setBatchId(null)} />}
  </section>;
}
