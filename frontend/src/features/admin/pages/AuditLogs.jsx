import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Clock, Download, Eye, Filter, RotateCcw, ScrollText, User } from 'lucide-react';
import toast from 'react-hot-toast';
import AdminLayout from '@/components/layout/AdminLayout';
import { formatDate, ROLE_LABEL } from '@/lib/utils';
import {
  PageHeader, Panel, SearchBox, Field, DataTable, Th, Td, TableMessage, Badge, Pagination, Button, EmptyState, ErrorState, LoadingState, Notice, inputClass,
} from '../components/AdminUI';
import { auditApi, auditErrorMessage, saveBlob } from '../audit/auditApi';
import {
  EMPTY_FILTERS, actionLabel, actionTone, actionsFor, buildParams, dateRangeError, entityLabel, summarize,
} from '../audit/auditHelpers';
import AuditDetailDrawer from '../audit/AuditDetailDrawer';

const PAGE_SIZE = 20;
const MAX_EXPORT = 5000;

export default function AuditLogs() {
  const queryClient = useQueryClient();
  const [filters, setFilters] = useState(EMPTY_FILTERS);
  const [searchText, setSearchText] = useState('');
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState(null);

  // Chờ người dùng gõ xong mới tìm.
  useEffect(() => {
    const timer = setTimeout(() => {
      const search = searchText.trim();
      setFilters((f) => {
        if (f.search === search) return f;
        setPage(1);
        return { ...f, search };
      });
    }, 400);
    return () => clearTimeout(timer);
  }, [searchText]);

  const rangeError = dateRangeError(filters.from, filters.to);
  const params = buildParams(filters);

  const options = useQuery({ queryKey: ['admin', 'audit-logs', 'options'], queryFn: auditApi.getAuditOptions });
  const logs = useQuery({
    queryKey: ['admin', 'audit-logs', 'list', params, page],
    queryFn: () => auditApi.getAuditLogs({ ...params, page, pageSize: PAGE_SIZE }),
    placeholderData: (prev) => prev,
    enabled: !rangeError,
  });
  const items = rangeError ? [] : logs.data?.items ?? [];
  const total = rangeError ? 0 : logs.data?.totalCount ?? 0;
  const loading = !rangeError && logs.isLoading;
  const failed = !rangeError && logs.isError;
  const hasFilters = Object.keys(params).length > 0 || searchText !== '';
  // Chưa cập nhật theo từ khóa vừa gõ thì chưa cho xuất, tránh file khác với bảng đang xem.
  const stale = searchText.trim() !== filters.search || logs.isPlaceholderData;

  const exporting = useMutation({
    mutationFn: () => auditApi.exportCsv(params),
    onSuccess: (file) => {
      saveBlob(file.blob, file.fileName);
      toast.success(file.truncated ? `Đã xuất ${file.rowCount} dòng mới nhất. Hãy thu hẹp bộ lọc để lấy phần còn lại.` : `Đã xuất ${file.rowCount} dòng.`);
      queryClient.invalidateQueries({ queryKey: ['admin', 'audit-logs'] });
    },
    onError: async (error) => toast.error(await auditErrorMessage(error, 'Không xuất được file CSV.')),
  });

  const change = (patch) => { setFilters((f) => ({ ...f, ...patch })); setPage(1); };
  const changeEntity = (entityName) => change({
    entityName,
    action: !filters.action || actionsFor(options.data, entityName).includes(filters.action) ? filters.action : '',
  });
  const reset = () => { setFilters(EMPTY_FILTERS); setSearchText(''); setPage(1); };

  return (
    <AdminLayout crumb="Audit logs">
      <div className="flex w-full min-w-0 flex-col gap-6 p-4 md:p-6">
        <PageHeader icon={ScrollText} title="Audit Logs" description="Lịch sử thao tác trên hệ thống: ai làm gì, lúc nào, dữ liệu thay đổi ra sao.">
          <Button icon={Download} loading={exporting.isPending} disabled={!!rangeError || stale || failed || total === 0} onClick={() => exporting.mutate()}>Xuất CSV</Button>
        </PageHeader>

        <Panel icon={Filter} title="Bộ lọc" toolbar={<Button variant="ghost" size="sm" icon={RotateCcw} onClick={reset} disabled={!hasFilters}>Xóa bộ lọc</Button>}>
          <div className="flex flex-col gap-4 p-4 md:p-5">
            <SearchBox value={searchText} onChange={(e) => setSearchText(e.target.value.slice(0, 100))} placeholder="Tìm trong dữ liệu cũ hoặc mới" />
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-5">
              <Field label="Đối tượng">
                <select className={inputClass} value={filters.entityName} onChange={(e) => changeEntity(e.target.value)}>
                  <option value="">Tất cả đối tượng</option>
                  {options.data?.entities.map((e) => <option key={e.name} value={e.name}>{entityLabel(e.name)} ({e.name})</option>)}
                </select>
              </Field>
              <Field label="Hành động">
                <select className={inputClass} value={filters.action} onChange={(e) => change({ action: e.target.value })}>
                  <option value="">Tất cả hành động</option>
                  {actionsFor(options.data, filters.entityName).map((a) => <option key={a} value={a}>{actionLabel(a)}</option>)}
                </select>
              </Field>
              <Field label="Người thực hiện">
                <select className={inputClass} value={filters.userId} onChange={(e) => change({ userId: e.target.value })}>
                  <option value="">Tất cả mọi người</option>
                  {options.data?.actors.map((u) => <option key={u.id} value={u.id}>{u.name} ({ROLE_LABEL[u.role] ?? u.role})</option>)}
                </select>
              </Field>
              <Field label="Từ ngày">
                <input type="date" className={inputClass} value={filters.from} max={filters.to || undefined} onChange={(e) => change({ from: e.target.value })} />
              </Field>
              <Field label="Đến ngày" error={rangeError || undefined}>
                <input type="date" className={inputClass} value={filters.to} min={filters.from || undefined} onChange={(e) => change({ to: e.target.value })} />
              </Field>
            </div>
            {options.isError && <ErrorState onRetry={() => options.refetch()}>Không tải được danh sách đối tượng và người thực hiện.</ErrorState>}
          </div>
        </Panel>

        {!rangeError && logs.data?.searchTruncated && <Notice tone="amber">Từ khóa khớp quá nhiều dòng nên chỉ đối chiếu phần mới nhất. Hãy thu hẹp khoảng ngày hoặc thêm bộ lọc.</Notice>}
        {total > MAX_EXPORT && <Notice tone="blue">Mỗi lần xuất CSV chỉ gồm {MAX_EXPORT.toLocaleString('vi-VN')} dòng mới nhất theo bộ lọc.</Notice>}

        <Panel icon={ScrollText} title={`Nhật ký${logs.data && !rangeError ? ` (${total.toLocaleString('vi-VN')})` : ''}`}>
          {rangeError ? (
            <EmptyState icon={Filter} title="Khoảng ngày chưa hợp lệ" description={rangeError} />
          ) : failed ? (
            <div className="p-5"><ErrorState onRetry={() => logs.refetch()}>{logs.error?.response?.data?.message ?? 'Không tải được nhật ký.'}</ErrorState></div>
          ) : loading ? (
            <LoadingState>Đang tải nhật ký…</LoadingState>
          ) : items.length === 0 && page === 1 ? (
            <EmptyState icon={ScrollText} title={hasFilters ? 'Không có nhật ký phù hợp' : 'Chưa có nhật ký nào'}
              description={hasFilters ? 'Thử đổi bộ lọc hoặc từ khóa.' : 'Các thao tác trên hệ thống sẽ xuất hiện ở đây.'}
              action={hasFilters ? <Button variant="secondary" size="sm" onClick={reset}>Xóa bộ lọc</Button> : undefined} />
          ) : (
            <>
              <DataTable minWidth={900} head={<><Th>Thời gian</Th><Th>Người thực hiện</Th><Th>Hành động</Th><Th>Đối tượng</Th><Th>Tóm tắt</Th><Th><span className="sr-only">Chi tiết</span></Th></>}>
                <TableMessage cols={6} empty={items.length === 0} icon={ScrollText}>Trang này không còn dữ liệu.</TableMessage>
                {items.map((log) => (
                  <tr key={log.id} className="align-top transition-colors hover:bg-d-surface-accent/40">
                    <Td className="whitespace-nowrap text-d-on-surface-variant"><span className="inline-flex items-center gap-1.5"><Clock size={13} aria-hidden="true" />{formatDate(log.createdAt)}</span></Td>
                    <Td><span className="inline-flex items-center gap-1.5 font-semibold"><User size={13} className="shrink-0 text-d-on-surface-variant" aria-hidden="true" />{log.userName ?? 'Hệ thống'}</span></Td>
                    <Td><Badge tone={actionTone(log.action)}>{actionLabel(log.action)}</Badge></Td>
                    <Td><span className="block font-semibold">{entityLabel(log.entityName)}</span>{log.entityId && <span className="block text-xs text-d-on-surface-variant" title={log.entityId}>#{log.entityId.slice(-8)}</span>}</Td>
                    <Td className="max-w-xs text-d-on-surface-variant"><span className="line-clamp-2 break-all">{summarize(log)}</span></Td>
                    <Td><Button variant="soft" size="sm" icon={Eye} onClick={() => setSelected(log)} aria-label={`Xem chi tiết: ${actionLabel(log.action)} lúc ${formatDate(log.createdAt)}`}>Xem</Button></Td>
                  </tr>
                ))}
              </DataTable>
              <Pagination page={page} pageSize={PAGE_SIZE} totalCount={total} onPageChange={setPage} />
            </>
          )}
        </Panel>
      </div>
      {selected && <AuditDetailDrawer log={selected} onClose={() => setSelected(null)} />}
    </AdminLayout>
  );
}
