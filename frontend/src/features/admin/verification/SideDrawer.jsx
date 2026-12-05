import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';
import { X } from 'lucide-react';

// Ngăn chi tiết bên phải. Dùng <dialog> gốc để giữ tiêu điểm và xếp lớp đúng với hộp thoại mở chồng lên.
export default function SideDrawer({ title, subtitle, onClose, busy = false, footer, children }) {
  const ref = useRef(null);
  useEffect(() => {
    const dialog = ref.current;
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    dialog.showModal();
    // Trả lại cuộn trang sau khi các hộp thoại con (nếu đóng cùng lúc) đã dọn xong.
    return () => { dialog.close(); queueMicrotask(() => { document.body.style.overflow = overflow; }); };
  }, []);
  // Sự kiện từ hộp thoại con (portal) vẫn nổi bọt qua React nên chỉ nhận sự kiện của chính ngăn này.
  const close = (event) => { if (event.target === event.currentTarget && !busy) onClose(); };
  return createPortal(
    <dialog ref={ref} aria-label={title} onClick={close}
      onCancel={(event) => { if (event.target !== event.currentTarget) return; event.preventDefault(); close(event); }}
      className="fixed inset-0 m-0 ml-auto h-dvh max-h-dvh w-full max-w-full overflow-hidden border-0 bg-transparent p-0 text-d-on-surface outline-none backdrop:bg-slate-900/50 sm:max-w-xl">
      <div className="flex h-full flex-col bg-d-surface font-d-body-md shadow-2xl">
        <header className="flex shrink-0 items-start gap-3 border-b border-d-border-subtle bg-white px-4 py-4 sm:px-6">
          <div className="min-w-0 flex-1">
            <h2 className="break-words text-lg font-bold leading-snug">{title}</h2>
            {subtitle && <div className="mt-1.5 flex flex-wrap items-center gap-2 text-sm text-d-on-surface-variant">{subtitle}</div>}
          </div>
          <button type="button" disabled={busy} aria-label="Đóng ngăn chi tiết" onClick={onClose}
            className="flex size-11 shrink-0 items-center justify-center rounded-full bg-d-surface-container text-d-on-surface-variant transition hover:bg-d-error-container hover:text-d-error focus-visible:outline-2 focus-visible:outline-d-primary disabled:opacity-40"><X size={20} /></button>
        </header>
        <div className="min-h-0 flex-1 space-y-4 overflow-y-auto overscroll-contain px-4 py-5 sm:px-6">{children}</div>
        {footer && <footer className="shrink-0 border-t border-d-border-subtle bg-white px-4 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:px-6">{footer}</footer>}
      </div>
    </dialog>, document.body);
}
