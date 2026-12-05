import { useId, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CheckCircle2, ClipboardCheck, FileText, History, RotateCcw, Scale, Building2 } from 'lucide-react';
import { ConfirmModal } from '@/components/liquidation/LiquidationUI';
import VerificationDocument from '@/features/depot/components/VerificationDocument';
import { Badge, Button, DetailList, ErrorState, LoadingState, Notice, Panel, inputClass, labelClass } from '../components/AdminUI';
import FactoryDocument from './FactoryDocument';
import SideDrawer from './SideDrawer';
import { verificationApi, verificationError } from './verificationApi';
import { CHECKLISTS, TYPES, formatDateTime, isOverdue, reasonError, statusMeta, waitingLabel } from './verificationRules';

export function StatusBadges({ item }) {
  const meta = statusMeta(item.status);
  return (
    <>
      <Badge tone={meta.tone}>{meta.label}</Badge>
      {isOverdue(item) && <Badge tone="red">Chờ lâu</Badge>}
    </>
  );
}

function DecisionHistory({ item }) {
  const query = useQuery({ queryKey: ['admin', 'verifications', item.type, 'history', item.id], queryFn: () => verificationApi.history(item.type, item.id) });
  return (
    <Panel icon={History} title="Lịch sử quyết định">
      {query.isPending ? <LoadingState className="p-5">Đang tải lịch sử…</LoadingState>
        : query.isError ? <div className="p-4"><ErrorState onRetry={() => query.refetch()}>{verificationError(query.error, 'Không tải được lịch sử.')}</ErrorState></div>
          : !query.data.length ? <p className="p-5 text-sm text-d-on-surface-variant">Chưa có quyết định nào trước đây.</p>
            : (
              <ol className="divide-y divide-d-border-subtle">
                {query.data.map((entry) => {
                  const meta = statusMeta(entry.status);
                  return (
                    <li key={entry.id} className="space-y-1 px-5 py-3.5 text-sm">
                      <div className="flex flex-wrap items-center gap-2"><Badge tone={meta.tone}>{meta.label}</Badge><span className="text-xs text-d-on-surface-variant">{formatDateTime(entry.reviewedAt)}</span></div>
                      <p>Người duyệt: <strong>{entry.reviewedByName || 'Không rõ'}</strong></p>
                      {entry.submittedAt && <p className="text-xs text-d-on-surface-variant">Nộp lúc {formatDateTime(entry.submittedAt)}</p>}
                      {entry.reason && <p className="whitespace-pre-wrap break-words text-d-on-surface-variant">{entry.reason}</p>}
                    </li>
                  );
                })}
              </ol>
            )}
    </Panel>
  );
}

export default function VerificationDetail({ initialItem, onClose }) {
  const [item, setItem] = useState(initialItem);
  const [checked, setChecked] = useState({});
  const [reason, setReason] = useState('');
  const [confirm, setConfirm] = useState(null);
  const [invalid, setInvalid] = useState('');
  const [done, setDone] = useState('');
  const reasonId = useId();
  const client = useQueryClient();
  const pending = item.status === 'SUBMITTED';
  const checklist = CHECKLISTS[item.type];
  const checkedCount = checklist.filter((_, index) => checked[index]).length;

  // Làm mới toàn bộ khu Admin: danh sách, số liệu, lịch sử và huy hiệu chờ xử lý.
  const refresh = () => client.invalidateQueries({ queryKey: ['admin'] });
  const review = useMutation({
    mutationFn: ({ approve, note }) => verificationApi.review(item.type, item.id, { approve, reason: note }),
    onSuccess: (_, { approve, note }) => {
      setItem({ ...item, status: approve ? 'APPROVED' : 'REJECTED', reason: approve && item.type === 'factory' ? null : note, reviewedAt: null, reviewedByName: null });
      setDone(approve ? 'Đã duyệt hồ sơ.' : 'Đã gửi yêu cầu bổ sung hồ sơ.');
      setConfirm(null);
      return refresh();
    },
    // Hồ sơ có thể vừa được Admin khác xử lý hoặc chủ đơn vị đổi thông tin.
    onError: refresh,
  });

  const ask = (approve) => {
    const problem = reasonError(item.type, approve, reason);
    setInvalid(problem ?? '');
    if (problem) { document.getElementById(reasonId)?.focus(); return; }
    review.reset();
    setConfirm({ approve, note: reason.trim() });
  };

  return (
    <SideDrawer title={item.name} subtitle={<><StatusBadges item={item} />{pending && <span>{waitingLabel(item.submittedAt)}</span>}</>}
      onClose={onClose} busy={review.isPending}
      footer={pending && (
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button variant="danger-soft" icon={RotateCcw} disabled={review.isPending} onClick={() => ask(false)}>Yêu cầu bổ sung</Button>
          <Button icon={CheckCircle2} disabled={review.isPending} onClick={() => ask(true)}>Duyệt hồ sơ</Button>
        </div>
      )}>
      {done && <Notice tone="primary" icon={CheckCircle2}>{done}</Notice>}

      <Panel icon={Building2} title="Thông tin pháp lý">
        <div className="p-5">
          <DetailList rows={[
            { label: TYPES[item.type].nameLabel, value: item.name },
            { label: 'Chủ tài khoản', value: item.ownerName || '—' },
            { label: 'Mã số thuế', value: item.taxCode || 'Chưa cung cấp' },
            { label: 'Số điện thoại', value: item.phone || 'Chưa cung cấp' },
            { label: 'Địa chỉ', value: item.address || 'Chưa cung cấp' },
            { label: 'Ngày nộp', value: formatDateTime(item.submittedAt) },
          ]} />
          {item.note && <div className="mt-4"><p className={labelClass}>Ghi chú khi nộp</p><p className="mt-1 whitespace-pre-wrap break-words text-sm">{item.note}</p></div>}
        </div>
      </Panel>

      <Panel icon={FileText} title={`Giấy tờ đính kèm (${item.fileCount})`}>
        <div className="flex flex-col gap-3 p-4">
          {item.fileCount === 0 && <p className="text-sm text-d-on-surface-variant">Hồ sơ không có tệp đính kèm.</p>}
          {item.type === 'depot'
            ? item.files.map((file) => <VerificationDocument key={file.id} file={file} previewPdf />)
            : item.files.map((file) => <FactoryDocument key={file.url} file={file} />)}
        </div>
      </Panel>

      {pending ? (
        <>
          <Panel icon={ClipboardCheck} title={`Danh sách đối chiếu (${checkedCount}/${checklist.length})`}>
            <div className="space-y-1 p-4">
              {checklist.map((label, index) => (
                <label key={label} className="flex min-h-10 cursor-pointer items-center gap-3 rounded-xl px-2 text-sm hover:bg-d-surface-container">
                  <input type="checkbox" className="size-4 shrink-0 accent-[#446900]" checked={!!checked[index]} onChange={(e) => setChecked({ ...checked, [index]: e.target.checked })} />
                  <span>{label}</span>
                </label>
              ))}
              <p className="px-2 pt-1 text-xs text-d-on-surface-variant">Chỉ hỗ trợ người duyệt, không được lưu lại.</p>
            </div>
          </Panel>
          <Panel icon={Scale} title="Quyết định">
            <div className="space-y-1.5 p-4">
              <label htmlFor={reasonId} className={labelClass}>Lý do / kết quả đối soát</label>
              <textarea id={reasonId} className={`${inputClass} min-h-24`} maxLength={2000} value={reason}
                aria-invalid={invalid ? true : undefined} aria-describedby={`${reasonId}-hint`}
                onChange={(e) => { setReason(e.target.value); setInvalid(''); }} />
              <p id={`${reasonId}-hint`} className="text-xs text-d-on-surface-variant">
                Yêu cầu bổ sung: bắt buộc, 10–1.000 ký tự. {item.type === 'depot' ? 'Duyệt kho vựa: bắt buộc ghi kết quả đối soát.' : 'Duyệt nhà máy: không cần ghi.'} ({reason.trim().length} ký tự)
              </p>
              {invalid && <p role="alert" className="text-sm text-d-error">{invalid}</p>}
            </div>
          </Panel>
        </>
      ) : (
        <Panel icon={Scale} title="Kết quả duyệt">
          <div className="p-5">
            <DetailList rows={[
              { label: 'Trạng thái', value: statusMeta(item.status).label },
              ...(item.reviewedAt ? [{ label: 'Thời điểm duyệt', value: formatDateTime(item.reviewedAt) }] : []),
              ...(item.reviewedByName ? [{ label: 'Người duyệt', value: item.reviewedByName }] : []),
              { label: 'Lý do / kết quả đối soát', value: item.reason || '—' },
            ]} />
          </div>
        </Panel>
      )}

      <DecisionHistory item={item} />

      {confirm && (
        <ConfirmModal icon={confirm.approve ? CheckCircle2 : RotateCcw} tone={confirm.approve ? 'primary' : 'red'}
          title={confirm.approve ? 'Xác nhận duyệt hồ sơ' : 'Xác nhận yêu cầu bổ sung'}
          description={confirm.approve
            ? `${item.name} sẽ được xác minh và được mở giao dịch mới.`
            : `${item.name} sẽ nhận thông báo kèm lý do và cần nộp lại hồ sơ.`}
          confirmLabel="Xác nhận" cancelLabel="Hủy" busy={review.isPending}
          onCancel={() => setConfirm(null)} onConfirm={() => review.mutate(confirm)}>
          {confirm.note && !(confirm.approve && item.type === 'factory') && (
            <p className="mt-3 whitespace-pre-wrap break-words rounded-xl bg-d-surface-container p-3 text-sm">{confirm.note}</p>
          )}
          {checkedCount < checklist.length && confirm.approve && <p className="mt-3 text-sm text-amber-700">Bạn mới đối chiếu {checkedCount}/{checklist.length} mục.</p>}
          {review.isError && <p role="alert" className="mt-3 text-sm text-d-error">{verificationError(review.error, 'Không lưu được kết quả.')}</p>}
        </ConfirmModal>
      )}
    </SideDrawer>
  );
}
