import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';
import { ScrollText, X } from 'lucide-react';
import { formatDate } from '@/lib/utils';
import { Badge, DetailList, EmptyState } from '../components/AdminUI';
import { actionLabel, actionTone, compareSnapshots, entityLabel } from './auditHelpers';

function RawBlock({ title, text }) {
  return (
    <div>
      <h4 className="mb-1.5 text-xs font-semibold text-d-on-surface-variant">{title}</h4>
      <pre className="max-h-72 overflow-auto whitespace-pre-wrap break-all rounded-xl bg-d-surface-container p-3 text-xs text-d-on-surface">{text || '—'}</pre>
    </div>
  );
}

function Comparison({ log }) {
  const result = compareSnapshots(log.oldData, log.newData);
  if (result.mode === 'raw') {
    return (
      <div className="flex flex-col gap-3">
        <p className="text-xs text-d-on-surface-variant">Dữ liệu không ở dạng bảng so sánh, hiển thị nguyên văn.</p>
        <RawBlock title="Dữ liệu cũ" text={result.oldText} />
        <RawBlock title="Dữ liệu mới" text={result.newText} />
      </div>
    );
  }
  if (result.rows.length === 0) return <EmptyState icon={ScrollText} title="Không kèm dữ liệu" description="Hành động này không lưu dữ liệu cũ hoặc mới." />;
  return (
    <div className="overflow-hidden rounded-xl border border-d-border-subtle">
      <table className="w-full table-fixed border-collapse text-left text-xs">
        <thead>
          <tr className="bg-d-surface-container-low text-d-on-surface-variant">
            <th scope="col" className="w-[30%] px-3 py-2.5 font-bold">Trường</th>
            <th scope="col" className="px-3 py-2.5 font-bold">Cũ</th>
            <th scope="col" className="px-3 py-2.5 font-bold">Mới</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-d-border-subtle">
          {result.rows.map((row) => (
            <tr key={row.field} className={`align-top ${row.changed ? 'bg-amber-50' : ''}`}>
              <th scope="row" className="break-words px-3 py-2.5 font-semibold text-d-on-surface">{row.field}{row.changed && <span className="mt-0.5 block text-[10px] font-bold uppercase text-amber-700">Đã đổi</span>}</th>
              <td className="whitespace-pre-wrap break-all px-3 py-2.5 text-d-on-surface-variant">{row.before}</td>
              <td className="whitespace-pre-wrap break-all px-3 py-2.5 text-d-on-surface">{row.after}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

// Ngăn chi tiết bên phải; dùng <dialog> để có sẵn giữ tiêu điểm và phím Esc.
export default function AuditDetailDrawer({ log, onClose }) {
  const ref = useRef(null);
  useEffect(() => {
    const dialog = ref.current;
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    dialog.showModal();
    return () => { dialog.close(); document.body.style.overflow = overflow; };
  }, []);

  return createPortal(
    <dialog ref={ref} aria-label="Chi tiết nhật ký" onCancel={(e) => { e.preventDefault(); onClose(); }}
      onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}
      className="fixed inset-0 m-0 ml-auto h-dvh max-h-none w-full max-w-none overflow-hidden border-0 bg-transparent p-0 text-d-on-surface outline-none backdrop:bg-slate-900/50 sm:max-w-2xl">
      <div className="flex h-full flex-col bg-d-surface font-d-body-md shadow-2xl">
        <header className="flex items-start gap-3 border-b border-d-border-subtle bg-white px-4 py-4 sm:px-6">
          <span className="flex size-11 shrink-0 items-center justify-center rounded-2xl bg-d-primary/10 text-d-primary"><ScrollText size={22} aria-hidden="true" /></span>
          <div className="min-w-0 flex-1">
            <h2 className="break-words text-lg font-bold leading-snug">{actionLabel(log.action)}</h2>
            <div className="mt-1 flex flex-wrap items-center gap-2 text-sm text-d-on-surface-variant"><Badge tone={actionTone(log.action)}>{log.action}</Badge><span>{formatDate(log.createdAt)}</span></div>
          </div>
          <button type="button" aria-label="Đóng" onClick={onClose} className="flex size-11 shrink-0 items-center justify-center rounded-full bg-d-surface-container text-d-on-surface-variant transition hover:bg-d-error-container hover:text-d-error"><X size={20} /></button>
        </header>
        <div className="min-h-0 flex-1 space-y-5 overflow-y-auto overscroll-contain px-4 py-5 sm:px-6">
          <DetailList rows={[
            { label: 'Người thực hiện', value: log.userName ?? 'Hệ thống' },
            { label: 'Mã người thực hiện', value: log.userId },
            { label: 'Đối tượng', value: `${entityLabel(log.entityName)} (${log.entityName})` },
            { label: 'Mã đối tượng', value: log.entityId },
          ]} />
          <section aria-label="So sánh dữ liệu" className="flex flex-col gap-2">
            <h3 className="text-sm font-bold">So sánh dữ liệu</h3>
            <p className="text-xs text-d-on-surface-variant">Mật khẩu, mã băm, token và khóa bí mật được che; số tài khoản chỉ hiện 4 số cuối.</p>
            <Comparison log={log} />
          </section>
        </div>
      </div>
    </dialog>, document.body);
}
