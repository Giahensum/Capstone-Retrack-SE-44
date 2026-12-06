import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';
import { useQuery } from '@tanstack/react-query';
import { X, AlertTriangle, ImageIcon, Info } from 'lucide-react';
import { apiErrorMessage } from '../api';
import { Badge, Notice, DetailList, DataTable, Th, Td, EmptyState, ErrorState, LoadingState } from '../components/AdminUI';
import { ordersApi } from './ordersApi';
import { PARTY, PAYMENT_METHOD, STAGE, statusInfo, shortCode, money, weight, dateTime, dateOnly } from './orderLabels';
import { materialLabel } from '@/features/depot/materialLabels';

const quantity = (value) => Number(value ?? 0).toLocaleString('vi-VN');
const recorded = (payment) => (payment ? `${money(payment.amount)} lúc ${dateTime(payment.recordedAt)}` : 'Chưa ghi sổ');
const paymentRows = (d) => [
  { label: 'Hình thức thanh toán', value: PAYMENT_METHOD[d.paymentMethod] ?? d.paymentMethod ?? '—' },
  { label: 'Mã tham chiếu', value: d.paymentReference || '—' },
  { label: 'Chứng từ thanh toán', value: d.hasPaymentProof ? 'Đã tải lên' : 'Chưa có' },
  { label: 'Khoản đã trả (sổ giao dịch)', value: recorded(d.recordedPayment) },
];

const VIEW = {
  pickups: (d) => ({
    title: `Đơn thu gom ${shortCode(d.summary.id)}`,
    facts: [
      { label: 'Địa chỉ thu gom', value: d.address },
      { label: 'Ngày hẹn', value: dateOnly(d.summary.collectionDate) },
      { label: 'Tiền hàng', value: money(d.summary.grossAmount) },
      { label: 'Nhập kho lúc', value: dateTime(d.stockReceivedAt) },
      ...paymentRows(d),
      ...(d.description ? [{ label: 'Mô tả', value: d.description }] : []),
      ...(d.dispatchReviewReason ? [{ label: 'Lý do chờ chủ kho', value: d.dispatchReviewReason }] : []),
    ],
    sections: d.items.length > 0 && (
      <Section title="Kết quả cân">
        <DataTable minWidth={420} head={<><Th>Vật liệu</Th><Th className="text-right">Khối lượng</Th><Th className="text-right">Đơn giá</Th><Th className="text-right">Thành tiền</Th></>}>
          {d.items.map((i, index) => <tr key={index}><Td>{materialLabel(i.materialType)}</Td><Td className="text-right">{weight(i.weightKg)}</Td><Td className="text-right">{money(i.pricePerKg)}</Td><Td className="text-right font-semibold">{money(i.subTotal)}</Td></tr>)}
        </DataTable>
      </Section>
    ),
  }),
  batches: (d) => ({
    title: `Lô ${d.summary.code ?? shortCode(d.summary.id)}`,
    facts: [
      { label: 'Vật liệu', value: materialLabel(d.summary.materialType) },
      { label: 'Khối lượng khai báo', value: weight(d.summary.declaredWeightKg) },
      { label: 'Khối lượng thực tế', value: weight(d.summary.actualWeightKg) },
      { label: 'Đơn giá đề xuất', value: money(d.agreedPricePerKg) },
      { label: 'Tiền hàng', value: money(d.summary.grossAmount) },
      { label: 'Tổng theo hóa đơn', value: money(d.invoiceTotalAmount) },
      { label: 'Nhà máy nhận hàng', value: dateTime(d.factoryReceivedAt) },
      { label: 'Vựa nhận tiền', value: dateTime(d.depotPaymentConfirmedAt) },
      { label: 'Vận chuyển', value: d.transportStatus ? statusInfo('transport', d.transportStatus).label : 'Chưa có chuyến' },
      ...paymentRows(d),
      ...(d.rejectionReason ? [{ label: 'Lý do từ chối', value: d.rejectionReason }] : []),
      ...(d.settlementDecisionReason ? [{ label: 'Phản hồi giá của vựa', value: d.settlementDecisionReason }] : []),
    ],
    sections: d.quality && d.quality.grade !== 'PENDING' && (
      <Section title="Kiểm định chất lượng">
        <DetailList rows={[
          { label: 'Kết luận', value: d.quality.isAccepted ? 'Đạt' : 'Không đạt' },
          { label: 'Hạng', value: d.quality.grade },
          { label: 'Khối lượng cân', value: weight(d.quality.actualWeightKg) },
          { label: 'Độ tinh khiết', value: d.quality.purityPercent == null ? '—' : `${d.quality.purityPercent}%` },
          ...(d.quality.note ? [{ label: 'Ghi chú', value: d.quality.note }] : []),
        ]} />
      </Section>
    ),
  }),
  transport: (d) => ({
    title: `Chuyến của lô ${d.summary.batchCode ?? shortCode(d.summary.batchId)}`,
    facts: [
      { label: 'Vật liệu', value: materialLabel(d.summary.materialType) },
      { label: 'Khối lượng khai báo', value: weight(d.summary.declaredWeightKg) },
      { label: 'Trạng thái lô', value: statusInfo('batches', d.summary.batchStatus).label },
      { label: 'Hình thức', value: d.summary.shippingMethod === 'EXTERNAL' ? 'Xe thuê ngoài' : 'Tài xế của kho' },
      { label: 'Ảnh lấy hàng', value: d.hasPickupPhoto ? 'Đã có' : 'Chưa có' },
      { label: 'Ảnh giao hàng', value: d.hasDeliveryPhoto ? 'Đã có' : 'Chưa có' },
      { label: 'Nhà máy nhận hàng', value: dateTime(d.factoryReceivedAt) },
    ],
    sections: d.carrier && (
      <Section title="Vận đơn thuê ngoài">
        <DetailList rows={[
          { label: 'Nhà vận chuyển', value: d.carrier.provider },
          { label: 'Trạng thái', value: d.carrier.status },
          { label: 'Mã vận đơn', value: d.carrier.providerOrderId ?? '—' },
          { label: 'Cước', value: money(d.carrier.amount) },
          ...(d.carrier.lastError ? [{ label: 'Lỗi gần nhất', value: d.carrier.lastError }] : []),
        ]} />
      </Section>
    ),
  }),
  liquidations: (d) => ({
    title: d.summary.title,
    facts: [
      { label: 'Khu vực', value: d.summary.publicArea },
      { label: 'Lượt trả giá', value: d.summary.bidCount },
      { label: 'Mở trả giá', value: dateTime(d.summary.biddingStart) },
      { label: 'Đóng trả giá', value: dateTime(d.summary.biddingEnd) },
      { label: 'Hạn thu gom', value: dateTime(d.summary.collectionDeadline) },
      { label: 'Giá trị thỏa thuận', value: money(d.summary.agreementAmount) },
      ...(d.cancelReason ? [{ label: 'Lý do hủy', value: d.cancelReason }] : []),
    ],
    sections: (
      <>
        <Section title="Hạng mục">
          <DataTable minWidth={440} head={<><Th>Hạng mục</Th><Th className="text-right">Số lượng</Th><Th className="text-right">Giá cao nhất</Th><Th className="text-right">Lượt</Th></>}>
            {d.items.map((i) => <tr key={i.id}><Td>{i.name}</Td><Td className="text-right">{quantity(i.quantity)} {i.unit}</Td><Td className="text-right">{money(i.highestUnitPrice)}</Td><Td className="text-right">{i.bidCount}</Td></tr>)}
          </DataTable>
        </Section>
        <Section title="Thỏa thuận với kho thắng">
          {d.agreements.length === 0 ? <p className="text-sm text-d-on-surface-variant">Chưa có thỏa thuận.</p> : d.agreements.map((a) => (
            <div key={a.id} className="rounded-xl border border-d-border-subtle p-3 text-sm">
              <div className="flex flex-wrap items-center justify-between gap-2"><strong className="break-words">{a.depotName}</strong><Badge tone={a.stage === 'DISPUTED' ? 'red' : a.stage === 'COMPLETED' ? 'primary' : 'amber'}>{STAGE[a.stage] ?? a.stage}</Badge></div>
              <p className="mt-1 text-d-on-surface-variant">{a.buyerName} · {money(a.amount)} · lập {dateTime(a.createdAt)}</p>
            </div>
          ))}
        </Section>
      </>
    ),
  }),
};

function Section({ title, children }) {
  return <section className="space-y-2.5"><h3 className="text-xs font-bold uppercase tracking-wider text-d-on-surface-variant">{title}</h3>{children}</section>;
}

function Timeline({ entries }) {
  if (!entries?.length) return <EmptyState title="Chưa có sự kiện" />;
  return (
    <ol className="space-y-4 border-l-2 border-d-border-subtle pl-4">
      {entries.map((e, index) => (
        <li key={`${e.code}-${e.at}-${index}`} className="relative min-w-0 text-sm">
          <span aria-hidden="true" className="absolute -left-[23px] top-1.5 size-3 rounded-full border-2 border-white bg-d-primary" />
          <p className="break-words font-semibold">{e.label}</p>
          <p className="text-xs text-d-on-surface-variant">{dateTime(e.at)}{e.actorName ? ` · ${e.actorName}` : ''}</p>
          {e.note && <p className="mt-1 whitespace-pre-wrap break-words text-d-on-surface-variant">{e.note}</p>}
          {e.hasImage && <p className="mt-1 inline-flex items-center gap-1 text-xs text-d-on-surface-variant"><ImageIcon size={13} aria-hidden="true" />Có ảnh chứng từ</p>}
        </li>
      ))}
    </ol>
  );
}

/** Ngăn chi tiết bên phải; chỉ đọc. Dùng dialog gốc để giữ tiêu điểm bàn phím và đóng bằng Escape. */
export default function OrderDrawer({ kind, id, onClose }) {
  const ref = useRef(null);
  useEffect(() => {
    const dialog = ref.current;
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    dialog.showModal();
    return () => { dialog.close(); document.body.style.overflow = overflow; };
  }, []);
  const query = useQuery({ queryKey: ['admin', 'orders', kind, 'detail', id], queryFn: () => ordersApi.detail(kind, id) });
  const detail = query.data;
  const view = detail && VIEW[kind](detail);
  const status = detail && statusInfo(kind, detail.summary.status);

  return createPortal(
    <dialog ref={ref} aria-label="Chi tiết giao dịch" onCancel={(e) => { e.preventDefault(); onClose(); }}
      onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}
      className="fixed inset-0 m-0 ml-auto h-dvh max-h-none w-full max-w-none overflow-hidden border-0 bg-transparent p-0 text-d-on-surface outline-none backdrop:bg-slate-900/50 sm:max-w-xl">
      <div className="flex h-full flex-col bg-d-surface font-d-body-md shadow-2xl">
        <header className="flex shrink-0 items-start gap-3 border-b border-d-border-subtle bg-white px-4 py-4 sm:px-6">
          <div className="min-w-0 flex-1">
            <h2 className="break-words text-lg font-bold">{view?.title ?? 'Chi tiết'}</h2>
            {status && <div className="mt-1.5 flex flex-wrap items-center gap-2 text-sm text-d-on-surface-variant"><Badge tone={status.tone}>{status.label}</Badge>{detail.summary.isStuck && <Badge tone="red" icon={AlertTriangle}>Bị kẹt</Badge>}<span>Tạo {dateTime(detail.summary.createdAt)}</span></div>}
          </div>
          <button type="button" aria-label="Đóng" onClick={onClose} className="flex size-11 shrink-0 items-center justify-center rounded-full bg-d-surface-container text-d-on-surface-variant hover:bg-d-error-container hover:text-d-error focus-visible:outline-2 focus-visible:outline-d-primary"><X size={20} /></button>
        </header>
        <div className="min-h-0 flex-1 space-y-6 overflow-y-auto overscroll-contain px-4 py-5 sm:px-6">
          {query.isLoading && <LoadingState />}
          {query.isError && <ErrorState onRetry={() => query.refetch()}>{apiErrorMessage(query.error)}</ErrorState>}
          {view && (
            <>
              {detail.summary.isStuck && <Notice tone="red" icon={AlertTriangle}>{detail.summary.stuckReason}</Notice>}
              <Section title="Thông tin"><DetailList rows={view.facts} /></Section>
              <Section title="Các bên liên quan">
                <div className="grid gap-2.5">
                  {detail.parties.map((p, index) => (
                    <div key={index} className="rounded-xl border border-d-border-subtle bg-white p-3 text-sm">
                      <p className="text-xs font-semibold text-d-on-surface-variant">{PARTY[p.role] ?? p.role}</p>
                      <p className="break-words font-bold">{p.name}</p>
                      {(p.contactName || p.phone) && <p className="break-words">{[p.contactName, p.phone].filter(Boolean).join(' · ')}</p>}
                      {p.address && <p className="break-words text-d-on-surface-variant">{p.address}</p>}
                    </div>
                  ))}
                </div>
              </Section>
              {view.sections}
              <Section title="Dòng thời gian"><Timeline entries={detail.timeline} /></Section>
              <Notice tone="blue" icon={Info}>Trang chỉ để giám sát. Một số bước (ví dụ người bán xác nhận) không có nhật ký riêng nên chỉ thấy ở mốc cập nhật gần nhất.{kind === 'liquidations' ? ' Xử lý báo bỏ mua tại trang Báo bỏ mua thanh lý.' : ''}</Notice>
            </>
          )}
        </div>
      </div>
    </dialog>, document.body);
}
