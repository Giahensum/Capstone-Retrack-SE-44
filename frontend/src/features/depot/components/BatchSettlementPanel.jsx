import { Form, Input, Textarea } from '@/components/forms/ValidatedForm';
import { settlementProblems } from './depotFormRules';
import { useState } from 'react';
import { useDepotMutation, useDepotQuery, money, unitMoney } from '../depotApi';
import { buttonClass, inputClass, MutationError, QueryState, Pager } from './DepotUI';
import BatchDetailSection from './BatchDetailSection';
import { BatchPaymentAccountFields, BatchPaymentAccountSummary, defaultPaymentAccount, paymentAccountProblems } from './BatchPaymentAccount';

const actions = { PAYMENT_ACCOUNT_CHANGED: 'Kho đổi thông tin nhận tiền', PRICE_PROPOSED: 'Nhà máy gửi đề xuất giá', PRICE_ACCEPTED: 'Kho đồng ý giá', PRICE_DISPUTED: 'Kho yêu cầu điều chỉnh', PAYMENT_REPORTED: 'Nhà máy báo đã chuyển tiền', PAYMENT_CONFIRMED: 'Kho xác nhận nhận đủ tiền', QC_ACCEPTED: 'KCS đạt', QC_REJECTED: 'KCS không đạt', QC_RESOLUTION: 'Nhà máy liên hệ thỏa thuận', RETURN_HANDED_OVER: 'Nhà máy bàn giao trả', RETURN_RECEIVED: 'Kho nhận đủ lô trả' };
export default function BatchSettlementPanel({ detail, id }) {
  const { batch, workflow, settlement } = detail;
  const [checked, setChecked] = useState(false), [reason, setReason] = useState(''), [page, setPage] = useState(1);
  const [account, setAccount] = useState(null);
  const accounts = useDepotQuery(`batches/${id}/payment-account`, {}, workflow?.version > 0);
  const decision = useDepotMutation('patch', `batches/${id}/settlement-decision`, () => setChecked(false));
  const history = useDepotQuery(`batches/${id}/workflow-events`, { page }, workflow?.version > 0);
  if (!workflow?.version) return null;
  const pending = batch.status === 'SETTLEMENT_PENDING';
  const paymentAccount = account ?? defaultPaymentAccount(accounts.data);
  const decide = (accept) => decision.mutate({ body: { accept, revision: workflow.revision, amount: settlement.netAmount, reason, paymentAccount: accept ? paymentAccount : null } });
  return <div className="space-y-4">
    {workflow.decisionReason && <p className="rounded-xl bg-d-surface-accent p-3 text-sm whitespace-pre-wrap break-words">Phản hồi của kho: {workflow.decisionReason}</p>}
    {pending && <Form className="rounded-xl bg-d-surface-accent p-4 space-y-3"
      validate={(data, form, submitter) => ({ ...settlementProblems(data, form, submitter), ...(submitter?.value === 'accept' ? paymentAccountProblems(paymentAccount) : {}) })}
      onSubmit={event => { event.preventDefault(); const accept = event.nativeEvent.submitter?.value === 'accept'; if (!decision.isPending && (accept ? checked : reason.trim())) decide(accept); }}>
      <h3 className="font-semibold text-d-primary">Phản hồi đề xuất giá · Phiên bản {workflow.revision}</h3>
      <p className="text-sm">Đối chiếu cân, KCS và số tiền ở trên trước khi đồng ý. Mở chi tiết tiền hàng để xem VAT đã khai.</p>
      <QueryState query={accounts}>{accounts.data && <BatchPaymentAccountFields options={accounts.data} value={paymentAccount} onChange={value => { setAccount(value); setChecked(false); }} />}</QueryState>
      <label className="block text-sm">Lý do / nội dung đề nghị điều chỉnh<Textarea name="reason" maxLength={2000} className={inputClass} value={reason} disabled={decision.isPending} onChange={e => setReason(e.target.value)} /></label>
      <label className="flex gap-2 text-sm"><Input name="confirmation" data-field-label="Xác nhận đối chiếu giá và số tiền" type="checkbox" checked={checked} disabled={decision.isPending} onChange={e => setChecked(e.target.checked)} />{detail.quality?.isAccepted === false ? "Tôi đồng ý bán lô theo hiện trạng KCS không đạt, với khối lượng, đơn giá và số tiền của phiên bản này." : "Tôi đồng ý khối lượng, đơn giá và số tiền của phiên bản này."}</label>
      <div className="flex flex-wrap gap-3">
        <button type="submit" value="accept" className={buttonClass} disabled={decision.isPending || !accounts.isSuccess}>Đồng ý giá và số tiền</button>
        <button type="submit" value="dispute" className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container" disabled={decision.isPending}>Yêu cầu điều chỉnh giá</button>
      </div><MutationError mutation={decision} />
    </Form>}
    {!pending && ['SETTLEMENT_ACCEPTED', 'COMPLETED', 'PAID'].includes(batch.status) && <BatchPaymentAccountSummary query={accounts} id={id} />}
    <BatchDetailSection title={<span role="heading" aria-level="4">Lịch sử xác nhận của hai bên</span>}>
    <QueryState query={history}><ol className="space-y-3">{history.data?.items.map(event => <li key={event.id} className="rounded-xl bg-d-surface-accent p-3 text-sm">
      <p className="font-semibold">{actions[event.action] ?? event.action}{event.revision ? ` · Phiên bản ${event.revision}` : ''}</p>
      {event.netAmount != null && <p>Đơn giá: {unitMoney(event.pricePerKg)}/kg · Tiền cho kho: {money(event.netAmount)}</p>}
      <p className="text-d-on-surface-variant">{new Date(event.createdAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</p>
      {event.note && <p className="whitespace-pre-wrap">{event.note}</p>}
    </li>)}</ol>{!history.data?.totalCount && <p className="text-sm text-d-on-surface-variant">Chưa có xác nhận giá hoặc tiền.</p>}{history.data?.totalCount > 20 && <Pager page={page} setPage={setPage} total={history.data.totalCount} />}</QueryState>
    </BatchDetailSection>
  </div>;
}
