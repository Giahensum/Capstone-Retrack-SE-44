import { campaignSyncInterval, syncInterval, LIST_INTERVAL } from '@/components/liquidation/liquidationSync';
import LiquidationSyncStatus from '@/components/liquidation/LiquidationSyncStatus';
import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import toast from 'react-hot-toast';
import { ArrowLeft, MapPin, Layers, Users, Timer, Handshake, History, Flag, AlertTriangle, Info, CheckCircle2, PackageCheck, FastForward } from 'lucide-react';
import { usesConfirmedQuantity } from '@/components/liquidation/handoverQuantity';
import LiquidationHandoverTable from '@/components/liquidation/LiquidationHandoverTable';
import { Form, Input, Textarea } from '@/components/forms/ValidatedForm';
import { sellerApi } from '../api';
import { formatCurrency } from '@/lib/utils';
import { Badge, ConfirmModal, Notice, Section, Tile, PHASE_TONE, useCountdown, formatRemaining } from '@/components/liquidation/LiquidationUI';
import { LIQUIDATION_PHASE_LABEL, LIQUIDATION_SKIP_LABEL } from '../liquidationLabels';
import { LiquidationEsignPanel, LiquidationEsignSignButton, useLiquidationEsign, useLiquidationEsignReturn } from '@/features/esign/LiquidationEsign';

const UNIT = { kg: 'kg', cai: 'cái', bo: 'bộ' };
const qty = (v, u) => `${Number(v).toLocaleString('vi-VN', { maximumFractionDigits: 3 })} ${UNIT[u] ?? u}`;
const local = (v) => (v ? new Date(v).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) : 'Chưa có');
const STAGE = { WAITING_BUYER_QUANTITY: 'Chờ kho nhập cân bàn giao', WAITING_SELLER_QUANTITY: 'Chờ bạn xác nhận cân bàn giao', WAITING_BUYER_PAYMENT: 'Chờ kho thanh toán', WAITING_SELLER_CONFIRM: 'Kho báo đã thanh toán — chờ bạn xác nhận', WAITING_HANDOVER: 'Chờ bạn bàn giao',
  WAITING_OWNER_RECEIVE: 'Chờ kho xác nhận nhận hàng', COMPLETED: 'Hoàn tất', DISPUTED: 'Chờ Admin xử lý', CANCELLED: 'Admin đã hủy' };
const ITEM = { OPEN: ['Đang mở', 'blue'], WON: ['Đã có kho thắng', 'primary'], UNSOLD: ['Không bán được', 'slate'] };
const btn = 'inline-flex min-h-11 items-center justify-center gap-2 rounded-full px-5 py-2.5 text-sm font-semibold transition active:scale-[.98] disabled:opacity-50';

export default function SellerLiquidationV2Detail() {
  const { id } = useParams();
  const client = useQueryClient();
  const query = useQuery({ queryKey: ['seller-liquidations-v2', id], queryFn: ({ signal }) => sellerApi.getLiquidationV2(id, signal),
    refetchInterval: campaignSyncInterval, refetchIntervalInBackground: false, refetchOnMount: 'always', refetchOnWindowFocus: 'always', refetchOnReconnect: 'always' });
  const [cancelReason, setCancelReason] = useState('');
  const [confirmEnd, setConfirmEnd] = useState(false);
  const cancel = useMutation({ mutationFn: () => sellerApi.cancelLiquidationV2(id, cancelReason.trim()),
    onSuccess: () => { toast.success('Đã hủy phiên.'); client.invalidateQueries({ queryKey: ['seller-liquidations-v2'] }); },
    onError: (e) => toast.error(e?.response?.data?.message || 'Không hủy được phiên.') });
  // Chế độ demo: máy chủ chỉ trả timeSkipStep khi bật Liquidation:AllowTimeSkip; bỏ qua = dời mốc chờ kế tiếp về hiện tại.
  const skip = useMutation({ mutationFn: () => sellerApi.skipLiquidationV2Wait(id),
    onSuccess: () => { setConfirmEnd(false); toast.success('Đã chuyển sang mốc thời gian kế tiếp.'); client.invalidateQueries({ queryKey: ['seller-liquidations-v2'] }); },
    onError: (e) => { setConfirmEnd(false); toast.error(e?.response?.data?.message || 'Không bỏ qua được thời gian chờ.'); } });
  const d = query.data, c = d?.campaign;
  // DocuSign đưa Seller quay lại trang phiên sau khi ký: đọc lại trạng thái ký rồi tải lại thỏa thuận.
  useLiquidationEsignReturn(() => client.invalidateQueries({ queryKey: ['seller-liquidations-v2'] }));
  const remaining = useCountdown(c?.phase === 'BIDDING' ? c.biddingEnd : null, c?.serverTime, query.dataUpdatedAt);

  if (query.isLoading) return <p role="status" className="p-8">Đang tải phiên…</p>;
  if (query.isError && !d) return <div role="alert" className="p-8 text-d-error">{query.error?.response?.data?.message || 'Không tải được phiên.'} <button className="underline" onClick={() => query.refetch()}>Thử lại</button></div>;

  return <div className="mx-auto flex w-full max-w-6xl flex-col gap-5 p-4 md:p-6">
    <div>
      <Link to="/seller/liquidations" className="inline-flex items-center gap-1.5 text-xs font-semibold text-d-primary hover:underline"><ArrowLeft size={14} />Lô thanh lý của tôi</Link>
      <div className="mt-2 flex flex-wrap items-center gap-3"><h1 className="text-2xl font-black text-d-on-surface">{c.title}</h1>
        <Badge tone={PHASE_TONE[c.phase] ?? 'slate'}>{LIQUIDATION_PHASE_LABEL[c.phase] ?? c.phase}</Badge></div>
      <p className="mt-1 flex items-center gap-1.5 text-sm text-d-on-surface-variant"><MapPin size={14} />{c.publicArea} · {c.itemCount} hạng mục</p>
    </div>
    <LiquidationSyncStatus query={query} />
    {remaining !== null && <div aria-live="polite" className="flex flex-wrap items-center justify-between gap-3 rounded-2xl bg-gradient-to-br from-[#446900] to-[#2d4700] p-4 text-white">
      <p className="flex items-center gap-2 text-sm font-semibold text-[#a3e635]"><Timer size={16} />Phiên đóng chung sau</p>
      <p className="text-2xl font-black tabular-nums">{formatRemaining(remaining)}</p>
    </div>}
    {d.timeSkipStep && <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-dashed border-d-primary/50 bg-d-surface-container-low p-4">
      <div className="min-w-0">
        <p className="flex items-center gap-2 text-sm font-bold text-d-on-surface"><FastForward size={16} />Chế độ demo: bỏ qua thời gian chờ</p>
        <p className="mt-1 text-xs text-d-on-surface-variant">Dời mốc kế tiếp của phiên về ngay bây giờ. Giá và lượt trả giá đã có được giữ nguyên.</p>
      </div>
      <button type="button" className={`${btn} bg-d-primary text-white`} disabled={skip.isPending}
        onClick={() => (d.timeSkipStep === 'END_BIDDING' ? setConfirmEnd(true) : skip.mutate())}>
        <FastForward size={16} />{skip.isPending ? 'Đang chuyển…' : (LIQUIDATION_SKIP_LABEL[d.timeSkipStep] ?? 'Bỏ qua thời gian chờ')}
      </button>
    </div>}
    {confirmEnd && <ConfirmModal icon={FastForward} tone="amber" title="Đóng phiên ngay bây giờ?" busy={skip.isPending}
      confirmLabel="Đóng phiên ngay" cancelLabel="Giữ nguyên" onCancel={() => setConfirmEnd(false)} onConfirm={() => skip.mutate()}
      description="Phiên sẽ kết thúc ngay thay vì chờ đến giờ đã đặt. Kho đang dẫn giá cao nhất ở từng hạng mục sẽ là kho thắng.">
      <dl className="grid grid-cols-3 gap-2 rounded-2xl bg-d-surface-container-low p-3 text-center">
        <div><dt className="text-xs text-d-on-surface-variant">Kho tham gia</dt><dd className="text-lg font-bold">{d.participantCount}</dd></div>
        <div><dt className="text-xs text-d-on-surface-variant">Lượt trả giá</dt><dd className="text-lg font-bold">{c.bidCount}</dd></div>
        <div><dt className="text-xs text-d-on-surface-variant">Hạng mục</dt><dd className="text-lg font-bold">{d.items.length}</dd></div>
      </dl>
      <Notice tone="amber" icon={AlertTriangle}>Không hoàn tác được. Giá và lượt trả giá hiện có được giữ nguyên để chốt kết quả.</Notice>
    </ConfirmModal>}
    {d.cancelReason && <Notice tone="red" icon={AlertTriangle}>Đã hủy: {d.cancelReason}</Notice>}
    <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
      <Tile icon={Users} tone="blue" label="Kho tham gia" value={d.participantCount} />
      <Tile icon={Layers} tone="primary" label="Lượt trả giá" value={c.bidCount} />
      <Tile icon={Timer} tone="amber" label="Đóng trả giá" value={local(c.biddingEnd)} />
      <Tile icon={PackageCheck} tone="teal" label="Hạn thu gom" value={c.phase === 'AWARDED' || c.phase === 'NO_SALE' ? local(c.collectionDeadline) : `${Math.round(c.collectionWindowHours / 24 * 10) / 10} ngày sau khi đóng`} />
    </div>
    <Section icon={Layers} title="Hạng mục">
      <div className="space-y-3">{d.items.map((x) => <ItemCard key={x.id} lotId={id} item={x} />)}</div>
    </Section>
    {d.agreements.length > 0 && <Section icon={Handshake} tone="teal" title={`Thỏa thuận với kho thắng (${d.agreements.length})`}>
      <div className="space-y-3">{d.agreements.map((a) => <AgreementCard key={a.id + '-' + a.handoverRevision} a={a} />)}</div>
    </Section>}
    {d.canCancel && <Section icon={AlertTriangle} tone="red" title="Hủy phiên (chỉ khi chưa có lượt trả giá)">
      <textarea rows={2} maxLength={1000} className="w-full rounded-xl border border-d-border-subtle p-3 text-sm" placeholder="Lý do hủy (5–1000 ký tự)" value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} />
      <button type="button" className={`${btn} mt-2 bg-d-error text-white`} disabled={cancel.isPending || cancelReason.trim().length < 5} onClick={() => cancel.mutate()}>Hủy phiên</button>
    </Section>}
    <Notice tone="blue" icon={Info}>Mỗi hạng mục có kho thắng riêng. {usesConfirmedQuantity(c) ? 'Tiền mua = đơn giá trúng × lượng bàn giao bạn xác nhận. Lượng về kho sau phân loại không làm giảm tiền mua.' : 'Phiên cũ giữ tiền mua theo số lượng đã đăng.'} Hai bên tự thanh toán và bàn giao; bạn chỉ xác nhận khi đã nhận đủ tiền thật.</Notice>
  </div>;
}

function ItemCard({ lotId, item: x }) {
  const [open, setOpen] = useState(false);
  const [page, setPage] = useState(1);
  const bids = useQuery({ queryKey: ['seller-liquidations-v2', lotId, 'bids', x.id, page], enabled: open, queryFn: ({ signal }) => sellerApi.getLiquidationV2ItemBids(lotId, x.id, page, signal), refetchInterval: q => syncInterval(q, LIST_INTERVAL), refetchIntervalInBackground: false });
  const [label, tone] = ITEM[x.status] ?? [x.status, 'slate'];
  const unit = UNIT[x.unit] ?? x.unit;
  return <article className="rounded-2xl border border-d-border-subtle bg-white p-4">
    <div className="flex flex-wrap items-start justify-between gap-2">
      <div className="min-w-0"><h3 className="font-bold">{x.position}. {x.name}</h3><p className="text-sm text-d-on-surface-variant">{qty(x.quantity, x.unit)} · {x.description}</p></div>
      <Badge tone={tone}>{label}</Badge>
    </div>
    <dl className="mt-3 grid grid-cols-2 gap-2 text-sm sm:grid-cols-4">
      <div><dt className="text-xs text-d-on-surface-variant">Khởi điểm</dt><dd className="font-semibold">{formatCurrency(x.startingUnitPrice)}/{unit}</dd></div>
      <div><dt className="text-xs text-d-on-surface-variant">Cao nhất · {x.bidCount} lượt</dt><dd className="font-semibold">{x.highestUnitPrice == null ? 'Chưa có giá' : `${formatCurrency(x.highestUnitPrice)}/${unit}`}</dd></div>
      <div><dt className="text-xs text-d-on-surface-variant">Kho đăng ký</dt><dd className="font-semibold">{x.participantCount}</dd></div>
      <div><dt className="text-xs text-d-on-surface-variant">{x.winnerDepotName ? 'Kho thắng' : 'Thành tiền dự kiến'}</dt>
        <dd className="font-semibold">{x.winnerDepotName ? `${x.winnerDepotName} · tạm tính lúc trúng ${formatCurrency(x.amount)}` : x.highestUnitPrice ? formatCurrency(Math.round(x.highestUnitPrice * x.quantity)) : '—'}</dd></div>
    </dl>
    {x.bidCount > 0 && <button type="button" className="mt-2 inline-flex items-center gap-1.5 text-xs font-semibold text-d-primary" onClick={() => setOpen((v) => !v)}><History size={13} />{open ? 'Ẩn' : 'Xem'} lịch sử giá</button>}
    {open && <div className="mt-2 rounded-xl bg-d-surface-container-low p-3 text-sm">
      {bids.isLoading ? <p>Đang tải…</p> : <ul className="space-y-1">{bids.data?.items.map((b) => <li key={`${b.rank}-${b.createdAt}`} className="flex flex-wrap justify-between gap-2">
        <span>#{b.rank} · {b.depotName}{b.leading && <strong className="ml-1 text-d-primary">(cao nhất)</strong>}</span>
        <span className="text-d-on-surface-variant">{local(b.createdAt)}</span><strong>{formatCurrency(b.unitPrice)}/{unit}</strong></li>)}</ul>}
      {(bids.data?.totalCount ?? 0) > 20 && <div className="mt-2 flex gap-2"><button disabled={page === 1} onClick={() => setPage(page - 1)} className="underline disabled:opacity-40">Trước</button><button disabled={page * 20 >= bids.data.totalCount} onClick={() => setPage(page + 1)} className="underline disabled:opacity-40">Sau</button></div>}
    </div>}
  </article>;
}

function AgreementCard({ a }) {
  const client = useQueryClient();
  const [reason, setReason] = useState('');
  const [abandon, setAbandon] = useState(false);
  const action = useMutation({ mutationFn: ({ kind, text, payload }) => kind === 'quantity' ? sellerApi.decideLiquidationV2Handover(a.id, payload) : sellerApi.liquidationV2AgreementAction(a.id, kind, text),
    onSuccess: () => { toast.success('Đã ghi nhận.'); setAbandon(false); setReason(''); client.invalidateQueries({ queryKey: ['seller-liquidations-v2'] }); },
    onError: (e) => toast.error(e?.response?.data?.message || 'Không thực hiện được.') });
  const busy = action.isPending;
  // Ký DocuSign: chỉ hỏi trạng thái khi máy chủ báo thỏa thuận cần ký hoặc đã có hợp đồng ký điện tử.
  const withEsign = a.esignRequired || !!a.esignStatus;
  const esign = useLiquidationEsign(a.id, undefined, { enabled: withEsign });
  const onEsignChanged = () => client.invalidateQueries({ queryKey: ['seller-liquidations-v2'] });
  return <article className="rounded-2xl border border-d-border-subtle bg-white p-4">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <div><h3 className="font-bold">{a.depotName}</h3><p className="text-xs text-d-on-surface-variant">Người mua: {a.buyerName ?? '—'}{a.buyerPhone ? ` · ${a.buyerPhone}` : ''}</p></div>
      <Badge tone={a.stage === 'COMPLETED' ? 'primary' : a.stage === 'CANCELLED' ? 'red' : a.stage === 'DISPUTED' ? 'amber' : 'blue'}>{a.esignRequired ? 'Chờ hai bên ký hợp đồng' : STAGE[a.stage] ?? a.stage}</Badge>
    </div>
    <div className="mt-3"><LiquidationHandoverTable agreement={a} /></div>
    {a.nextAction === 'DECIDE_QUANTITY' && <QuantityDecision agreement={a} mutation={action} />}
    {withEsign && <div className="mt-3 space-y-3">
      <LiquidationEsignPanel agreementId={a.id} status={esign.data} onChanged={onEsignChanged} />
      {a.esignRequired && <p className="text-sm text-d-on-surface-variant">{a.nextAction === 'SIGN_CONTRACT' ? 'Hai bên ký hợp đồng mua bán qua DocuSign trước khi kho thanh toán.' : 'Bạn đã ký hợp đồng. Chờ chủ kho ký để kho thanh toán.'}</p>}
      {a.nextAction === 'SIGN_CONTRACT' && (esign.isError
        ? <p role="alert" className="text-sm font-semibold text-d-error">Không tải được trạng thái ký hợp đồng. Hãy tải lại trang.</p>
        : <LiquidationEsignSignButton agreementId={a.id} status={esign.data} />)}
    </div>}
    {a.paymentReference && <div className="mt-2 flex flex-wrap items-center gap-3 rounded-xl bg-d-surface-container-low p-3">
      {a.paymentProofUrl && <a href={a.paymentProofUrl} target="_blank" rel="noopener noreferrer" aria-label="Xem ảnh chứng từ thanh toán" className="shrink-0">
        <img src={a.paymentProofUrl} alt="Chứng từ thanh toán do kho tải lên" loading="lazy" className="size-16 rounded-lg border border-d-border-subtle object-cover" /></a>}
      <p className="min-w-0 text-xs text-d-on-surface-variant">Kho báo thanh toán lúc {local(a.paymentReportedAt)}: <strong className="text-d-on-surface">{a.paymentReference}</strong>{a.paymentProofUrl ? ' · bấm ảnh để xem chứng từ' : ''}</p>
    </div>}
    {a.abandonReportedAt && <Notice tone="amber" icon={AlertTriangle}>{a.abandonReporterRole === 'SELLER' ? 'Bạn' : 'Kho'} báo bỏ mua: {a.abandonReason}</Notice>}
    {a.resolution && <Notice tone={a.resolution === 'CANCELLED' ? 'red' : 'primary'} icon={Info}>Admin: {a.resolution === 'CANCELLED' ? 'đã hủy thỏa thuận' : 'tiếp tục thực hiện'} — {a.resolutionNote}</Notice>}
    <div className="mt-3 flex flex-wrap justify-end gap-2">
      {a.nextAction === 'CONFIRM_PAYMENT' && <button className={`${btn} bg-d-primary text-white`} disabled={busy} onClick={() => action.mutate({ kind: 'confirm-payment' })}><CheckCircle2 size={16} />Đã nhận đủ {formatCurrency(a.totalAmount)}</button>}
      {a.nextAction === 'CONFIRM_HANDOVER' && <button className={`${btn} bg-d-primary text-white`} disabled={busy} onClick={() => action.mutate({ kind: 'confirm-handover' })}><PackageCheck size={16} />Đã bàn giao đủ hạng mục</button>}
      {!a.abandonReportedAt && !a.sellerHandedOverAt && !abandon && <button className={`${btn} text-d-error`} onClick={() => setAbandon(true)}><Flag size={15} />Báo bên mua bỏ mua</button>}
    </div>
    {abandon && <div className="mt-3 space-y-2 rounded-xl bg-d-error-container/30 p-3">
      <p className="text-xs">Thỏa thuận tạm dừng chờ Admin. Hệ thống không tự phạt hay chuyển hạng mục cho người trả giá khác.</p>
      <textarea rows={2} maxLength={1000} className="w-full rounded-xl border border-d-border-subtle p-3 text-sm" placeholder="Lý do (5–1000 ký tự)" value={reason} onChange={(e) => setReason(e.target.value)} />
      <div className="flex justify-end gap-2"><button className={`${btn} border border-d-border-subtle bg-white`} onClick={() => setAbandon(false)}>Hủy</button>
        <button className={`${btn} bg-d-error text-white`} disabled={busy || reason.trim().length < 5} onClick={() => action.mutate({ kind: 'abandon', text: reason.trim() })}>Gửi Admin xử lý</button></div>
    </div>}
  </article>;
}

function QuantityDecision({ agreement: a, mutation }) {
  const [checked, setChecked] = useState(false);
  const [rejecting, setRejecting] = useState(false);
  const [reason, setReason] = useState('');
  const busy = mutation.isPending;
  return <div className="mt-4 space-y-3 rounded-2xl bg-d-surface-container-low p-4">
    <h4 className="font-bold">Đối chiếu bảng cân / kiểm đếm của kho</h4>
    <p className="text-sm">Chỉ xác nhận khi đúng lượng bàn giao. Giá mua sẽ chốt theo bảng này, đơn giá trúng giữ nguyên.</p>
    {rejecting ? <Form className="space-y-3" onSubmit={e => { e.preventDefault(); mutation.mutate({ kind: 'quantity', payload: { revision: a.handoverRevision, accept: false, note: reason.trim() } }); }}>
      <label className="block text-sm">Nội dung cần kho sửa<Textarea required minLength={5} maxLength={1000} rows={2} disabled={busy} className="mt-1 w-full rounded-xl border border-d-border-subtle p-3" value={reason} onChange={e => setReason(e.target.value)} /></label>
      <div className="flex flex-wrap justify-end gap-2"><button type="button" className={btn} disabled={busy} onClick={() => setRejecting(false)}>Quay lại</button><button className={btn + ' bg-d-error text-white'} disabled={busy}>Gửi yêu cầu sửa</button></div>
    </Form> : <Form className="space-y-3" onSubmit={e => { e.preventDefault(); if (checked) mutation.mutate({ kind: 'quantity', payload: { revision: a.handoverRevision, accept: true } }); }}>
      <label className="flex gap-3 text-sm"><Input type="checkbox" required disabled={busy} checked={checked} onChange={e => setChecked(e.target.checked)} /><span>Tôi đã kiểm tra và đồng ý lượng bàn giao, tổng tiền trong bảng.</span></label>
      <div className="flex flex-wrap justify-end gap-2"><button type="button" className={btn + ' border border-d-border-subtle bg-white'} disabled={busy} onClick={() => setRejecting(true)}>Yêu cầu sửa</button><button className={btn + ' bg-d-primary text-white'} disabled={busy || !checked}>Xác nhận lượng bàn giao</button></div>
    </Form>}
    {mutation.isError && <p role="alert" className="text-sm text-d-error">{mutation.error?.response?.data?.message || 'Không lưu được. Hãy tải lại để kiểm tra bảng cân mới nhất.'}</p>}
  </div>;
}
