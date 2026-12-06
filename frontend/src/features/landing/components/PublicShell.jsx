import { useEffect } from 'react';
import { Link, NavLink, useLocation } from 'react-router-dom';
import { BrandMark } from '@/components/brand/BrandLogo';
import { useAuth } from '@/hooks/useAuth';
import { workspacePath } from '../publicNavigation';

const LINKS = [
  { to: '/', label: 'Giới thiệu' },
  { to: '/#cach-hoat-dong', label: 'Cách hoạt động', anchor: true },
  { to: '/goi-dich-vu', label: 'Gói cho kho vựa' },
  { to: '/dieu-khoan', label: 'Điều khoản' },
];
function PublicLinks() {
  return LINKS.map(link => link.anchor
    ? <Link key={link.to} to={link.to} className="whitespace-nowrap py-2 text-sm font-semibold text-[#52614d] hover:text-[#446900]">{link.label}</Link>
    : <NavLink key={link.to} to={link.to} end className={({ isActive }) => `whitespace-nowrap py-2 text-sm font-semibold ${isActive ? 'text-[#446900]' : 'text-[#52614d] hover:text-[#446900]'}`}>{link.label}</NavLink>);
}
export function PublicShell({ children }) {
  const { user } = useAuth();
  const { hash, pathname } = useLocation();
  useEffect(() => {
    if (!hash) { window.scrollTo(0, 0); return undefined; }
    let id;
    try { id = decodeURIComponent(hash.slice(1)); } catch { return undefined; }
    const timer = window.setTimeout(() => document.getElementById(id)?.scrollIntoView({ block: 'start' }), 50);
    return () => window.clearTimeout(timer);
  }, [hash, pathname]);
  return <div className="min-h-screen bg-[#f5f8f2] text-[#1f2937]" style={{ fontFamily: 'Inter, sans-serif' }}>
    <a href="#noi-dung" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-2 focus:z-50 focus:rounded-lg focus:bg-white focus:p-3">Đến nội dung chính</a>
    <header className="sticky top-0 z-40 border-b border-[#dce5d5] bg-[#f5f8f2]/95 backdrop-blur-md">
      <div className="mx-auto flex h-18 max-w-[1120px] items-center justify-between gap-3 px-4 sm:px-6">
        <Link to="/" aria-label="RETRACK — trang chủ" className="flex shrink-0 items-center gap-1.5 hover:opacity-80"><BrandMark size={32} /><span className="text-base font-black tracking-tight text-[#446900] sm:text-lg">RETRACK</span></Link>
        <nav aria-label="Trang công khai" className="hidden items-center gap-5 lg:flex"><PublicLinks /></nav>
        {user ? <Link to={workspacePath(user.role)} className="inline-flex min-h-11 items-center rounded-full bg-[#446900] px-4 py-2 text-sm font-bold text-white hover:bg-[#345200]">Vào hệ thống</Link>
          : <div className="flex shrink-0 items-center gap-1 sm:gap-2"><Link to="/login" className="inline-flex min-h-11 items-center px-2 py-2 text-sm font-semibold text-[#40523a] hover:text-[#446900] sm:px-3">Đăng nhập</Link><Link to="/register" className="inline-flex min-h-11 items-center rounded-full bg-[#446900] px-3 py-2 text-sm font-bold text-white hover:bg-[#345200] sm:px-4">Đăng ký</Link></div>}
      </div>
      <nav aria-label="Trang công khai (di động)" className="flex gap-5 overflow-x-auto border-t border-[#dce5d5] px-4 py-1 lg:hidden"><PublicLinks /></nav>
    </header>
    <main id="noi-dung" className="mx-auto w-full min-w-0 max-w-[1120px] scroll-mt-28 px-4 py-10 sm:px-6">{children}</main>
    <footer className="mt-4 bg-[#14271b] py-9 text-white/70">
      <div className="mx-auto flex max-w-[1120px] flex-col gap-6 px-4 text-sm sm:px-6 lg:flex-row lg:items-center lg:justify-between">
        <div><p className="font-bold text-white">RETRACK · Quản lý kho phế liệu và kết nối thu mua</p><p className="mt-2 max-w-lg text-xs leading-6">Sản phẩm đồ án Capstone SE-44. Chủ thể kinh doanh thực tế chưa được xác định.</p></div>
        <div className="flex flex-wrap gap-x-5 gap-y-3"><Link to="/goi-dich-vu" className="hover:text-white">Gói dịch vụ</Link><Link to="/dieu-khoan" className="hover:text-white">Điều khoản</Link><Link to="/dieu-khoan#quyen-rieng-tu" className="hover:text-white">Quyền riêng tư</Link><Link to="/staff-app" className="hover:text-white">Ứng dụng nhân viên</Link></div>
      </div>
    </footer>
  </div>;
}
export function PublicSection({ id, title, children }) {
  return <section id={id} className="scroll-mt-28 rounded-2xl border border-[#dce5d5] bg-white p-5 shadow-sm sm:p-7"><h2 className="mb-3 text-lg font-extrabold text-[#14271b]">{title}</h2><div className="space-y-2 text-sm leading-6 text-[#52614d] [&_li]:ml-5 [&_li]:list-disc">{children}</div></section>;
}
