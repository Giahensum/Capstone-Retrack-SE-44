import { lazy, Suspense } from 'react';
import { Routes, Route, Navigate, Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { LayoutDashboard, Users, UserPlus, Truck, Package, Banknote, Wallet, TrendingUp, PieChart, ShieldCheck, Tags, ScrollText, ArrowRight, Warehouse, Factory, ArrowLeftRight, Flag, Gavel, RefreshCw } from 'lucide-react';
import AdminLayout from '@/components/layout/AdminLayout';
import { adminApi, apiErrorMessage } from '../api';
import { formatCurrency, ROLE_LABEL } from '@/lib/utils';
import { batchLabels } from '@/features/depot/depotApi';
import RevenueAreaChart from '../components/RevenueAreaChart';
import RoleDonutChart, { ROLE_COLORS } from '../components/RoleDonutChart';
import { PageHeader, StatCard, Panel, Button, ErrorState, LoadingState } from '../components/AdminUI';
import { ADMIN_OVERVIEW_KEY, dashboardApi } from '../dashboard/dashboardApi';
import { LOT_CHART_LABELS, PICKUP_CHART_LABELS, newUserTrend, statusRows } from '../dashboard/dashboardLogic';
import ActionQueue from '../dashboard/ActionQueue';
import StatusBarChart from '../dashboard/StatusBarChart';
import UserManagement from './UserManagement';
import MarketPrices from './MarketPrices';
import SubscriptionBilling from './SubscriptionBilling';
import AuditLogs from './AuditLogs';
import LiquidationDisputes from './LiquidationDisputes';

const VerificationCenter = lazy(() => import('./VerificationCenter'));
const DepotDirectory = lazy(() => import('./DepotDirectory'));
const FactoryDirectory = lazy(() => import('./FactoryDirectory'));
const OrderOversight = lazy(() => import('./OrderOversight'));

function sevenDaysAgoISO() {
  const d = new Date();
  d.setDate(d.getDate() - 6);
  d.setHours(0, 0, 0, 0);
  return d.toISOString();
}

// source: 'stats' (số liệu tổng) hoặc 'kpi' (số liệu mở rộng của overview).
const KPI = [
  { source: 'stats', key: 'totalUsers', label: 'Tổng người dùng', icon: Users, tone: 'primary' },
  { source: 'kpi', key: 'newUsersLast7Days', label: 'Người dùng mới 7 ngày', icon: UserPlus, tone: 'blue', hint: (d) => newUserTrend(d.newUsersLast7Days, d.newUsersPrevious7Days) },
  { source: 'kpi', key: 'verifiedDepots', label: 'Kho vựa đã xác minh', icon: Warehouse, tone: 'teal', hint: (d) => `Trên tổng ${d.totalDepots} kho` },
  { source: 'kpi', key: 'verifiedFactories', label: 'Nhà máy đã xác minh', icon: Factory, tone: 'primary', hint: (d) => `Trên tổng ${d.totalFactories} nhà máy` },
  { source: 'stats', key: 'totalPickupRequests', label: 'Yêu cầu thu gom', icon: Truck, tone: 'teal', hint: (d) => `${d.completedPickupRequests} đã hoàn tất` },
  { source: 'stats', key: 'totalInventoryBatches', label: 'Lô hàng trong kho', icon: Package, tone: 'amber' },
  { source: 'kpi', key: 'subscriptionRevenueThisMonth', label: 'Doanh thu gói tháng này', icon: Wallet, tone: 'lime', format: formatCurrency, hint: () => 'Tiền gói đã thu, chưa trừ hoàn' },
  { source: 'stats', key: 'totalPlatformRevenue', label: 'Doanh thu nền tảng', icon: Banknote, tone: 'lime', format: formatCurrency, hint: () => 'Tổng tiền gói đã thu' },
];

const SHORTCUTS = [
  { to: '/admin/users', icon: Users, label: 'Người dùng', desc: 'Tìm kiếm, tạo mới, khóa tài khoản', tone: 'bg-d-primary/10 text-d-primary' },
  { to: '/admin/verifications', icon: ShieldCheck, label: 'Xác minh hồ sơ', desc: 'Duyệt hồ sơ kho vựa và nhà máy', tone: 'bg-teal-50 text-teal-700' },
  { to: '/admin/depots', icon: Warehouse, label: 'Kho vựa', desc: 'Danh sách, gói dịch vụ, khóa hoặc mở', tone: 'bg-emerald-50 text-emerald-700' },
  { to: '/admin/factories', icon: Factory, label: 'Nhà máy', desc: 'Danh sách, đối tác và hợp đồng', tone: 'bg-emerald-50 text-emerald-700' },
  { to: '/admin/orders', icon: ArrowLeftRight, label: 'Giao dịch và đơn hàng', desc: 'Theo dõi đơn, lô, vận chuyển, thanh lý', tone: 'bg-blue-50 text-blue-700' },
  { to: '/admin/liquidation-disputes', icon: Flag, label: 'Báo bỏ mua thanh lý', desc: 'Quyết định tiếp tục hoặc hủy', tone: 'bg-red-50 text-red-700' },
  { to: '/admin/market-prices', icon: Tags, label: 'Bảng giá thị trường', desc: 'Giá tham khảo theo vật liệu', tone: 'bg-amber-50 text-amber-700' },
  { to: '/admin/billing', icon: Banknote, label: 'Gói dịch vụ & Doanh thu', desc: 'Đối soát đơn gói và hoàn tiền', tone: 'bg-amber-50 text-amber-700' },
  { to: '/admin/audit-logs', icon: ScrollText, label: 'Audit logs', desc: 'Lịch sử hành động quản trị', tone: 'bg-blue-50 text-blue-700' },
];

function StatsOverview() {
  const { data, isLoading, isError, refetch: refetchStats } = useQuery({
    queryKey: ['admin', 'dashboard', 'stats'],
    queryFn: adminApi.getDashboardStats,
  });

  const overview = useQuery({ queryKey: ADMIN_OVERVIEW_KEY, queryFn: dashboardApi.getOverview });
  const kpi = overview.data?.kpi;
  const overviewFailed = overview.isError && !overview.data;

  const { data: revenue, isLoading: revenueLoading, isError: revenueError } = useQuery({
    queryKey: ['admin', 'dashboard', 'revenue-trend'],
    queryFn: () => adminApi.getRevenue({ from: sevenDaysAgoISO(), to: new Date().toISOString(), groupBy: 'day' }),
  });

  return (
    <AdminLayout crumb="Tổng quan">
      <div className="flex w-full flex-col gap-6 p-4 md:p-6">
        <PageHeader icon={LayoutDashboard} title="Dashboard" description="Việc cần xử lý và số liệu toàn hệ thống RETRACK.">
          <Button variant="secondary" size="sm" icon={RefreshCw} loading={overview.isFetching} onClick={() => { overview.refetch(); refetchStats(); }}>Làm mới</Button>
        </PageHeader>

        {overview.isError && overview.data && <ErrorState onRetry={() => overview.refetch()}>Chưa làm mới được số liệu; đang hiển thị lần tải gần nhất.</ErrorState>}

        <ActionQueue queue={overview.data?.queue} loading={overview.isLoading} error={overviewFailed ? apiErrorMessage(overview.error, 'Không tải được hàng đợi xử lý.') : undefined} onRetry={() => overview.refetch()} />

        <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4" aria-label="Chỉ số chính">
          {KPI.map((k) => {
            const source = k.source === 'stats' ? data : kpi;
            return (
              <StatCard key={k.key} label={k.label} icon={k.icon} tone={k.tone} loading={k.source === 'stats' ? isLoading : overview.isLoading}
                value={!source ? '—' : k.format ? k.format(source[k.key]) : source[k.key]} hint={source && k.hint ? k.hint(source) : undefined} />
            );
          })}
        </section>
        {isError && <ErrorState onRetry={() => refetchStats()}>Không tải được số liệu tổng quan.</ErrorState>}

        <section aria-label="Biểu đồ trạng thái" className="grid grid-cols-1 items-start gap-6 xl:grid-cols-3">
          <StatusBarChart icon={Truck} title="Đơn thu gom theo trạng thái" unit="đơn" emptyText="Chưa có đơn thu gom"
            rows={statusRows(kpi?.pickupsByStatus, PICKUP_CHART_LABELS)} loading={overview.isLoading} failed={overviewFailed} />
          <StatusBarChart icon={Package} title="Lô hàng theo trạng thái" unit="lô" emptyText="Chưa có lô hàng"
            rows={statusRows(kpi?.batchesByStatus, batchLabels)} loading={overview.isLoading} failed={overviewFailed} />
          <StatusBarChart icon={Gavel} title="Phiên thanh lý theo trạng thái" unit="phiên" emptyText="Chưa có phiên thanh lý"
            rows={statusRows(kpi?.liquidationLotsByStatus, LOT_CHART_LABELS)} loading={overview.isLoading} failed={overviewFailed} />
        </section>

        <section className="grid grid-cols-1 gap-6 xl:grid-cols-3">
          <Panel icon={TrendingUp} title="Doanh thu 7 ngày gần nhất" className="xl:col-span-2">
            <div className="p-5">
              {revenueLoading ? (
                <div className="h-[240px] animate-pulse rounded-2xl bg-d-surface-container" />
              ) : revenueError ? (
                <p className="text-sm text-d-error">Không tải được dữ liệu doanh thu.</p>
              ) : !revenue?.points?.length ? (
                <div className="flex h-[240px] flex-col items-center justify-center text-d-on-surface-variant">
                  <TrendingUp size={34} className="mb-2 opacity-30" />
                  <p className="text-sm">Chưa có doanh thu trong 7 ngày qua.</p>
                </div>
              ) : (
                <RevenueAreaChart points={revenue.points} />
              )}
            </div>
          </Panel>

          <Panel icon={PieChart} title="Người dùng theo vai trò">
            <div className="p-5">
              {isLoading ? (
                <div className="h-[200px] animate-pulse rounded-2xl bg-d-surface-container" />
              ) : isError || !data ? (
                <p className="text-sm text-d-error">Không tải được số liệu người dùng.</p>
              ) : (
                <>
                  <RoleDonutChart usersByRole={data.usersByRole} />
                  <div className="mt-4 grid grid-cols-2 gap-x-3 gap-y-2">
                    {Object.entries(data.usersByRole).map(([role, count]) => (
                      <div key={role} className="flex items-center gap-1.5 text-sm">
                        <span className="size-2.5 shrink-0 rounded-full" style={{ backgroundColor: ROLE_COLORS[role] ?? '#727a64' }} />
                        <span className="truncate text-d-on-surface-variant">{ROLE_LABEL[role] ?? role}</span>
                        <span className="ml-auto font-bold text-d-on-surface">{count}</span>
                      </div>
                    ))}
                  </div>
                </>
              )}
            </div>
          </Panel>
        </section>

        <section aria-label="Lối tắt" className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {SHORTCUTS.map(({ to, icon: Icon, label, desc, tone }) => (
            <Link key={to} to={to} className="group flex items-center gap-3.5 rounded-2xl border border-d-border-subtle bg-white p-4 shadow-sm transition hover:-translate-y-0.5 hover:border-d-primary/40 hover:shadow-md">
              <span className={`flex size-11 shrink-0 items-center justify-center rounded-xl ${tone}`}><Icon size={21} /></span>
              <span className="min-w-0 flex-1"><span className="block truncate text-sm font-bold text-d-on-surface">{label}</span><span className="block truncate text-xs text-d-on-surface-variant">{desc}</span></span>
              <ArrowRight size={17} className="shrink-0 text-d-outline transition group-hover:translate-x-1 group-hover:text-d-primary" />
            </Link>
          ))}
        </section>
      </div>
    </AdminLayout>
  );
}

function PageFallback() {
  return <AdminLayout><LoadingState>Đang tải trang…</LoadingState></AdminLayout>;
}

export default function AdminDashboard() {
  return (
    <Suspense fallback={<PageFallback />}>
      <Routes>
        <Route index element={<StatsOverview />} />
        <Route path="users" element={<UserManagement />} />
        <Route path="depots" element={<DepotDirectory />} />
        <Route path="factories" element={<FactoryDirectory />} />
        <Route path="verifications" element={<VerificationCenter />} />
        <Route path="liquidation-disputes" element={<LiquidationDisputes />} />
        <Route path="orders" element={<OrderOversight />} />
        <Route path="market-prices" element={<MarketPrices />} />
        <Route path="billing" element={<SubscriptionBilling />} />
        <Route path="audit-logs" element={<AuditLogs />} />
        {/* Đường dẫn cũ: giữ liên kết đã lưu. */}
        <Route path="depot-verifications" element={<Navigate to="/admin/verifications?type=depot" replace />} />
        <Route path="factory-verifications" element={<Navigate to="/admin/verifications?type=factory" replace />} />
        <Route path="*" element={<Navigate to="/admin" replace />} />
      </Routes>
    </Suspense>
  );
}
