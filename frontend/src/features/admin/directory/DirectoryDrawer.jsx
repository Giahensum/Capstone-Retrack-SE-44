import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';
import { X } from 'lucide-react';

/*
 * Ngăn chi tiết bên phải của trang danh bạ. Dùng <dialog> gốc để giữ tiêu điểm và đóng bằng Esc;
 * hộp xác nhận mở sau sẽ nằm trên ngăn này. (components/ui/Drawer.jsx hiện còn là khung trống.)
 */
export default function DirectoryDrawer({ icon: Icon, title, subtitle, onClose, footer, children }) {
  const ref = useRef(null);
  useEffect(() => {
    const dialog = ref.current;
    const overflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    dialog.showModal();
    return () => { dialog.close(); document.body.style.overflow = overflow; };
  }, []);
  return createPortal(
    <dialog ref={ref} aria-label={title}
      onCancel={(e) => { e.preventDefault(); onClose(); }}
      onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}
      className="fixed inset-y-0 left-auto right-0 m-0 h-dvh max-h-none w-full max-w-xl border-0 bg-d-surface p-0 font-d-body-md text-d-on-surface shadow-2xl outline-none backdrop:bg-slate-900/50">
      <div className="flex h-full flex-col">
        <header className="flex shrink-0 items-start gap-3 border-b border-d-border-subtle bg-white px-4 py-4 sm:px-6">
          {Icon && <span className="flex size-11 shrink-0 items-center justify-center rounded-2xl bg-d-primary/10 text-d-primary"><Icon size={22} aria-hidden="true" /></span>}
          <div className="min-w-0 flex-1">
            <h2 className="break-words text-lg font-bold leading-snug">{title}</h2>
            {subtitle && <p className="mt-0.5 break-words text-sm text-d-on-surface-variant">{subtitle}</p>}
          </div>
          <button type="button" aria-label="Đóng" onClick={onClose}
            className="flex size-11 shrink-0 items-center justify-center rounded-full bg-d-surface-container text-d-on-surface-variant transition hover:bg-d-error-container hover:text-d-error"><X size={20} /></button>
        </header>
        <div className="min-h-0 flex-1 space-y-4 overflow-y-auto overscroll-contain px-4 py-5 sm:px-6">{children}</div>
        {footer && <footer className="shrink-0 border-t border-d-border-subtle bg-white px-4 py-3 pb-[max(0.75rem,env(safe-area-inset-bottom))] sm:px-6">{footer}</footer>}
      </div>
    </dialog>, document.body);
}

export function DrawerSection({ icon: Icon, title, action, children }) {
  return (
    <section className="rounded-2xl border border-d-border-subtle bg-white p-4">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <h3 className="flex items-center gap-2 text-sm font-bold">{Icon && <Icon size={16} className="text-d-primary" aria-hidden="true" />}{title}</h3>
        {action}
      </div>
      {children}
    </section>
  );
}

export function CountGrid({ items }) {
  return (
    <dl className="grid grid-cols-2 gap-3">
      {items.map(([label, value]) => (
        <div key={label} className="rounded-xl bg-d-surface-container-low p-3">
          <dt className="text-xs text-d-on-surface-variant">{label}</dt>
          <dd className="mt-1 text-xl font-black">{value}</dd>
        </div>
      ))}
    </dl>
  );
}
