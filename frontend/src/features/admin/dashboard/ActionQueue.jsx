import { Link } from 'react-router-dom';
import { ArrowRight, Banknote, CheckCircle2, Factory, FileCheck2, Flag, ListTodo, RotateCcw, Warehouse } from 'lucide-react';
import { Badge, EmptyState, ErrorState, LoadingState, Panel, TONES } from '../components/AdminUI';
import { buildQueueItems } from './dashboardLogic';

const STYLE = {
  depotVerifications: { icon: Warehouse, tone: 'teal' },
  factoryVerifications: { icon: Factory, tone: 'primary' },
  subscriptionOrders: { icon: FileCheck2, tone: 'blue' },
  refundsRequested: { icon: RotateCcw, tone: 'amber' },
  refundsAwaitingTransfer: { icon: Banknote, tone: 'amber' },
  liquidationDisputes: { icon: Flag, tone: 'red' },
};

/** Khối "Cần xử lý ngay". Chưa tải được thì báo lỗi, không suy diễn là hết việc. */
export default function ActionQueue({ queue, loading, error, onRetry }) {
  const items = buildQueueItems(queue);
  return (
    <Panel icon={ListTodo} title="Cần xử lý ngay" toolbar={queue && queue.total > 0 ? <Badge tone="amber">{queue.total.toLocaleString('vi-VN')} việc đang chờ</Badge> : null}>
      {loading ? <LoadingState>Đang tải hàng đợi xử lý…</LoadingState>
        : !queue ? <div className="p-5"><ErrorState onRetry={onRetry}>{error ?? 'Không tải được hàng đợi xử lý.'}</ErrorState></div>
          : items.length === 0 ? <EmptyState icon={CheckCircle2} title="Không có việc tồn đọng" description="Hồ sơ, đơn gói, yêu cầu hoàn tiền và báo bỏ mua đều đã được xử lý." />
            : (
              <ul className="grid grid-cols-1 gap-3 p-4 sm:grid-cols-2 sm:p-5 xl:grid-cols-3">
                {items.map((item) => {
                  const { icon: Icon, tone } = STYLE[item.key];
                  return (
                    <li key={item.key} className="min-w-0">
                      <Link to={item.to} className="group flex h-full items-start gap-3.5 rounded-2xl border border-d-border-subtle bg-white p-4 outline-none transition hover:border-d-primary/40 hover:shadow-md focus-visible:ring-2 focus-visible:ring-d-primary/30">
                        <span className={`flex size-11 shrink-0 items-center justify-center rounded-xl ${TONES[tone].chip}`}><Icon size={21} aria-hidden="true" /></span>
                        <span className="min-w-0 flex-1">
                          <span className="block text-2xl font-black leading-none text-d-on-surface">{item.count.toLocaleString('vi-VN')}</span>
                          <span className="mt-1.5 block text-sm font-bold text-d-on-surface">{item.title}</span>
                          <span className="mt-0.5 block text-xs text-d-on-surface-variant">{item.description}</span>
                        </span>
                        <ArrowRight size={17} aria-hidden="true" className="mt-1 shrink-0 text-d-outline transition group-hover:translate-x-1 group-hover:text-d-primary" />
                      </Link>
                    </li>
                  );
                })}
              </ul>
            )}
    </Panel>
  );
}
