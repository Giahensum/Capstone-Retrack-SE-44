import { useState } from 'react';
import { Star } from 'lucide-react';
import { useDepotQuery } from '../depotApi';
import { Pager, QueryState, inputClass } from './DepotUI';

const PAGE_SIZE = 10;

const SOURCE_TABS = [
  { id: 'ALL', label: 'Tất cả' },
  { id: 'SELLER', label: 'Người bán (Seller)' },
  { id: 'FACTORY', label: 'Nhà máy (Factory)' },
];

function Stars({ value }) {
  const count = Math.max(0, Math.min(5, Number(value) || 0));
  return (
    <span className="inline-flex items-center gap-0.5" aria-label={`${count} trên 5 sao`}>
      {[1, 2, 3, 4, 5].map((i) => (
        <Star
          key={i}
          size={15}
          className={i <= count ? 'fill-amber-400 text-amber-400' : 'text-gray-300'}
        />
      ))}
    </span>
  );
}

export default function DepotReviewsPanel() {
  const [source, setSource] = useState('ALL');
  const [rating, setRating] = useState('');
  const [page, setPage] = useState(1);

  const query = useDepotQuery('profile/reviews', {
    source,
    rating: rating || undefined,
    page,
    pageSize: PAGE_SIZE,
  });

  const summary = query.data?.summary;
  const reviews = query.data?.reviews;
  const items = reviews?.items ?? [];

  const tabCount = (id) => {
    if (!summary) return null;
    if (id === 'SELLER') return summary.sellerCount;
    if (id === 'FACTORY') return summary.factoryCount;
    return summary.totalCount;
  };

  return (
    <section className="mt-8 rounded-2xl border border-d-border-subtle bg-white p-5 md:p-8 space-y-6" aria-label="Đánh giá kho vựa">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-bold text-d-on-surface">Đánh giá từ Người bán &amp; Nhà máy</h2>
          <p className="mt-1 text-sm text-d-on-surface-variant">
            Tổng hợp toàn bộ đánh giá sao và nhận xét thực tế từ Seller (sau đơn thu gom) và Factory (sau đơn giao lô).
          </p>
        </div>
      </div>

      {summary && (
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
          <div className="rounded-xl border border-d-border-subtle bg-d-surface-accent/40 p-4">
            <p className="text-xs font-medium uppercase tracking-wide text-d-on-surface-variant">Tổng điểm đánh giá</p>
            <div className="mt-2 flex items-baseline gap-2">
              <span className="text-2xl font-bold text-d-on-surface">
                {summary.totalCount > 0 ? `${summary.averageRating} / 5` : 'Chưa có'}
              </span>
              {summary.totalCount > 0 && <Stars value={Math.round(summary.averageRating)} />}
            </div>
            <p className="mt-1 text-xs text-d-on-surface-variant">{summary.totalCount} lượt đánh giá</p>
          </div>

          <div className="rounded-xl border border-emerald-200 bg-emerald-50/50 p-4">
            <p className="text-xs font-medium uppercase tracking-wide text-emerald-800">Từ Người bán (Seller)</p>
            <div className="mt-2 flex items-baseline gap-2">
              <span className="text-2xl font-bold text-emerald-900">
                {summary.sellerCount > 0 ? `${summary.sellerAverageRating} / 5` : 'Chưa có'}
              </span>
              {summary.sellerCount > 0 && <Stars value={Math.round(summary.sellerAverageRating)} />}
            </div>
            <p className="mt-1 text-xs text-emerald-700">{summary.sellerCount} lượt đánh giá</p>
          </div>

          <div className="rounded-xl border border-blue-200 bg-blue-50/50 p-4">
            <p className="text-xs font-medium uppercase tracking-wide text-blue-800">Từ Nhà máy (Factory)</p>
            <div className="mt-2 flex items-baseline gap-2">
              <span className="text-2xl font-bold text-blue-900">
                {summary.factoryCount > 0 ? `${summary.factoryAverageRating} / 5` : 'Chưa có'}
              </span>
              {summary.factoryCount > 0 && <Stars value={Math.round(summary.factoryAverageRating)} />}
            </div>
            <p className="mt-1 text-xs text-blue-700">{summary.factoryCount} lượt đánh giá</p>
          </div>
        </div>
      )}

      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-d-border-subtle pb-4">
        <div className="flex flex-wrap gap-2" role="tablist" aria-label="Lọc theo nguồn đánh giá">
          {SOURCE_TABS.map((tab) => {
            const active = source === tab.id;
            const count = tabCount(tab.id);
            return (
              <button
                key={tab.id}
                type="button"
                role="tab"
                aria-selected={active}
                onClick={() => { setSource(tab.id); setPage(1); }}
                className={`rounded-full px-4 py-2 text-sm font-medium transition ${
                  active
                    ? 'bg-d-primary text-white shadow-sm'
                    : 'border border-d-border-subtle bg-white text-d-on-surface-variant hover:bg-d-surface-container'
                }`}
              >
                {tab.label}{count != null ? ` (${count})` : ''}
              </button>
            );
          })}
        </div>

        <label className="flex items-center gap-2 text-sm text-d-on-surface-variant">
          <span>Số sao</span>
          <select
            aria-label="Lọc theo số sao"
            className={`${inputClass} bg-white min-w-[150px]`}
            value={rating}
            onChange={(e) => { setRating(e.target.value); setPage(1); }}
          >
            <option value="">Tất cả số sao</option>
            <option value="5">5 sao</option>
            <option value="4">4 sao</option>
            <option value="3">3 sao</option>
            <option value="2">2 sao</option>
            <option value="1">1 sao</option>
          </select>
        </label>
      </div>

      <QueryState query={query}>
        {items.length === 0 ? (
          <div className="rounded-xl border border-dashed border-d-border-subtle p-8 text-center text-sm text-d-on-surface-variant">
            Chưa có đánh giá nào khớp bộ lọc hiện tại.
          </div>
        ) : (
          <ul className="divide-y divide-d-border-subtle">
            {items.map((item) => {
              const isFactory = item.source === 'FACTORY';
              const refLabel = isFactory
                ? `Lô ${item.referenceCode || `#${item.referenceId.slice(0, 8)}`}`
                : `Đơn thu gom #${item.referenceId.slice(0, 8)}`;
              return (
                <li key={`${item.source}-${item.id}`} className="py-4 first:pt-0 last:pb-0 space-y-2">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex flex-wrap items-center gap-2">
                      <span
                        className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-semibold ${
                          isFactory
                            ? 'border-blue-200 bg-blue-50 text-blue-700'
                            : 'border-emerald-200 bg-emerald-50 text-emerald-700'
                        }`}
                      >
                        {isFactory ? 'Nhà máy (Factory)' : 'Người bán (Seller)'}
                      </span>
                      <span className="font-semibold text-d-on-surface">{item.reviewerName || (isFactory ? 'Nhà máy đối tác' : 'Người bán')}</span>
                      <span className="text-xs text-d-on-surface-variant">· {refLabel}</span>
                    </div>
                    <time className="text-xs text-d-on-surface-variant" dateTime={item.createdAt}>
                      {new Date(item.createdAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}
                    </time>
                  </div>

                  <div className="flex items-center gap-2">
                    <Stars value={item.rating} />
                    <span className="text-sm font-semibold text-d-on-surface">{item.rating}/5</span>
                  </div>

                  <p className={`text-sm whitespace-pre-wrap [overflow-wrap:anywhere] ${item.comment ? 'text-d-on-surface' : 'italic text-d-on-surface-variant'}`}>
                    {item.comment || 'Không có nhận xét kèm theo.'}
                  </p>
                </li>
              );
            })}
          </ul>
        )}

        {reviews && reviews.totalCount > PAGE_SIZE && (
          <div className="pt-4 border-t border-d-border-subtle">
            <Pager page={page} setPage={setPage} total={reviews.totalCount} size={PAGE_SIZE} />
          </div>
        )}
      </QueryState>
    </section>
  );
}
