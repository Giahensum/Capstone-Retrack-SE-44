import { useEffect, useState } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import toast from 'react-hot-toast';
import { Link } from 'react-router-dom';
import { Eye, Lock, LockOpen, ShieldCheck } from 'lucide-react';
import AdminLayout from '@/components/layout/AdminLayout';
import { apiErrorMessage } from '../api';
import {
  Avatar, Badge, Button, ConfirmModal, DataTable, DetailList, EmptyState, ErrorState, IconAction, LoadingState, Notice,
  PageHeader, Pagination, Panel, SearchBox, StatCard, Td, Th, inputClass,
} from '../components/AdminUI';
import DirectoryDrawer, { DrawerSection } from './DirectoryDrawer';
import { directoryParams, formatDay, lastPage, ownerStatusImpact, verificationMeta } from './directoryView';

const PAGE_SIZE = 10;
const EMPTY_FILTERS = { search: '', verification: '', subscription: '', ownerStatus: '', page: 1 };

const VERIFICATION_OPTIONS = [['', 'Mọi trạng thái xác minh'], ['APPROVED', 'Đã xác minh'], ['SUBMITTED', 'Chờ duyệt'], ['REJECTED', 'Cần bổ sung'], ['UNVERIFIED', 'Chưa xác minh']];
const OWNER_OPTIONS = [['', 'Mọi tài khoản chủ'], ['ACTIVE', 'Đang hoạt động'], ['LOCKED', 'Đã khóa']];

function useDebounced(value, delay = 350) {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return debounced;
}

function FilterSelect({ label, value, onChange, options }) {
  return (
    <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)} className={`${inputClass} w-full cursor-pointer sm:w-auto`}>
      {options.map(([key, text]) => <option key={key} value={key}>{text}</option>)}
    </select>
  );
}

export function VerificationBadge({ status }) {
  const meta = verificationMeta(status);
  return <Badge tone={meta.tone}>{meta.label}</Badge>;
}

export function AccountBadge({ active }) {
  return <Badge tone={active ? 'primary' : 'red'} icon={active ? LockOpen : Lock}>{active ? 'Hoạt động' : 'Đã khóa'}</Badge>;
}

/** Khung chung cho hai trang danh bạ: số liệu, bộ lọc, bảng, ngăn chi tiết và khóa/mở tài khoản chủ. */
export default function DirectoryScreen({
  kind, api, icon, title, description, crumb, searchPlaceholder, emptyTitle, extraFilters = [], stats, notice, columns, renderRow, renderDetail,
}) {
  const client = useQueryClient();
  const [filters, setFilters] = useState(EMPTY_FILTERS);
  const [selected, setSelected] = useState(null);
  const [confirming, setConfirming] = useState(null);
  const search = useDebounced(filters.search);
  const params = directoryParams({ ...filters, search }, PAGE_SIZE);
  const place = kind === 'depot' ? 'kho' : 'nhà máy';
  const key = ['admin', 'directory', kind];

  const summary = useQuery({ queryKey: [...key, 'summary'], queryFn: api.summary });
  const list = useQuery({ queryKey: [...key, 'list', params], queryFn: () => api.list(params), placeholderData: keepPreviousData });
  const detail = useQuery({ queryKey: [...key, 'detail', selected], queryFn: () => api.detail(selected), enabled: !!selected });

  const rows = list.data?.items ?? [];
  const total = list.data?.totalCount ?? 0;
  const filtered = Boolean(filters.search || filters.verification || filters.subscription || filters.ownerStatus);

  // Sau khi khóa/mở, trang đang xem có thể không còn dòng nào theo bộ lọc.
  useEffect(() => {
    if (list.data && !list.isPlaceholderData && filters.page > lastPage(total, PAGE_SIZE))
      setFilters((f) => ({ ...f, page: lastPage(total, PAGE_SIZE) }));
  }, [list.data, list.isPlaceholderData, filters.page, total]);

  const change = (patch) => setFilters((f) => ({ ...f, page: 1, ...patch }));

  const status = useMutation({
    mutationFn: ({ id, isActive }) => api.setOwnerActive(id, isActive),
    onSuccess: (res) => {
      toast.success(res.message || 'Đã cập nhật tài khoản.');
      setConfirming(null);
      client.invalidateQueries({ queryKey: ['admin', 'directory'] });
      client.invalidateQueries({ queryKey: ['admin', 'users'] });
      client.invalidateQueries({ queryKey: ['admin', 'audit-logs'] });
    },
    onError: (error) => toast.error(apiErrorMessage(error, 'Không thể cập nhật tài khoản.')),
  });

  const data = detail.data;
  const locking = confirming?.owner.isActive;

  return (
    <AdminLayout crumb={crumb}>
      <div className="flex w-full min-w-0 flex-col gap-6 p-4 md:p-6">
        <PageHeader icon={icon} title={title} description={description} />

        {summary.isError ? (
          <ErrorState onRetry={() => summary.refetch()}>{apiErrorMessage(summary.error, 'Không tải được số liệu tổng.')}</ErrorState>
        ) : (
          <section aria-label="Số liệu tổng" className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {stats(summary.data).map((s) => <StatCard key={s.label} {...s} loading={summary.isLoading} value={summary.data ? s.value : '—'} />)}
          </section>
        )}
        {summary.data && notice?.(summary.data)}

        <Panel
          toolbar={(
            <>
              <SearchBox className="w-full sm:w-72" placeholder={searchPlaceholder} value={filters.search} onChange={(e) => change({ search: e.target.value.slice(0, 100) })} />
              <FilterSelect label="Lọc theo xác minh" value={filters.verification} onChange={(v) => change({ verification: v })} options={VERIFICATION_OPTIONS} />
              {extraFilters.map((x) => <FilterSelect key={x.key} label={x.label} value={filters[x.key]} onChange={(v) => change({ [x.key]: v })} options={x.options} />)}
              <FilterSelect label="Lọc theo tài khoản chủ" value={filters.ownerStatus} onChange={(v) => change({ ownerStatus: v })} options={OWNER_OPTIONS} />
              {filtered && <Button variant="ghost" size="sm" onClick={() => setFilters(EMPTY_FILTERS)}>Xóa lọc</Button>}
            </>
          )}
        >
          {list.isLoading ? <LoadingState />
            : list.isError ? <div className="p-4"><ErrorState onRetry={() => list.refetch()}>{apiErrorMessage(list.error, `Không tải được danh sách ${place}.`)}</ErrorState></div>
              : rows.length === 0 ? (
                <EmptyState icon={icon} title={filtered ? 'Không có kết quả phù hợp' : emptyTitle}
                  description={filtered ? 'Thử đổi từ khóa hoặc bỏ bớt bộ lọc.' : 'Dữ liệu sẽ xuất hiện khi có hồ sơ được tạo trên hệ thống.'}
                  action={filtered && <Button variant="secondary" size="sm" onClick={() => setFilters(EMPTY_FILTERS)}>Xóa bộ lọc</Button>} />
              ) : (
                <div aria-busy={list.isFetching} className={list.isPlaceholderData ? 'opacity-60' : undefined}>
                  <DataTable minWidth={940} head={<>{columns.map((c) => <Th key={c}>{c}</Th>)}<Th className="text-center">Chi tiết</Th></>}>
                    {rows.map((row) => (
                      <tr key={row.id} className="cursor-pointer align-top transition-colors hover:bg-d-surface-accent/40" onClick={() => setSelected(row.id)}>
                        <Td>
                          <div className="flex items-start gap-3">
                            <Avatar name={row.name} />
                            <div className="min-w-0 max-w-64">
                              <p className="break-words font-semibold">{row.name}</p>
                              <p className="line-clamp-2 text-xs text-d-on-surface-variant">{row.address}</p>
                            </div>
                          </div>
                        </Td>
                        <Td><p className="font-medium">{row.ownerName}</p><p className="text-xs text-d-on-surface-variant">{row.ownerPhone || '—'}</p></Td>
                        <Td><VerificationBadge status={row.verificationStatus} /></Td>
                        {renderRow(row)}
                        <Td><AccountBadge active={row.ownerIsActive} /></Td>
                        <Td><div className="flex justify-center"><IconAction icon={Eye} title={`Xem chi tiết ${row.name}`} onClick={(e) => { e.stopPropagation(); setSelected(row.id); }} /></div></Td>
                      </tr>
                    ))}
                  </DataTable>
                </div>
              )}
          {total > 0 && <Pagination page={filters.page} pageSize={PAGE_SIZE} totalCount={total} onPageChange={(page) => setFilters((f) => ({ ...f, page }))} />}
        </Panel>
      </div>

      {selected && (
        <DirectoryDrawer icon={icon} title={data?.name ?? `Chi tiết ${place}`} subtitle={data?.address} onClose={() => setSelected(null)}
          footer={data && (
            <Button className="w-full" variant={data.owner.isActive ? 'danger' : 'primary'} icon={data.owner.isActive ? Lock : LockOpen} onClick={() => setConfirming(data)}>
              {data.owner.isActive ? `Khóa tài khoản chủ ${place}` : `Mở khóa tài khoản chủ ${place}`}
            </Button>
          )}>
          {detail.isLoading && <LoadingState />}
          {detail.isError && <ErrorState onRetry={() => detail.refetch()}>{apiErrorMessage(detail.error, `Không tải được chi tiết ${place}.`)}</ErrorState>}
          {data && (
            <>
              {!data.owner.isActive && <Notice tone="red" icon={Lock}>Tài khoản chủ đang bị khóa.</Notice>}
              <DrawerSection title="Chủ sở hữu" action={<AccountBadge active={data.owner.isActive} />}>
                <DetailList rows={[
                  { label: 'Họ tên', value: data.owner.fullName }, { label: 'Số điện thoại', value: data.owner.phone || '—' },
                  { label: 'Email', value: data.owner.email }, { label: 'Ngày tạo tài khoản', value: formatDay(data.owner.createdAt) },
                ]} />
              </DrawerSection>
              <DrawerSection icon={ShieldCheck} title="Xác minh hồ sơ" action={<VerificationBadge status={data.verification.status} />}>
                <DetailList rows={[
                  { label: 'Ngày nộp', value: formatDay(data.verification.submittedAt) }, { label: 'Ngày xét duyệt', value: formatDay(data.verification.reviewedAt) },
                  { label: 'Người xét duyệt', value: data.verification.reviewedByName ?? '—' }, { label: 'Ghi chú / lý do', value: data.verification.reason || '—' },
                ]} />
                {data.verification.status === 'SUBMITTED' && (
                  <Link to={`/admin/verifications?type=${kind}`} className="mt-3 inline-block text-sm font-semibold text-d-primary underline-offset-4 hover:underline">Mở Trung tâm xác minh</Link>
                )}
              </DrawerSection>
              {renderDetail(data)}
              {data.otherSites.length > 0 && (
                <DrawerSection title={`Cùng chủ sở hữu (${data.otherSites.length})`}>
                  <ul className="flex flex-col gap-1.5">
                    {data.otherSites.map((s) => (
                      <li key={s.id}><button type="button" className="text-left text-sm font-semibold text-d-primary underline-offset-4 hover:underline" onClick={() => setSelected(s.id)}>{s.name}</button></li>
                    ))}
                  </ul>
                </DrawerSection>
              )}
            </>
          )}
        </DirectoryDrawer>
      )}

      {confirming && (
        <ConfirmModal icon={locking ? Lock : LockOpen} tone={locking ? 'red' : 'primary'} busy={status.isPending}
          title={locking ? `Khóa tài khoản chủ ${place}?` : `Mở khóa tài khoản chủ ${place}?`}
          description={`${confirming.name} · ${confirming.owner.fullName} (${confirming.owner.email})`}
          confirmLabel={locking ? 'Khóa tài khoản' : 'Mở khóa'} cancelLabel="Hủy"
          onCancel={() => setConfirming(null)}
          onConfirm={() => status.mutate({ id: confirming.id, isActive: !confirming.owner.isActive })}>
          <ul className="list-disc space-y-1.5 pl-5 text-sm text-d-on-surface">
            {ownerStatusImpact(kind, confirming).map((line) => <li key={line}>{line}</li>)}
          </ul>
        </ConfirmModal>
      )}
    </AdminLayout>
  );
}
