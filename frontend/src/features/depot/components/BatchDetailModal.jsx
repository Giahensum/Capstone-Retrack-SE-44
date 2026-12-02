import { useDepotQuery, useDepotMutation, number, money, batchLabels } from '../depotApi';
import { Dialog, QueryState } from './DepotUI';
import { materialLabel } from '../materialLabels';
import { factoryProofPath, proofExtension } from '../proofDownload';
import { useRef, useState } from 'react';
import BatchProgress from './BatchProgress';
import { batchProgress } from '../batchProgress';
import api from '@/lib/axios';
import { depotError } from '../DepotContext';
import BatchCostPanel from './BatchCostPanel';
import BatchShippingPanel from './BatchShippingPanel';
import DriverEventsPanel from './DriverEventsPanel';
import BatchSettlementPanel from './BatchSettlementPanel';
import BatchReturnPanel from './BatchReturnPanel';
import BatchDetailSection from './BatchDetailSection';
import { paymentMethodLabel } from '@/lib/paymentMethods';
const missing = 'Chưa cập nhật';
const kg = (v) => v == null ? missing : `${number(v)} kg`;
const percent = (v) => v == null ? missing : `${number(v)}%`;
const cash = (v) => v == null ? missing : money(v);
const time = (v) => v ? new Date(v).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) : missing;

function Rows({ title, items }) {
  return <section className="rounded-2xl border border-d-border-subtle bg-white p-4"><h3 className="font-semibold text-d-primary mb-3">{title}</h3><dl className="grid grid-cols-1 sm:grid-cols-2 gap-4">{items.map(([label, value]) => <div key={label}><dt className="text-sm text-d-on-surface-variant">{label}</dt><dd className="mt-1 font-medium break-words">{value ?? missing}</dd></div>)}</dl></section>;
}
function Proof({ title, url }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const path = factoryProofPath(url);
  if (path) return <div className="text-sm"><span>{title}: </span><button type="button" disabled={busy}
    className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container"
    onClick={async () => {
      setBusy(true); setError('');
      try {
        const response = await api.get(path, { responseType: 'blob' });
        const extensions = { 'image/png': 'png', 'image/jpeg': 'jpg', 'application/pdf': 'pdf' };
        const extension = extensions[response.data.type];
        if (!extension || response.data.size > 700 * 1024) throw new Error('Chứng từ có định dạng hoặc dung lượng không hợp lệ.');
        const objectUrl = URL.createObjectURL(response.data);
        const link = document.createElement('a');
        link.href = objectUrl; link.download = `chung-tu.${extension}`; link.click();
        setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
      } catch (e) { setError(e.response?.data?.message || (e.response ? depotError(e) : e.message)); }
      finally { setBusy(false); }
    }}>{busy ? 'Đang tải…' : `Tải ${title.toLocaleLowerCase('vi-VN')}`}</button>
    {error && <p role="alert" className="text-d-error mt-2">{error}</p>}</div>;
  const extension = proofExtension(url);
  if (extension) return <p className="text-sm">{title}: <a className="text-d-primary underline" href={url} download={`chung-tu.${extension}`}>Tải {title.toLocaleLowerCase('vi-VN')}</a></p>;
  let safe = false;
  try { safe = ['https:', 'http:'].includes(new URL(url).protocol); } catch { /* Không mở URL chứng từ không hợp lệ. */ }
  return <p className="text-sm">{title}: {safe ? <a className="text-d-primary underline" href={url} target="_blank" rel="noopener noreferrer">Mở chứng từ</a> : missing}</p>;
}
export default function BatchDetailModal({ id, onClose }) {
  const query = useDepotQuery(`batches/${id}`, {}, true, 5000);
  const confirmPayment = useDepotMutation('patch', `batches/${id}/confirm-payment`);
  const [confirming, setConfirming] = useState(false);
  const d = query.data, b = d?.batch, q = d?.quality, s = d?.settlement;
  const content = useRef(null);
  const progress = batchProgress(d);
  const showPanel = target => {
    const panel = content.current?.querySelector('[data-batch-panel="' + target + '"]');
    if (!panel) return;
    if (panel.tagName === 'DETAILS') panel.open = true;
    panel.scrollIntoView({ behavior: 'smooth', block: 'start' });
    panel.querySelector('summary, button, input')?.focus({ preventScroll: true });
  };
  const transportLabels = { EXTERNAL_WAITING: 'Chờ đặt xe vận chuyển', PENDING: 'Chờ phân công', ASSIGNED: 'Đã phân công', ACCEPTED: 'Tài xế đã nhận chuyến', PICKED_UP: 'Đã lấy hàng', IN_TRANSIT: 'Đang vận chuyển', ON_THE_WAY: 'Đang vận chuyển', DELIVERED: 'Đã giao' };
  return <Dialog title={`Chi tiết lô ${b?.code ?? b?.id?.slice(0, 8) ?? ''}`} onClose={onClose} wide><QueryState query={query}>{d && <div ref={content} className="space-y-4">
    <BatchProgress progress={progress} statusLabel={batchLabels[b.status] ?? b.status} onAction={showPanel} />
    {b.status === 'REJECTED' && <p role="status" className="rounded-xl border border-d-error p-3 text-d-error">Lô bị từ chối — cần kiểm tra lý do và hướng xử lý. Trạng thái này không xác nhận hàng đã quay về kho.</p>}
    <dl className="grid sm:grid-cols-2 gap-3 px-1 text-sm"><div><dt className="text-d-on-surface-variant">Vật liệu và lượng khai báo</dt><dd className="font-semibold">{materialLabel(b.materialType)} · {kg(b.weightKg)}</dd></div><div><dt className="text-d-on-surface-variant">Nhà máy</dt><dd className="font-semibold break-words">{b.factoryName ?? 'Đăng công khai'}</dd></div></dl>

    {q && <BatchDetailSection key={`quality-${id}-${progress.index}`} title="Cân và kiểm tra chất lượng (KCS)" initiallyOpen={[2, 3].includes(progress.index) || progress.stopped}>
      <dl className="grid grid-cols-2 gap-3 text-sm"><div><dt className="text-d-on-surface-variant">Khối lượng thực cân</dt><dd className="font-semibold">{kg(q.actualWeightKg)}</dd></div><div><dt className="text-d-on-surface-variant">Kết quả KCS</dt><dd className="font-semibold">{q.isAccepted == null ? 'Chưa chốt' : q.isAccepted ? 'Chấp nhận' : 'Không đạt'}</dd></div></dl>
      {d.rejectionReason && <p className="text-sm text-d-error whitespace-pre-wrap break-words">Lý do: {d.rejectionReason}</p>}

    </BatchDetailSection>}
    {s && <section className="rounded-2xl border border-d-border-subtle bg-white p-4 space-y-3">
      <h3 className="font-semibold text-d-primary">{d.workflow?.version && b.status !== 'PAID' ? 'Đề xuất giá và số tiền' : 'Quyết toán do nhà máy ghi nhận'}</h3>
      <dl className="grid sm:grid-cols-2 gap-3"><div><dt className="text-sm text-d-on-surface-variant">Đơn giá thỏa thuận / kg</dt><dd className="font-semibold">{cash(s.pricePerKg)}</dd></div><div><dt className="text-sm text-d-on-surface-variant">Tiền nhà máy trả cho kho</dt><dd className="text-lg font-bold text-d-primary">{cash(s.netAmount)}</dd></div></dl>
      <p className="text-xs text-d-on-surface-variant">Số tiền theo quyết toán, gồm VAT đã khai. {b.status === 'PAID' ? 'Kho đã xác nhận nhận tiền.' : 'Chưa xác nhận kho đã nhận tiền.'}</p>

    </section>}
    <div data-batch-panel="return"><BatchReturnPanel key={id} detail={d} id={id} handoverProof={<Proof title="Biên bản bàn giao trả" url={d.return?.handoverProofUrl}/>} /></div>
    {d.workflow?.version > 0 && (s || ['SETTLEMENT_PENDING', 'SETTLEMENT_ACCEPTED', 'SETTLEMENT_DISPUTED', 'COMPLETED', 'PAID'].includes(b.status)) && <BatchDetailSection key={`settlement-${id}-${progress.index}`} panelId="settlement" title="Phản hồi giá và lịch sử xác nhận" initiallyOpen={b.status === 'SETTLEMENT_PENDING'}><BatchSettlementPanel key={`${id}-${d.workflow?.revision ?? 0}`} detail={d} id={id} /></BatchDetailSection>}
    {b.status === 'COMPLETED' && (s?.paymentProofUrl || ['CASH', 'OTHER'].includes(s?.paymentMethod)) && <section data-batch-panel="payment" className="rounded-2xl border border-d-border-subtle bg-white p-4 space-y-3">
      <h3 className="font-semibold text-d-primary">Xác nhận tiền thực nhận</h3>
      <p className="text-sm text-d-on-surface-variant">Hình thức {paymentMethodLabel(s.paymentMethod)}. Đối chiếu đã nhận đủ {cash(s.netAmount)} và căn cứ {s.paymentReference} trước khi xác nhận.</p>
      <label className="flex items-start gap-2 text-sm"><input type="checkbox" checked={confirming} onChange={(e) => setConfirming(e.target.checked)} />Tôi đã kiểm tra và nhận đủ số tiền trên.</label>
      <button type="button" disabled={!confirming || confirmPayment.isPending} className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm bg-d-primary text-white hover:bg-[#385500]"
        onClick={() => confirmPayment.mutate({ body: { amount: s.netAmount, paymentReference: s.paymentReference } })}>
        {confirmPayment.isPending ? 'Đang xác nhận…' : 'Xác nhận đã nhận tiền'}
      </button>
      {confirmPayment.isError && <p role="alert" className="text-d-error text-sm">{depotError(confirmPayment.error)}</p>}
      {confirmPayment.isSuccess && <p role="status" className="text-d-primary text-sm">Đã xác nhận nhận tiền.</p>}
    </section>}
    {(q?.invoiceFileUrl || s?.paymentProofUrl) && <BatchDetailSection title="Chứng từ giao dịch">{q?.invoiceFileUrl && <Proof title="Hóa đơn nhà máy" url={q.invoiceFileUrl}/ >}{s?.paymentProofUrl && <Proof title="Chứng từ thanh toán" url={s.paymentProofUrl}/>}</BatchDetailSection>}
    <BatchDetailSection title="Thông tin gốc và ảnh vật liệu">
      <dl className="grid gap-3 text-sm"><div><dt className="text-d-on-surface-variant">Ngày tạo (giờ Việt Nam)</dt><dd>{time(b.createdAt)}</dd></div>{b.description && <div><dt className="text-d-on-surface-variant">Ghi chú kho</dt><dd className="whitespace-pre-wrap break-words">{b.description}</dd></div>}</dl>
      {b.imageUrls?.length ? <div className="grid grid-cols-2 sm:grid-cols-3 gap-3">{b.imageUrls.filter((url) => { try { return new URL(url).protocol === 'https:'; } catch { return false; } }).map((url, index) =>
        <a key={url} href={url} target="_blank" rel="noopener noreferrer"><img src={url} alt={`Ảnh vật liệu ${index + 1}`} className="h-32 w-full rounded-xl object-cover" /></a>)}</div>
        : <p className="text-sm text-d-on-surface-variant">Lô này chưa có ảnh vật liệu.</p>}</BatchDetailSection>
    {q && <BatchDetailSection title="Chi tiết phiếu cân và chỉ tiêu KCS">
        <Rows title="Chỉ tiêu nhà máy ghi nhận" items={[["Khối lượng tổng", kg(q.grossWeightKg)], ["Khối lượng bì", kg(q.tareWeightKg)], ["Độ lệch", percent(q.differencePercentage)], ["Phân hạng", q.grade === 'PENDING' ? 'Chờ kiểm tra' : q.grade], ["Độ tinh khiết", percent(q.purityPercent)], ["Độ ẩm", percent(q.moisturePercent)], ["Tạp chất", percent(q.contaminationPercent)], ["Biên bản cân", q.ticketNumber], ["Ngày chốt KCS", time(d.decidedAt)], ["Hướng xử lý", ({ RETURN: 'Trả toàn bộ lô', RENEGOTIATE: 'Thương lượng mua theo hiện trạng' })[q.resolution] ?? q.resolution], ["Ghi chú nhà máy", q.note?.replace(/^(RENEGOTIATE|RETURN):\s*/, '')]].filter(([, value]) => value != null && value !== missing)}/>
        {q.ticketImageUrl && <Proof title="Phiếu cân" url={q.ticketImageUrl}/>}
      </BatchDetailSection>}
    {s && <BatchDetailSection title="Chi tiết tiền hàng, VAT và thanh toán"><Rows title="Căn cứ quyết toán" items={[
      ["Cơ sở đơn giá", s?.priceIncludesVat == null ? missing : s.priceIncludesVat ? 'Đã gồm VAT' : 'Chưa gồm VAT'],
      ["Tiền hàng trước VAT", cash(s?.grossAmount)],
      ["Cách khai VAT", ({ NOT_APPLICABLE: 'Không áp dụng VAT', ZERO_RATE: 'VAT 0%', TAXABLE: 'Có VAT theo hóa đơn' })[s?.vatTreatment] ?? missing],
      ["Thuế suất VAT", percent(s?.vatPercentage)], ["Tiền VAT theo hóa đơn", cash(s?.vatAmount)],
      ["Tổng tiền theo hóa đơn", cash(s?.invoiceTotalAmount)],
      ["Tiền thanh toán theo quyết toán, gồm VAT đã khai", cash(s?.netAmount)],
      ["Hình thức thanh toán", paymentMethodLabel(s?.paymentMethod)], ["Tham chiếu thanh toán", s?.paymentReference], [d.workflow?.version && b.status !== 'PAID' ? "Ngày đề xuất giá" : "Ngày quyết toán", time(s?.settledAt)], ["Vựa xác nhận nhận tiền", time(s?.paymentConfirmedAt)], ["Số hóa đơn", q?.invoiceNumber]]}/></BatchDetailSection>}
    <BatchDetailSection key={`transport-${id}-${progress.index}`} panelId="transport" title="Vận chuyển và giao nhận" initiallyOpen={['TRANSPORT_READY', 'ACCEPTED', 'READY_FOR_PICKUP', 'IN_PROGRESS', 'IN_TRANSIT'].includes(b.status)}>
      <Rows title="Tiến độ giao hàng" items={[["Vận chuyển", transportLabels[d.transportStatus] ?? d.transportStatus], ["Tài xế", d.driverName], ["Nhà máy nhận hàng", time(d.receivedAt)]]}/>
      <BatchShippingPanel key={`shipping-${id}`} batch={b} />
    </BatchDetailSection>
    <BatchDetailSection title="Giá vốn và chi phí của kho (tùy chọn)"><BatchCostPanel id={id} quantity={b.weightKg} /></BatchDetailSection>
    <BatchDetailSection title="Nhật ký vận chuyển và sự cố"><DriverEventsPanel id={id} /></BatchDetailSection>
  </div>}</QueryState></Dialog>;
}
