import { Send, Truck, Scale, Handshake, Banknote } from 'lucide-react';
import { Steps } from '@/components/liquidation/LiquidationUI';
import { buttonClass } from './DepotUI';

const stages = [
  ['send', 'Gửi lô', Send], ['delivery', 'Giao hàng', Truck],
  ['quality', 'Cân / KCS', Scale], ['price', 'Chốt giá', Handshake],
  ['payment', 'Nhận tiền', Banknote],
];

export default function BatchProgress({ progress, statusLabel, onAction }) {
  return <section aria-label="Tiến độ lô xuất" className="space-y-4">
    <Steps compact steps={stages.map(([key, label, icon], i) => ({ key, label, icon, state: progress.states[i] }))} />
    <div className={`rounded-xl p-4 space-y-2 ${progress.stopped ? 'border border-d-border-subtle bg-d-surface-container' : 'bg-d-surface-accent'}`}>
      <p className="font-bold text-d-primary">{statusLabel}</p>
      <p className="text-sm">{progress.message}</p>
      {progress.action && <button type="button" className={buttonClass} onClick={() => onAction(progress.action.target)}>{progress.action.label}</button>}
    </div>
  </section>;
}
