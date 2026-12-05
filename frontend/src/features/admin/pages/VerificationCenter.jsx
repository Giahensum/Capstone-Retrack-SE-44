import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { CheckCircle2, ChevronRight, Clock, Factory, FileStack, Info, Paperclip, RotateCcw, ShieldCheck, Warehouse } from 'lucide-react';
import AdminLayout from '@/components/layout/AdminLayout';
import { UnderlineTabs } from '@/components/ui/kit';
import { Avatar, EmptyState, ErrorState, FilterTabs, LoadingState, Notice, PageHeader, Pagination, SearchBox, StatCard } from '../components/AdminUI';
import VerificationDetail, { StatusBadges } from '../verification/VerificationDetail';
import { verificationApi, verificationError } from '../verification/verificationApi';
import { TYPES, emptyMessage, formatDateTime, parseType, waitingLabel } from '../verification/verificationRules';

const PAGE_SIZE = 12;
const STATUS_TABS = [
  { key: 'SUBMITTED', label: 'Chờ duyệt', count: 'pending' },
  { key: 'APPROVED', label: 'Đã duyệt', count: 'approved' },
  { key: 'REJECTED', label: 'Cần bổ sung', count: 'rejected' },
  { key: '', label: 'Tất cả', count: 'total' },
];

const useSummary = (type) => useQuery({ queryKey: ['admin', 'verifications', type, 'summary'], queryFn: () => verificationApi.summary(type) });

function SubmissionCard({ item, onOpen }) {
  return (
    <li className="min-w-0">
      <button type="button" onClick={onOpen} aria-label={`Xem chi tiết hồ sơ ${item.name}`}
        className="group flex h-full w-full flex-col gap-3 rounded-2xl border border-d-border-subtle bg-white p-4 text-left shadow-sm outline-none transition hover:-translate-y-0.5 hover:border-d-primary/40 hover:shadow-md focus-visible:ring-2 focus-visible:ring-d-primary/40">
        <span className="flex w-full items-start gap-3">
          <Avatar name={item.name} size={44} />
          <span className="min-w-0 flex-1">
            <span className="block break-words font-bold text-d-on-surface">{item.name}</span>
            <span className="mt-0.5 line-clamp-2 break-words text-sm text-d-on-surface-variant">{item.address || 'Chưa cung cấp địa chỉ'}</span>
          </span>
          <ChevronRight size={18} className="mt-1 shrink-0 text-d-outline transition group-hover:translate-x-1 group-hover:text-d-primary" aria-hidden="true" />
        </span>
        <span className="flex flex-wrap gap-x-4 gap-y-1 text-sm text-d-on-surface-variant">
          <span>MST: <strong className="text-d-on-surface">{item.taxCode || 'Chưa cung cấp'}</strong></span>
          <span>SĐT: <strong className="text-d-on-surface">{item.phone || 'Chưa cung cấp'}</strong></span>
        </span>
        <span className="mt-auto flex w-full flex-wrap items-center gap-2 border-t border-d-border-subtle pt-3 text-xs text-d-on-surface-variant">
          <StatusBadges item={item} />
          <span className="inline-flex items-center gap-1"><Paperclip size={13} aria-hidden="true" />{item.fileCount} tệp</span>
          <span className="inline-flex items-center gap-1"><Clock size={13} aria-hidden="true" />Nộp {formatDateTime(item.submittedAt)}</span>
          {item.status === 'SUBMITTED' && <span className="font-semibold">{waitingLabel(item.submittedAt)}</span>}
        </span>
      </button>
    </li>
  );
}

function VerificationQueue({ type, summary }) {
  const [status, setStatus] = useState('SUBMITTED');
  const [page, setPage] = useState(1);
  const [text, setText] = useState('');
  const [search, setSearch] = useState('');
  const [selected, setSelected] = useState(null);

  useEffect(() => {
    const timer = setTimeout(() => { setSearch(text.trim()); }, 350);
    return () => clearTimeout(timer);
  }, [text]);
  useEffect(() => { setPage(1); }, [search]);

  const query = useQuery({
    queryKey: ['admin', 'verifications', type, 'list', status, search, page],
    queryFn: () => verificationApi.list(type, { page, pageSize: PAGE_SIZE, status, search }),
  });
  // Sau khi xử lý hồ sơ cuối của một trang thì lùi về trang còn dữ liệu.
  useEffect(() => {
    if (query.data && !query.data.items.length && page > 1) setPage(Math.max(1, Math.ceil(query.data.totalCount / PAGE_SIZE)));
  }, [query.data, page]);

  const counts = summary.data;
  const value = (key) => counts?.[key] ?? '—';
  const empty = emptyMessage(status, search);

  return (
    <>
      <section className="grid grid-cols-1 gap-4 min-[480px]:grid-cols-2 xl:grid-cols-4" aria-label={`Số liệu hồ sơ ${TYPES[type].noun}`}>
        <StatCard label="Chờ duyệt" icon={Clock} tone="amber" loading={summary.isPending} value={value('pending')} hint={counts ? `${counts.overdue} hồ sơ chờ lâu (quá 3 ngày)` : undefined} />
        <StatCard label="Đã duyệt" icon={CheckCircle2} tone="primary" loading={summary.isPending} value={value('approved')} />
        <StatCard label="Cần bổ sung" icon={RotateCcw} tone="red" loading={summary.isPending} value={value('rejected')} />
        <StatCard label="Tổng hồ sơ" icon={FileStack} tone="blue" loading={summary.isPending} value={value('total')} hint={type === 'depot' ? 'Tính theo từng lượt nộp' : 'Nhà máy đã nộp hồ sơ'} />
      </section>
      {summary.isError && <ErrorState onRetry={() => summary.refetch()}>{verificationError(summary.error, 'Không tải được số liệu tổng hợp.')}</ErrorState>}

      <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
        <FilterTabs value={status} onChange={(key) => { setStatus(key); setPage(1); }}
          tabs={STATUS_TABS.map((tab) => ({ key: tab.key, label: counts ? `${tab.label} (${counts[tab.count]})` : tab.label }))} />
        <SearchBox className="w-full lg:w-80" value={text} onChange={(e) => setText(e.target.value.slice(0, 255))} placeholder="Tìm theo tên hoặc mã số thuế" />
      </div>

      {query.isPending ? <LoadingState>Đang tải hồ sơ…</LoadingState>
        : query.isError ? <ErrorState onRetry={() => query.refetch()}>{verificationError(query.error, 'Không tải được danh sách hồ sơ.')}</ErrorState>
          : !query.data.items.length ? (
            <div className="rounded-2xl border border-dashed border-d-outline-variant bg-white">
              <EmptyState icon={status === 'SUBMITTED' && !search ? ShieldCheck : undefined} title={empty.title} description={empty.description} />
            </div>
          ) : (
            <div className="space-y-4">
              <ul className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
                {query.data.items.map((item) => <SubmissionCard key={item.id} item={item} onOpen={() => setSelected(item)} />)}
              </ul>
              <div className="overflow-hidden rounded-2xl border border-d-border-subtle">
                <Pagination page={page} pageSize={PAGE_SIZE} totalCount={query.data.totalCount} onPageChange={setPage} />
              </div>
            </div>
          )}

      {selected && <VerificationDetail key={selected.id} initialItem={selected} onClose={() => setSelected(null)} />}
    </>
  );
}

export default function VerificationCenter() {
  const [params, setParams] = useSearchParams();
  const type = parseType(params.get('type'));
  const summaries = { depot: useSummary('depot'), factory: useSummary('factory') };
  const tabs = Object.entries(TYPES).map(([key, meta]) => {
    const pending = summaries[key].data?.pending;
    return { key, icon: key === 'depot' ? Warehouse : Factory, label: pending > 0 ? `${meta.label} (${pending} chờ duyệt)` : meta.label };
  });

  return (
    <AdminLayout crumb="Xác minh hồ sơ">
      <div className="flex w-full flex-col gap-6 p-4 md:p-6">
        <PageHeader icon={ShieldCheck} title="Trung tâm xác minh" description="Đối soát giấy tờ của kho vựa và nhà máy trước khi mở giao dịch mới." />
        <Notice tone="blue" icon={Info}>Mọi quyết định được lưu cùng thời gian và người duyệt.</Notice>
        <UnderlineTabs tabs={tabs} value={type} onChange={(key) => setParams({ type: key })} />
        <VerificationQueue key={type} type={type} summary={summaries[type]} />
      </div>
    </AdminLayout>
  );
}
