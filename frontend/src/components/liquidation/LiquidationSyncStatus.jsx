import { RefreshCw } from 'lucide-react';

export default function LiquidationSyncStatus({ query }) {
  return <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-d-on-surface-variant">
    <p>{query.isError ? 'Chưa đồng bộ được dữ liệu mới. Kiểm tra kết nối hoặc thử lại.' : 'Tự cập nhật khi đang mở màn hình.'}
      {query.dataUpdatedAt > 0 && <> Cập nhật lúc <time dateTime={new Date(query.dataUpdatedAt).toISOString()}>{new Date(query.dataUpdatedAt).toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</time>.</>}</p>
    <button type="button" disabled={query.isFetching} onClick={() => query.refetch()} className="inline-flex min-h-11 items-center gap-1.5 rounded-full px-3 font-semibold text-d-primary disabled:opacity-50"><RefreshCw size={14} className={query.isFetching ? 'animate-spin' : ''} aria-hidden="true" />Làm mới trạng thái</button>
  </div>;
}
