import { useState } from 'react';
import { Form, Input } from '@/components/forms/ValidatedForm';
import { useDepotMutation, money } from '../depotApi';
import { buttonClass, inputClass, MutationError } from './DepotUI';

export default function BatchFreightCost({ id, freight, disabled }) {
  const [amount, setAmount] = useState(''), [checked, setChecked] = useState(false);
  const save = useDepotMutation('post', `stock/batches/${id}/expenses`);
  if (!freight) return null;
  const external = freight.method === 'EXTERNAL';
  return <section className="rounded-xl border border-d-border-subtle bg-d-surface-accent p-4 space-y-3">
    <h4 className="font-semibold">Chi phí vận chuyển lên nhà máy</h4>
    <dl className="grid sm:grid-cols-2 gap-3 text-sm"><div><dt>Cước dự kiến</dt><dd className="font-semibold">{freight.estimatedCost == null ? 'Chưa có báo giá' : money(freight.estimatedCost)}</dd></div><div><dt>Cước đã tính vào chi phí bán</dt><dd className="font-semibold">{freight.isPending ? 'Chưa xác nhận' : external || freight.internalConfirmed ? money(freight.recordedCost) : 'Chưa xác nhận'}</dd></div></dl>
    {external ? <p className="text-sm">{freight.isPending ? 'Vận đơn chưa giao xong. Cước dự kiến chưa ghi thành chi phí; chênh lệch đang chờ đủ chi phí vận chuyển.' : 'Đã cộng cước từ vận đơn giao thành công vào chi phí giao/bán và báo cáo. Không nhập lại khoản này ở chi phí khác.'} Vận đơn hủy/không thành công không tự tính cước; nếu thực tế có phí hủy, ghi khoản riêng có căn cứ.</p>
      : freight.internalConfirmed ? <p className="text-sm">Đã ghi chi phí xe kho một lần. Không nhập lại xăng xe, công giao đã nằm trong khoản này.</p>
        : disabled ? <p className="text-sm">Lô chưa bắt đầu vận chuyển hoặc đã hủy. Chỉ xem cước dự kiến; xác nhận chi phí thực tế sau khi chuyến bắt đầu.</p>
        : <Form className="space-y-3" onSubmit={e => { e.preventDefault(); if (checked) save.mutate({ body: { operationId: crypto.randomUUID(), source: 'INTERNAL_SHIPPING', description: 'Chi phí vận chuyển xe kho', amount: Number(amount) } }); }}>
          <p className="text-sm">Báo giá xe kho chỉ là ước tính. Xác nhận tổng chi phí chuyến thực tế gồm xăng xe, công giao và khoản trực tiếp khác; nhập 0 nếu không phát sinh. Không nhập lại chi phí đã ghi ở khoản khác.</p>
          <label className="block text-sm">Chi phí xe kho thực tế (₫)<Input currency required type="number" min="0" max="1000000000000" step="1" className={inputClass} disabled={save.isPending} value={amount} onChange={e => setAmount(e.target.value)} /></label>
          {freight.estimatedCost != null && <button type="button" disabled={save.isPending} className="min-h-11 text-sm font-semibold text-d-primary underline" onClick={() => { setAmount(String(freight.estimatedCost)); setChecked(false); }}>Điền theo cước dự kiến</button>}
          <label className="flex gap-2 text-sm"><Input type="checkbox" checked={checked} disabled={save.isPending} onChange={e => setChecked(e.target.checked)} />Tôi đã đối chiếu và xác nhận chi phí xe kho.</label>
          <button className={buttonClass} disabled={!checked || save.isPending}>{save.isPending ? 'Đang ghi…' : 'Ghi chi phí xe kho'}</button><MutationError mutation={save} />
        </Form>}
  </section>;
}
