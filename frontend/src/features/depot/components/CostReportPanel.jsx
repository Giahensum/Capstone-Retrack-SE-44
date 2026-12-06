import { Link } from 'react-router-dom';
import { useDepotQuery, money, number, amount as exactAmount } from '../depotApi';
import { Cards, QueryState, GridTable, cellClass } from './DepotUI';
import CostTransactions from './CostTransactions';
import BatchDetailSection from './BatchDetailSection';

const amount = value => value == null ? 'Chưa đủ dữ liệu' : money(value);
export default function CostReportPanel({ period }) {
  const query = useDepotQuery('reports/costs', period);
  const d = query.data;
  return <QueryState query={query}>{d && <div className="space-y-5">
    <Cards items={[
      { label: 'Tiền hàng, chưa VAT', value: amount(exactAmount(d, 'netRevenue')), icon: 'payments', description: 'Tiền theo quyết toán trừ VAT đầu ra đã khai, cộng tiền bán đồ cũ ghi ngoài hệ thống.' },
      { label: 'Giá vốn đã xác định', value: money(exactAmount(d, 'knownCostOfGoods')), icon: 'inventory_2', description: d.incompleteCount ? 'Mới là phần xác định được; còn giao dịch thiếu nguồn vốn hoặc quyết toán.' : 'Nguồn FIFO của lô xuất và phần giá vốn đồ cũ đã bán.' },
      { label: 'Chi phí bán đã ghi', value: money(exactAmount(d, 'sellingCosts')), icon: 'receipt_long', description: 'Chi phí giao/bán gắn với giao dịch, gồm cả khoản bổ sung sau kỳ.' },
      { label: d.incompleteCount ? 'Chênh lệch đã xác định' : 'Chênh lệch tiền hàng', value: amount(exactAmount(d, 'determinedDifference') ?? exactAmount(d, 'pretaxDifference')), icon: 'analytics', description: d.incompleteCount ? `Chỉ ${number(d.transactionCount - d.incompleteCount)} giao dịch đủ dữ liệu; còn ${number(d.incompleteCount)} chưa chốt.` : 'Tiền hàng, chưa VAT − giá vốn − chi phí bán. Chưa tính thuế thu nhập.' }
    ]} />
    <p className="rounded-xl bg-d-surface-accent p-4 text-sm"><strong>Chênh lệch = tiền hàng chưa VAT − giá vốn phần đã bán − chi phí giao/bán.</strong> Chưa gồm lương, tiền gói dịch vụ, thuế thu nhập và chi phí chung chưa nhập.</p>
    <section className="rounded-2xl border border-d-border-subtle bg-white p-4 sm:p-6 space-y-4" aria-labelledby="cost-report-title">
      <h2 id="cost-report-title" className="text-xl font-semibold">Tình trạng dữ liệu báo cáo</h2>
      <p className="text-sm">{number(d.transactionCount)} giao dịch trong kỳ · {number(d.incompleteCount)} giao dịch thiếu dữ liệu hoặc cần đối soát chi phí.</p>
      {d.incompleteCount > 0 && <p role="status" className="rounded-xl border border-d-border-subtle bg-d-surface-accent p-3 text-sm">Chênh lệch đã xác định chỉ gồm giao dịch đủ vốn, tiền quyết toán và chi phí. Còn {number(d.incompleteCount)} giao dịch chưa chốt; tổng toàn kỳ chưa xác định. Lọc “Thiếu dữ liệu / cần đối soát” bên dưới để kiểm tra.</p>}
      {!d.transactionCount && <p role="status">Chưa có lô Factory đã quyết toán hoặc đồ cũ đã ghi bán trong kỳ.</p>}
    </section>
    <CostTransactions period={period} />
    <BatchDetailSection title="Tổng hợp theo kênh bán và cách tính">
      <p className="rounded-xl bg-d-surface-accent p-3 text-sm">Tiền thanh toán theo quyết toán {amount(exactAmount(d, 'settlementAmount'))} · VAT đầu ra đã khai {amount(exactAmount(d, 'outputVat'))}. Chênh lệch tiền hàng bên dưới đã loại khoản VAT này. Giá vốn vẫn theo số chi phí kho đã ghi.</p>
      <GridTable headers={['Kênh bán', 'Giao dịch', 'Tiền hàng', 'Giá vốn đã xác định', 'Chi phí bán', 'Chênh lệch tiền hàng']}>
        {d.channels.map(x => <tr key={x.channel}>
          <td className={cellClass}>{x.channel === 'FACTORY' ? 'Lô xuất nhà máy' : 'Đồ tái sử dụng bán ngoài'}</td>
          <td className={cellClass}><p>{number(x.transactionCount)}</p>{x.incompleteCount > 0 && <p className="text-xs text-d-on-surface-variant mt-1">{number(x.incompleteCount)} chưa đủ dữ liệu</p>}</td>
          <td className={cellClass}><p className="font-semibold">Doanh thu thuần, chưa VAT {amount(exactAmount(x, 'netRevenue'))}</p><p className="text-xs text-d-on-surface-variant mt-1">Tiền hàng {amount(exactAmount(x, 'grossRevenue'))}</p><p className="text-xs text-d-on-surface-variant mt-1">VAT {amount(exactAmount(x, 'outputVat'))}</p><p className="text-xs text-d-on-surface-variant mt-1">Thanh toán theo quyết toán {amount(exactAmount(x, 'settlementAmount'))}</p></td>
          {[exactAmount(x, 'knownCostOfGoods'), exactAmount(x, 'sellingCosts')].map((value, i) => <td key={i} className={cellClass}>{amount(value)}</td>)}
          <td className={cellClass}><p className="font-semibold">{amount(exactAmount(x, 'determinedDifference') ?? exactAmount(x, 'pretaxDifference'))}</p>{x.incompleteCount > 0 && <p className="mt-1 text-xs text-d-on-surface-variant">Phần đã xác định · {number(x.transactionCount - x.incompleteCount)} giao dịch đủ dữ liệu.<br />Còn {number(x.incompleteCount)} chưa chốt; tổng kênh chưa xác định.</p>}</td>
        </tr>)}
      </GridTable>
      <p className="text-sm text-d-on-surface-variant leading-relaxed">{d.note}</p>
      <p className="text-sm text-d-on-surface-variant">Giá mua cả lô nhập chưa bán hết nằm trong tồn kho, không trừ toàn bộ vào kỳ bán một phần. Chênh lệch cân thực tế với nguồn xuất chưa được tự coi là hàng trả. Số liệu ở tab dòng tiền và tab này dùng thời điểm/cơ sở khác nhau nên không dùng phép trừ hai thẻ dòng tiền để tính lợi nhuận.</p>
      <div className="flex flex-wrap gap-4 text-sm font-semibold text-d-primary"><Link to="/depot/batches" className="underline underline-offset-4">Xem nguồn vốn / chi phí từng lô</Link><Link to="/depot/inventory?tab=reusable" className="underline underline-offset-4">Xem đồ tái sử dụng và lịch sử bán</Link></div>
      <p className="rounded-xl bg-d-surface-accent p-3 text-sm">Tiền mua đã chốt + chi phí đưa hàng về được phân bổ vào vốn hàng nhập. Khi bán, chỉ lấy vốn phần xuất theo FIFO; phần chưa bán vẫn ở tồn kho. Với lô nhiều hạng mục, vốn giữ riêng theo từng hạng mục, chi phí chung phân bổ theo tiền mua.</p>
    </BatchDetailSection>
  </div>}</QueryState>;
}
