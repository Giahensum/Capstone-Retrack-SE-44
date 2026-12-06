import { useEffect, useRef, useState } from 'react';
import { signingSyncInterval } from '@/components/liquidation/liquidationSync';
import { useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import toast from 'react-hot-toast';
import { FileSignature, Download, RefreshCw } from 'lucide-react';
import {
  downloadLiquidationContract, getLiquidationEsign, liquidationEsignError, refreshLiquidationEsign, startLiquidationSigning,
} from './liquidationEsignApi';

export const ESIGN_STATE_TEXT = {
  NOT_STARTED: 'Chưa phát hành hợp đồng ký',
  SENT: 'Đã phát hành, chưa bên nào ký',
  SELLER_SIGNED: 'Seller đã ký, chờ chủ kho ký',
  BUYER_SIGNED: 'Chủ kho đã ký, chờ Seller ký',
  COMPLETED: 'Hai bên đã ký xong',
  DECLINED: 'Một bên đã từ chối ký, cần ký lại',
  VOIDED: 'Hợp đồng ký điện tử đã bị hủy, cần ký lại',
};

const esignKey = (agreementId, depotId) => ['liquidation-esign', agreementId, depotId ?? 'seller'];

/**
 * Trạng thái ký điện tử của một thỏa thuận V2; `configured=false` nghĩa là máy chủ chưa bật DocuSign (luồng thanh toán không bị chặn).
 * Chủ kho truyền depotId của kho đang chọn; Seller để trống.
 */
export function useLiquidationEsign(agreementId, depotId, { enabled = true } = {}) {
  return useQuery({
    queryKey: esignKey(agreementId, depotId),
    queryFn: ({ signal }) => getLiquidationEsign(agreementId, depotId, signal),
    enabled: enabled && !!agreementId,
    staleTime: 0, refetchInterval: signingSyncInterval, refetchIntervalInBackground: false,
    refetchOnWindowFocus: 'always', refetchOnReconnect: 'always',
  });
}

/** Giao diện chỉ dùng DocuSign khi máy chủ đã bật và thỏa thuận chưa đi qua bước thanh toán từ trước (tránh ngõ cụt). */
export const isEsignActive = (status) => !!status?.configured && !status?.legacyAllowed;

/**
 * Khi DocuSign đưa người dùng quay lại (?esign=return&agreement=<id>&event=...[&depotId=...]), đọc lại trạng thái ký, báo kết quả rồi chỉ xóa các tham số
 * ký khỏi địa chỉ (giữ lại view/campaignId...) bằng router để lịch sử trình duyệt không bị lệch. `onDone` chạy sau khi cập nhật xong.
 * Chủ kho: ?depotId= (kho mua của thỏa thuận) do DepotProvider chọn ngay khi render, nên `depotId` truyền vào đã là đúng kho.
 */
export function useLiquidationEsignReturn(onDone, depotId) {
  const doneRef = useRef(onDone);
  useEffect(() => { doneRef.current = onDone; }, [onDone]);
  const client = useQueryClient();
  const [params, setParams] = useSearchParams();
  const handled = useRef(null);
  const isReturn = params.get('esign') === 'return';
  // Chủ kho truyền null khi kho đang chọn chưa tải xong (chờ rồi mới gọi máy chủ); Seller không truyền tham số này.
  const waitingForDepot = depotId === null;
  useEffect(() => {
    if (!isReturn || waitingForDepot) return;
    const id = params.get('agreement');
    const event = params.get('event');
    const key = `${id}|${event}`;
    if (handled.current === key) return;
    handled.current = key;
    const rest = new URLSearchParams(params);
    ['esign', 'agreement', 'event', 'depotId'].forEach((name) => rest.delete(name)); // depotId đã được DepotProvider áp dụng và ghi nhớ
    setParams(rest, { replace: true });
    if (!id) return;
    if (event && event !== 'signing_complete') toast('Bạn chưa hoàn tất việc ký hợp đồng.');
    refreshLiquidationEsign(id, depotId || undefined)
      .then((status) => {
        if (status.state === 'COMPLETED') toast.success('Hai bên đã ký xong hợp đồng mua bán. Kho có thể thanh toán.');
        else if (status.state === 'DECLINED') toast.error('Hợp đồng đã bị từ chối ký.');
        else if (event === 'signing_complete') toast.success('Đã ghi nhận chữ ký của bạn, đang chờ bên còn lại.');
        client.invalidateQueries({ queryKey: ['liquidation-esign', id] });
        doneRef.current?.(status);
      })
      .catch((error) => toast.error(liquidationEsignError(error)));
  }, [isReturn, waitingForDepot, params, setParams, client, depotId]);
}

const primary = 'inline-flex min-h-11 items-center justify-center gap-2 rounded-full bg-d-primary px-5 py-2.5 text-sm font-semibold text-white shadow-sm transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50';
const secondary = 'inline-flex min-h-10 items-center justify-center gap-2 rounded-full border border-d-border-subtle bg-white px-4 py-2 text-sm font-semibold text-d-on-surface transition disabled:opacity-50';

function useAction(agreementId, depotId, onChanged) {
  const client = useQueryClient();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  async function run(action) {
    setBusy(true); setError('');
    try { await action(); } catch (e) { setError(liquidationEsignError(e)); } finally { setBusy(false); }
  }
  const reload = (status) => {
    client.setQueryData(esignKey(agreementId, depotId), status);
    onChanged?.(status);
  };
  return { busy, error, run, reload };
}

/** Nút ký chính, đặt ở khối hành động. Chuyển trình duyệt sang trang ký DocuSign; ký xong DocuSign đưa người dùng quay lại hệ thống. */
export function LiquidationEsignSignButton({ agreementId, depotId, status, label = 'Ký hợp đồng (DocuSign)' }) {
  const { busy, error, run } = useAction(agreementId, depotId);
  if (!isEsignActive(status) || !status.canSign || status.mySideSigned) return null;
  const sign = () => run(async () => {
    const { url } = await startLiquidationSigning(agreementId, depotId);
    window.location.assign(url);
  });
  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-center justify-end gap-3">
        <span className="text-xs text-d-on-surface-variant">{ESIGN_STATE_TEXT[status.state] ?? status.state}</span>
        <button type="button" className={primary} disabled={busy} onClick={sign}><FileSignature size={17} aria-hidden="true" />{busy ? 'Đang mở DocuSign…' : label}</button>
      </div>
      {error && <p role="alert" className="text-right text-xs font-semibold text-red-700">{error}</p>}
    </div>
  );
}

/** Khối thông tin ký điện tử: trạng thái từng bên, lý do chưa ký được, cập nhật từ DocuSign và tải bản đã ký. */
export function LiquidationEsignPanel({ agreementId, depotId, status, onChanged }) {
  const { busy, error, run, reload } = useAction(agreementId, depotId, onChanged);
  // Ẩn khi chưa bật DocuSign hoặc thỏa thuận đã thanh toán từ trước khi bật (không có hợp đồng ký điện tử nào).
  if (!status?.configured || (status.legacyAllowed && status.state === 'NOT_STARTED')) return null;
  const refresh = () => run(async () => { const next = await refreshLiquidationEsign(agreementId, depotId); reload(next); toast.success('Đã cập nhật trạng thái ký.'); });
  const download = () => run(() => downloadLiquidationContract(agreementId, depotId, `${status.contractNumber || 'hop-dong'}-da-ky.pdf`));
  const started = status.state !== 'NOT_STARTED';
  return (
    <div className="rounded-2xl border border-d-border-subtle bg-d-surface-container-low p-4 text-sm" role="group" aria-label="Ký hợp đồng mua bán qua DocuSign">
      <p className="flex items-center gap-1.5 font-semibold text-d-on-surface"><FileSignature size={15} aria-hidden="true" />Hợp đồng mua bán {status.contractNumber}: {ESIGN_STATE_TEXT[status.state] ?? status.state}</p>
      {started && <p className="mt-1 text-xs text-d-on-surface-variant">Seller: {status.sellerSigned ? 'đã ký' : 'chưa ký'} · Chủ kho: {status.buyerSigned ? 'đã ký' : 'chưa ký'}</p>}
      {status.required && <p className="mt-1 text-xs text-d-on-surface-variant">Hai bên ký xong hợp đồng thì kho mới báo thanh toán được.</p>}
      {status.blockedReason && <p className="mt-1 text-xs font-semibold text-amber-800">{status.blockedReason}</p>}
      <div className="mt-3 flex flex-wrap gap-2">
        {started && status.state !== 'COMPLETED' && <button type="button" className={secondary} disabled={busy} onClick={refresh}><RefreshCw size={15} aria-hidden="true" />Cập nhật trạng thái</button>}
        {status.state === 'COMPLETED' && <button type="button" className={secondary} disabled={busy} onClick={download}><Download size={15} aria-hidden="true" />Tải hợp đồng đã ký (PDF)</button>}
      </div>
      {error && <p role="alert" className="mt-2 text-xs font-semibold text-red-700">{error}</p>}
    </div>
  );
}
