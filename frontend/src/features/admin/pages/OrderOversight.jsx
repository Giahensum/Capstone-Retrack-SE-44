import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery, keepPreviousData } from '@tanstack/react-query';
import { Activity, AlertTriangle, CheckCircle2, Clock, Eye, Gavel, Layers, Package, RefreshCw, Truck, Inbox } from 'lucide-react';
import AdminLayout from '@/components/layout/AdminLayout';
import { apiErrorMessage } from '../api';
import { PageHeader, StatCard, Panel, SearchBox, DataTable, Th, Td, Badge, Button, EmptyState, ErrorState, LoadingState, Pagination, inputClass, labelClass } from '../components/AdminUI';
import { UnderlineTabs } from '@/components/ui/kit';
import OrderDrawer from '../orders/OrderDrawer';
import { ordersApi } from '../orders/ordersApi';
import { STATUS, tabFrom, statusInfo, splitCounts, rangeInvalid, listParams, shortCode, money, weight, dateTime, dateOnly } from '../orders/orderLabels';
import { materialLabel } from '@/features/depot/materialLabels';

const PAGE_SIZE = 20;
const two = (main, sub) => <><p className="font-semibold">{main}</p>{sub && <p className="text-xs text-d-on-surface-variant">{sub}</p>}</>;

const KINDS = {
  pickups: {
    label: 'Thu gom', icon: Truck, search: 'Tìm mã đơn, người bán, SĐT, kho, địa chỉ',
    columns: [
      ['Đơn', (r) => two(shortCode(r.id), dateTime(r.createdAt))],
      ['Người bán', (r) => two(r.sellerName)],
      ['Kho / nhân viên', (r) => two(r.depotName ?? 'Chưa chọn kho', r.collectorName)],
      ['Ngày hẹn', (r) => dateOnly(r.collectionDate)],
      ['Tiền hàng', (r) => money(r.grossAmount)],
    ],
  },
  batches: {
    label: 'Lô xuất kho', icon: Package, search: 'Tìm mã lô, vật liệu, kho, nhà máy',
    columns: [
      ['Lô', (r) => two(r.code ?? shortCode(r.id), dateTime(r.createdAt))],
      ['Vật liệu', (r) => two(materialLabel(r.materialType), weight(r.declaredWeightKg))],
      ['Kho vựa', (r) => r.depotName],
      ['Nhà máy', (r) => r.factoryName ?? 'Chưa có'],
      ['Tiền hàng', (r) => money(r.grossAmount)],
    ],
  },
  transport: {
    label: 'Vận chuyển', icon: Activity, search: 'Tìm mã lô, kho, nhà máy, tài xế, SĐT',
    columns: [
      ['Chuyến', (r) => two(r.batchCode ?? shortCode(r.batchId), dateTime(r.createdAt))],
      ['Hàng', (r) => two(materialLabel(r.materialType), weight(r.declaredWeightKg))],
      ['Tuyến', (r) => two(r.depotName, `đến ${r.factoryName ?? 'chưa có nhà máy'}`)],
      ['Tài xế', (r) => two(r.shippingMethod === 'EXTERNAL' ? 'Xe thuê ngoài' : r.driverName ?? 'Chưa có', r.carrierStatus)],
      ['Trạng thái lô', (r) => statusInfo('batches', r.batchStatus).label],
    ],
  },
  liquidations: {
    label: 'Thanh lý', icon: Gavel, search: 'Tìm tên phiên, người bán, khu vực, kho thắng',
    columns: [
      ['Phiên', (r) => two(r.title, `${r.publicArea} · ${dateTime(r.createdAt)}`)],
      ['Người bán', (r) => r.sellerName],
      ['Hạng mục / lượt', (r) => two(`${r.itemCount} hạng mục`, `${r.bidCount} lượt trả giá`)],
      ['Thỏa thuận', (r) => two(money(r.agreementAmount), `${r.agreementCount} thỏa thuận${r.openDisputeCount ? ` · ${r.openDisputeCount} báo bỏ mua` : ''}`)],
      ['Đóng trả giá', (r) => dateTime(r.biddingEnd)],
    ],
  },
};

const EMPTY = { status: '', from: '', to: '', search: '', stuckOnly: false };

/** Giám sát đơn hàng và giao dịch toàn hệ thống, chỉ đọc. */
export default function OrderOversight() {
  const [params, setParams] = useSearchParams();
  const tab = tabFrom(params.get('tab'));
  return (
    <AdminLayout crumb="Giao dịch và đơn hàng">
      <div className="flex w-full flex-col gap-6 p-4 md:p-6">
        <PageHeader icon={Layers} title="Giao dịch và đơn hàng" description="Theo dõi đơn thu gom, lô xuất kho, chuyến vận chuyển và phiên thanh lý. Chỉ xem, không thay đổi dữ liệu." />
        <UnderlineTabs value={tab} onChange={(key) => setParams({ tab: key }, { replace: true })}
          tabs={Object.entries(KINDS).map(([key, k]) => ({ key, label: k.label, icon: k.icon }))} />
        <Board key={tab} kind={tab} />
      </div>
    </AdminLayout>
  );
}

function Board({ kind }) {
  const config = KINDS[kind];
  const [filters, setFilters] = useState(EMPTY);
  const [term, setTerm] = useState('');
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState(null);
  const change = (patch) => { setFilters((f) => ({ ...f, ...patch })); setPage(1); };

  useEffect(() => {
    if (term === filters.search) return undefined;
    const timer = setTimeout(() => { setFilters((f) => ({ ...f, search: term })); setPage(1); }, 350);
    return () => clearTimeout(timer);
  }, [term, filters.search]);

  const invalid = rangeInvalid(filters.from, filters.to);
  const listQuery = listParams({ ...filters, page, pageSize: PAGE_SIZE });
  // Thẻ số liệu theo khoảng ngày và từ khóa; không bị lọc theo trạng thái để còn so sánh được.
  const summaryQuery = listParams({ from: filters.from, to: filters.to, search: filters.search });
  const list = useQuery({ queryKey: ['admin', 'orders', kind, 'list', listQuery], queryFn: () => ordersApi.list(kind, listQuery), enabled: !invalid, placeholderData: keepPreviousData });
  const summary = useQuery({ queryKey: ['admin', 'orders', kind, 'summary', summaryQuery], queryFn: () => ordersApi.summary(kind, summaryQuery), enabled: !invalid });

  const rows = list.data?.items ?? [];
  const counts = splitCounts(kind, summary.data?.byStatus);
  const value = (n) => (summary.data ? n : '—');
  const filtered = filters.status || filters.from || filters.to || filters.search || filters.stuckOnly;

  return (
    <>
      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4" aria-label="Số liệu">
        <StatCard label="Tổng số" icon={config.icon} tone="primary" loading={summary.isLoading} value={value(summary.data?.total)} />
        <StatCard label="Bị kẹt hoặc quá hạn" icon={AlertTriangle} tone="red" loading={summary.isLoading} value={value(summary.data?.stuck)} />
        <StatCard label={kind === 'liquidations' ? 'Đang đăng' : 'Đang xử lý'} icon={Clock} tone="amber" loading={summary.isLoading} value={value(counts.open)} />
        <StatCard label="Đã kết thúc" icon={CheckCircle2} tone="teal" loading={summary.isLoading} value={value(counts.closed)} />
      </section>
      {summary.isError && <ErrorState onRetry={() => summary.refetch()}>{apiErrorMessage(summary.error, 'Không tải được số liệu.')}</ErrorState>}

      <Panel icon={config.icon} title={config.label} toolbar={<Button variant="secondary" size="sm" icon={RefreshCw} loading={list.isFetching} onClick={() => { list.refetch(); summary.refetch(); }}>Tải lại</Button>}>
        <div className="grid gap-3 border-b border-d-border-subtle p-4 sm:grid-cols-2 lg:grid-cols-[minmax(220px,2fr)_1.3fr_1fr_1fr]">
          <div className="flex min-w-0 flex-col gap-1.5"><span className={labelClass}>Tìm kiếm</span><SearchBox value={term} onChange={(e) => setTerm(e.target.value.slice(0, 100))} placeholder={config.search} /></div>
          <label className="flex min-w-0 flex-col gap-1.5"><span className={labelClass}>Trạng thái</span>
            <select className={inputClass} value={filters.status} onChange={(e) => change({ status: e.target.value })}>
              <option value="">Tất cả</option>
              {Object.entries(STATUS[kind]).map(([key, info]) => {
                const count = summary.data?.byStatus.find((x) => x.status === key)?.count;
                return <option key={key} value={key}>{info.label}{count ? ` (${count})` : ''}</option>;
              })}
            </select>
          </label>
          <label className="flex min-w-0 flex-col gap-1.5"><span className={labelClass}>Tạo từ ngày</span><input type="date" className={inputClass} value={filters.from} max={filters.to || undefined} onChange={(e) => change({ from: e.target.value })} /></label>
          <label className="flex min-w-0 flex-col gap-1.5"><span className={labelClass}>Đến ngày</span><input type="date" className={inputClass} value={filters.to} min={filters.from || undefined} onChange={(e) => change({ to: e.target.value })} /></label>
          <div className="flex flex-wrap items-center justify-between gap-3 sm:col-span-2 lg:col-span-4">
            <label className="flex min-h-11 cursor-pointer items-center gap-2 text-sm font-semibold">
              <input type="checkbox" className="size-4 accent-[#446900]" checked={filters.stuckOnly} onChange={(e) => change({ stuckOnly: e.target.checked })} />
              Chỉ đơn bị kẹt
            </label>
            {filtered && <Button variant="ghost" size="sm" onClick={() => { setTerm(''); setFilters(EMPTY); setPage(1); }}>Xóa bộ lọc</Button>}
          </div>
        </div>

        {invalid ? <div className="p-4"><ErrorState>Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.</ErrorState></div>
          : list.isLoading ? <LoadingState />
            : list.isError ? <div className="p-4"><ErrorState onRetry={() => list.refetch()}>{apiErrorMessage(list.error)}</ErrorState></div>
              : rows.length === 0 ? <EmptyState icon={filters.stuckOnly ? CheckCircle2 : Inbox}
                title={filters.stuckOnly ? 'Không có đơn bị kẹt' : filtered ? 'Không có kết quả phù hợp' : 'Chưa có dữ liệu'}
                description={filtered ? 'Thử đổi hoặc xóa bộ lọc.' : 'Dữ liệu sẽ xuất hiện khi hệ thống phát sinh giao dịch.'} />
                : (
                  <DataTable minWidth={980} head={<>{config.columns.map(([title]) => <Th key={title}>{title}</Th>)}<Th>Trạng thái</Th><Th><span className="sr-only">Thao tác</span></Th></>}>
                    {rows.map((row) => {
                      const status = statusInfo(kind, row.status);
                      return (
                        <tr key={row.id} className="align-top hover:bg-d-surface-container-low">
                          {config.columns.map(([title, render]) => <Td key={title} className="max-w-60 break-words">{render(row)}</Td>)}
                          <Td className="max-w-56">
                            <div className="flex flex-wrap gap-1.5"><Badge tone={status.tone}>{status.label}</Badge>{row.isStuck && <Badge tone="red" icon={AlertTriangle}>Bị kẹt</Badge>}</div>
                            {row.stuckReason && <p className="mt-1 text-xs text-d-error">{row.stuckReason}</p>}
                          </Td>
                          <Td><Button variant="soft" size="sm" icon={Eye} onClick={() => setSelected(row.id)}>Xem</Button></Td>
                        </tr>
                      );
                    })}
                  </DataTable>
                )}
        {!invalid && !list.isError && (list.data?.totalCount ?? 0) > 0 && <Pagination page={page} pageSize={PAGE_SIZE} totalCount={list.data.totalCount} onPageChange={setPage} />}
      </Panel>
      {selected && <OrderDrawer kind={kind} id={selected} onClose={() => setSelected(null)} />}
    </>
  );
}
