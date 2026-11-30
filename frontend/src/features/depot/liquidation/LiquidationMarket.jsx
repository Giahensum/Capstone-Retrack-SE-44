import { useSearchParams } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { useLiquidationEsignReturn } from '@/features/esign/LiquidationEsign';
import { Page } from '@/features/depot/components/DepotUI';
import { useLiquidationScope } from './liquidationApi';
import LiquidationV2List from './v2/LiquidationV2List';

const views = {
  OPEN: { label: 'Tìm lô', empty: 'Chưa có phiên phù hợp. Hãy thử tìm theo tên hoặc khu vực.',
 },
  PURCHASES: { label: 'Đang mua', empty: 'Kho đang chọn chưa có lô trúng chờ thanh toán, nhận hàng hoặc ghi sổ nhập kho.' },
  HISTORY: { label: 'Lịch sử', empty: 'Kho đang chọn chưa có lô đã nhập kho hoặc phiên đã kết thúc từng tham gia.',
 },
};

export default function LiquidationMarket() {
  const { depotId } = useLiquidationScope();
  const client = useQueryClient();
  // DocuSign đưa người ký quay lại trang này (view=PURCHASES&campaignId=...): đọc lại trạng thái ký rồi tải lại thỏa thuận.
  useLiquidationEsignReturn(() => client.invalidateQueries({ queryKey: ['liquidation-v2'] }), depotId ?? null);
  const [params, setParams] = useSearchParams();
  const requestedView = params.get('view');
  const view = Object.hasOwn(views, requestedView) ? requestedView : 'OPEN';
  function changeView(nextView) {
    setParams(previous => {
      const next = new URLSearchParams(previous);
      next.set('view', nextView);
      next.delete('lotId');
      next.delete('campaignId');
      return next;
    });
  }
  return <Page title="Lô lớn mua vào" description="Tìm phiên trả giá, theo dõi hạng mục trúng và tra lại giao dịch đã kết thúc của kho.">
    <div role="group" aria-label="Danh sách lô lớn" className="flex flex-wrap gap-2 border-b border-d-border-subtle">
      {Object.entries(views).map(([key, item]) =>
        <button key={key} type="button" aria-pressed={view === key} onClick={() => changeView(key)}
          className={`min-h-11 rounded-t-xl px-4 py-3 font-semibold ${view === key ? 'bg-d-surface-accent text-d-primary' : 'text-d-on-surface-variant'}`}>
          {item.label}
        </button>)}
    </div>
    <LiquidationV2List key={`${depotId}-${view}`} view={view} />
  </Page>;
}
