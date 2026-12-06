import { useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import toast from 'react-hot-toast';
import { FileSignature, Download, RefreshCw } from 'lucide-react';
import { downloadSignedContract, esignErrorMessage, getEsignStatus, refreshEsign, startEsignSigning } from './esignApi';

export const PARTNERSHIP_ESIGN_STATE_TEXT = {
  NOT_STARTED: 'Chưa phát hành hợp đồng ký',
  SENT: 'Đã phát hành, chưa bên nào ký',
  FACTORY_SIGNED: 'Nhà máy đã ký, chờ chủ vựa ký',
  DEPOT_SIGNED: 'Chủ vựa đã ký, chờ nhà máy ký',
  COMPLETED: 'Hai bên đã ký xong',
  DECLINED: 'Một bên đã từ chối ký, cần ký lại',
  VOIDED: 'Hợp đồng ký điện tử đã bị hủy, cần ký lại',
};

const esignKey = (partnershipId, depotId) => ['partnership-esign', partnershipId, depotId ?? 'factory'];

/**
 * Trạng thái ký điện tử của một hợp đồng hợp tác; `configured=false` nghĩa là máy chủ chưa bật DocuSign (luồng chấp thuận cũ không bị chặn).
 * Chủ vựa truyền depotId của kho đang chọn; Nhà máy để trống.
 */
export function usePartnershipEsign(partnershipId, depotId, { enabled = true } = {}) {
  return useQuery({
    queryKey: esignKey(partnershipId, depotId),
    queryFn: () => getEsignStatus(partnershipId, depotId),
    enabled: enabled && !!partnershipId,
    staleTime: 10_000,
  });
}

/** Giao diện chỉ dùng DocuSign khi máy chủ đã bật và hợp đồng chưa được xử lý từ trước khi bật (tránh ngõ cụt). */
export const isPartnershipEsignActive = (status) => !!status?.configured && !status?.legacyAllowed;

/**
 * Khi DocuSign đưa người dùng quay lại (?esign=return&partnership=<id>&event=...[&depotId=...]), đọc lại trạng thái ký, báo kết quả rồi chỉ xóa
 * các tham số ký khỏi địa chỉ (giữ lại tab...) bằng router để lịch sử trình duyệt không bị lệch.
 * `onDone(status, partnershipId)` chạy sau khi cập nhật xong. Chọn lại đúng kho của hợp đồng do DepotProvider làm từ ?depotId= ngay lúc render
 * (trang con mở đúng kho từ đầu); `depotId` truyền vào (chỉ trang Chủ vựa) là kho đang chọn, dùng khi địa chỉ quay lại cũ không kèm depotId.
 */
export function usePartnershipEsignReturn(onDone, { depotId: currentDepotId } = {}) {
  const doneRef = useRef(onDone);
  const depotRef = useRef(currentDepotId);
  useEffect(() => { doneRef.current = onDone; depotRef.current = currentDepotId; }, [onDone, currentDepotId]);
  const client = useQueryClient();
  const [params, setParams] = useSearchParams();
  const handled = useRef(null);
  const isReturn = params.get('esign') === 'return';
  useEffect(() => {
    if (!isReturn) return;
    const id = params.get('partnership');
    const event = params.get('event');
    const depotId = params.get('depotId') || depotRef.current || undefined;
    const key = `${id}|${event}`;
    if (handled.current === key) return;
    handled.current = key;
    const rest = new URLSearchParams(params);
    ['esign', 'partnership', 'event', 'depotId'].forEach((name) => rest.delete(name));
    setParams(rest, { replace: true });
    if (!id) return;
    if (event && event !== 'signing_complete') toast('Bạn chưa hoàn tất việc ký hợp đồng.');
    refreshEsign(id, depotId)
      .then((status) => {
        if (status.state === 'COMPLETED') toast.success('Hai bên đã ký xong, hợp đồng hợp tác đã có hiệu lực.');
        else if (status.state === 'DECLINED') toast.error('Hợp đồng đã bị từ chối ký.');
        else if (event === 'signing_complete') toast.success('Đã ghi nhận chữ ký của bạn, đang chờ bên còn lại.');
        client.invalidateQueries({ queryKey: ['partnership-esign', id] });
        doneRef.current?.(status, id);
      })
      .catch((error) => toast.error(esignErrorMessage(error)));
  }, [isReturn, params, setParams, client]);
}

const primary = 'inline-flex min-h-11 items-center justify-center gap-2 rounded-full bg-d-primary px-5 py-2.5 text-sm font-semibold text-white shadow-sm transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50';
const secondary = 'inline-flex min-h-10 items-center justify-center gap-2 rounded-full border border-d-border-subtle bg-white px-4 py-2 text-sm font-semibold text-d-on-surface transition disabled:opacity-50';

/**
 * Khối ký điện tử trong hộp thoại hợp đồng của cả Nhà máy và Chủ vựa: trạng thái từng bên, lý do chưa ký được, nút ký (chuyển sang DocuSign),
 * cập nhật trạng thái và tải bản đã ký. Ẩn khi chưa bật DocuSign hoặc hợp đồng đã xử lý trước khi bật (không có hợp đồng ký điện tử nào).
 */
export function PartnershipEsignPanel({ partnershipId, depotId, status, onChanged }) {
  const client = useQueryClient();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const synced = useRef(null);
  const changedRef = useRef(onChanged);
  useEffect(() => { changedRef.current = onChanged; }, [onChanged]);
  // Mỗi lần mở hợp đồng đã phát hành: đọc lại từ DocuSign (nếu còn đang ký) rồi tải lại danh sách, để hai bên thấy cùng trạng thái và mốc ký
  // mà không phải tự bấm "Cập nhật trạng thái". Lỗi đọc lại thì giữ trạng thái đang có, người dùng vẫn bấm cập nhật được.
  const started = !!status?.configured && status.state !== 'NOT_STARTED';
  const openEnvelope = started && status.state !== 'COMPLETED' && status.contractStatus === 'PENDING_DEPOT';
  useEffect(() => {
    if (!started || synced.current === partnershipId) return;
    synced.current = partnershipId;
    const read = openEnvelope ? refreshEsign(partnershipId, depotId) : Promise.resolve(null);
    read.then((next) => {
      if (next) client.setQueryData(esignKey(partnershipId, depotId), next);
      changedRef.current?.(next ?? undefined);
    }).catch(() => {});
  }, [started, openEnvelope, partnershipId, depotId, client]);
  if (!status?.configured || (status.legacyAllowed && status.state === 'NOT_STARTED')) return null;

  async function run(action) {
    setBusy(true); setError('');
    try { await action(); } catch (e) { setError(esignErrorMessage(e)); } finally { setBusy(false); }
  }
  const sign = () => run(async () => {
    const { url } = await startEsignSigning(partnershipId, depotId);
    window.location.assign(url); // sang trang ký DocuSign; ký xong DocuSign đưa người dùng quay lại hệ thống
  });
  const refresh = () => run(async () => {
    const next = await refreshEsign(partnershipId, depotId);
    client.setQueryData(esignKey(partnershipId, depotId), next);
    onChanged?.(next);
    toast.success('Đã cập nhật trạng thái ký.');
  });
  const download = () => run(() => downloadSignedContract(partnershipId, depotId, `${status.contractCode || 'hop-dong-hop-tac'}-da-ky.pdf`));
  const canSign = isPartnershipEsignActive(status) && status.canSign && !status.mySideSigned;

  return (
    <div className="mt-4 rounded-2xl border border-d-border-subtle bg-d-surface-container-low p-4 text-sm" role="group" aria-label="Ký hợp đồng hợp tác qua DocuSign">
      <p className="flex items-center gap-1.5 font-semibold text-d-on-surface"><FileSignature size={15} aria-hidden="true" />Hợp đồng {status.contractCode}: {PARTNERSHIP_ESIGN_STATE_TEXT[status.state] ?? status.state}</p>
      {started && <p className="mt-1 text-xs text-d-on-surface-variant">Nhà máy: {status.factorySigned ? 'đã ký' : 'chưa ký'} · Chủ vựa: {status.depotSigned ? 'đã ký' : 'chưa ký'}</p>}
      {status.required && <p className="mt-1 text-xs text-d-on-surface-variant">Hai bên ký xong trên DocuSign thì hợp đồng tự có hiệu lực; không cần bấm chấp thuận riêng.</p>}
      {status.mySideSigned && status.state !== 'COMPLETED' && <p className="mt-1 text-xs text-d-on-surface-variant">Bạn đã ký, đang chờ bên còn lại.</p>}
      {status.blockedReason && <p className="mt-1 text-xs font-semibold text-amber-800">{status.blockedReason}</p>}
      <div className="mt-3 flex flex-wrap gap-2">
        {canSign && <button type="button" className={primary} disabled={busy} onClick={sign}><FileSignature size={17} aria-hidden="true" />{busy ? 'Đang mở DocuSign…' : 'Ký hợp đồng (DocuSign)'}</button>}
        {started && status.state !== 'COMPLETED' && status.contractStatus === 'PENDING_DEPOT' && <button type="button" className={secondary} disabled={busy} onClick={refresh}><RefreshCw size={15} aria-hidden="true" />Cập nhật trạng thái</button>}
        {status.state === 'COMPLETED' && <button type="button" className={secondary} disabled={busy} onClick={download}><Download size={15} aria-hidden="true" />Tải hợp đồng đã ký (PDF)</button>}
      </div>
      {error && <p role="alert" className="mt-2 text-xs font-semibold text-red-700">{error}</p>}
    </div>
  );
}
