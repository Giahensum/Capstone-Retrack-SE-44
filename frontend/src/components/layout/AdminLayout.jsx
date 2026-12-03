import { useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import toast from 'react-hot-toast';
import { LayoutDashboard, Users, Tags, Banknote, ScrollText, ShieldCheck, Flag, Warehouse, Factory, ArrowLeftRight } from 'lucide-react';
import AppShell from '@/components/layout/AppShell';
import { useAuth } from '@/hooks/useAuth';
import { useAdminPending } from '@/features/admin/dashboard/useAdminPending';

/* Khung giao diện Admin: dùng AppShell chung, chỉ khai báo menu và vai trò. badgeKey gắn số việc đang chờ. */
const NAV = [
  { title: 'Tổng quan', items: [{ icon: LayoutDashboard, label: 'Dashboard', to: '/admin' }] },
  {
    title: 'Quản lý',
    items: [
      { icon: Users, label: 'Người dùng', to: '/admin/users' },
      { icon: Warehouse, label: 'Kho vựa', to: '/admin/depots' },
      { icon: Factory, label: 'Nhà máy', to: '/admin/factories' },
      { icon: ShieldCheck, label: 'Xác minh hồ sơ', to: '/admin/verifications', badgeKey: 'verifications' },
      { icon: Flag, label: 'Báo bỏ mua thanh lý', to: '/admin/liquidation-disputes', badgeKey: 'disputes' },
    ],
  },
  { title: 'Giám sát', items: [{ icon: ArrowLeftRight, label: 'Giao dịch và đơn hàng', to: '/admin/orders' }] },
  {
    title: 'Tài chính',
    items: [
      { icon: Tags, label: 'Bảng giá thị trường', to: '/admin/market-prices' },
      { icon: Banknote, label: 'Gói dịch vụ & Doanh thu', to: '/admin/billing', badgeKey: 'billing' },
    ],
  },
  { title: 'Hệ thống', items: [{ icon: ScrollText, label: 'Audit logs', to: '/admin/audit-logs' }] },
];

export default function AdminLayout({ children, crumb }) {
  const navigate = useNavigate();
  const { user, logout } = useAuth();
  const { badges } = useAdminPending();
  const { verifications, disputes, billing } = badges;

  const nav = useMemo(() => {
    const values = { verifications, disputes, billing };
    return NAV.map((group) => ({ ...group, items: group.items.map((item) => (item.badgeKey ? { ...item, badge: values[item.badgeKey] } : item)) }));
  }, [verifications, disputes, billing]);

  const handleLogout = () => {
    logout();
    toast.success('Đã đăng xuất');
    navigate('/login');
  };

  return (
    <AppShell
      nav={nav}
      eyebrow="Quản trị hệ thống"
      homeTo="/admin"
      homeLabel="Quản trị"
      crumb={crumb}
      roleLabel="Quản trị viên"
      roleBadge="ADMIN"
      user={user}
      onLogout={handleLogout}
      storageKey="retrack_admin_sidebar"
      navLabel="Menu quản trị"
    >
      <div className="mx-auto w-full max-w-[1400px]">{children}</div>
    </AppShell>
  );
}
