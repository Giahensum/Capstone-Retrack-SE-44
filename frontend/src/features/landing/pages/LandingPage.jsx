import { Link } from 'react-router-dom';
import { ArrowRight, ArrowUpRight, Warehouse, Factory, Users, Truck, Gavel, ChartNoAxesCombined, Check, Scale, CircleHelp } from 'lucide-react';
import { PublicShell } from '../components/PublicShell';
import { useAuth } from '@/hooks/useAuth';
import { workspacePath } from '../publicNavigation';
import { usePublicPlan, planMoney } from '../usePublicPlan';

const FEATURES = [
  [Warehouse, 'Nắm rõ hàng trong kho', 'Theo dõi tồn khả dụng, hàng đang giữ cho lô xuất và lịch sử nhập hàng.'],
  [Scale, 'Theo dõi giá vốn', 'Ghi tiền mua, chi phí trực tiếp và giá vốn phần hàng xuất theo FIFO.'],
  [Users, 'Phối hợp đội ngũ', 'Quản lý nhân sự, theo dõi đơn thu gom và năng suất theo kho.'],
  [Truck, 'Theo dõi lô xuất', 'Chọn phương án vận chuyển, đối chiếu cân/KCS và xác nhận tiền với nhà máy.'],
  [Gavel, 'Tham gia phiên thanh lý', 'Khảo sát, trả giá theo từng hạng mục và nhập hàng sau phân loại.'],
  [ChartNoAxesCombined, 'Đối chiếu thu chi', 'Xem tiền hàng, giá vốn và chi phí đã ghi để theo dõi kết quả bán hàng.'],
];
const FLOW = [
  ['01', 'Thu mua', 'Nhận yêu cầu thu gom, mua ngoài hoặc tham gia phiên thanh lý.'],
  ['02', 'Nhập kho', 'Ghi nhận hàng thực nhập sau phân loại cùng tiền mua và chi phí.'],
  ['03', 'Xuất bán', 'Kết nối nhu cầu nhà máy, tạo lô và theo dõi vận chuyển.'],
  ['04', 'Đối chiếu', 'Chốt cân/KCS, thống nhất tiền hàng và xác nhận tiền thực nhận.'],
];
const FAQ = [
  ['Ai cần mua gói?', 'Chủ kho mua gói quản lý theo từng kho. Seller và Factory sử dụng tính năng theo vai trò miễn phí; nhân viên và tài xế dùng theo quyền được cấp.'],
  ['Có thu hoa hồng tiền hàng không?', 'Không. RETRACK thu tiền gói quản lý kho; tiền hàng do Seller, Depot và Factory tự thanh toán với nhau. Hệ thống lưu thông tin xác nhận và chứng từ để đối chiếu.'],
  ['Một chủ có nhiều kho thì tính như thế nào?', 'Mỗi kho có hồ sơ, vị trí, dữ liệu và hạn gói riêng. Số kho và nhân sự áp dụng theo giới hạn hiện hành của hệ thống.'],
  ['Mua gói có thay thế duyệt hồ sơ không?', 'Không. Kho vẫn cần nộp hồ sơ và được Admin duyệt để tạo giao dịch mới. Mua gói không tự xác minh kho.'],
  ['Hết hạn gói có mất dữ liệu không?', 'Dữ liệu không bị xóa. Kho vẫn xem lịch sử, đối soát và hoàn tất nghĩa vụ đã phát sinh; cần gia hạn để tạo nghiệp vụ mới.'],
  ['Giá vốn có phải lợi nhuận cuối cùng không?', 'Báo cáo dựa trên tiền mua, vốn phần đã bán và chi phí đã ghi. Các khoản lương, chi phí chung hoặc thuế chưa nhập không tự được tính vào; dữ liệu còn thiếu sẽ được thể hiện rõ.'],
];
const primary = 'inline-flex min-h-12 items-center justify-center gap-2 rounded-full bg-[#446900] px-6 py-3 text-sm font-bold text-white transition hover:bg-[#345200] focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-[#446900]';
const secondary = 'inline-flex min-h-12 items-center justify-center gap-2 rounded-full border border-[#ced9c3] bg-white px-6 py-3 text-sm font-bold text-[#294300] transition hover:bg-[#edf4e5] focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-[#446900]';
function SectionTitle({ eyebrow, title, children }) {
  return <div className="mb-8 max-w-2xl"><p className="text-xs font-bold uppercase tracking-[.18em] text-[#446900]">{eyebrow}</p><h2 className="mt-3 text-3xl font-black leading-tight tracking-tight text-[#14271b] sm:text-4xl">{title}</h2>{children && <p className="mt-4 leading-7 text-[#52614d]">{children}</p>}</div>;
}
export default function LandingPage() {
  const { user } = useAuth();
  const plan = usePublicPlan();
  return <PublicShell>
    <section id="gioi-thieu" className="grid items-center gap-10 pb-16 pt-3 lg:grid-cols-[1.15fr_1fr] lg:gap-14 lg:pb-24 lg:pt-10">
      <div>
        <p className="mb-5 inline-flex items-center gap-2 rounded-full border border-[#d6e4c8] bg-[#edf5e4] px-4 py-2 text-xs font-bold text-[#446900]"><Warehouse size={16} aria-hidden="true" />Dành cho hoạt động của kho vựa</p>
        <h1 className="text-4xl font-black leading-[1.12] tracking-tight text-[#14271b] sm:text-5xl lg:text-[46px] xl:text-[52px]">Quản lý kho phế liệu.<br /><span className="text-[#446900]">Kết nối cả đầu vào và đầu ra.</span></h1>
        <p className="mt-6 max-w-xl text-lg leading-8 text-[#52614d]">Từ thu mua, nhập kho và theo dõi giá vốn đến xuất bán cho nhà máy. RETRACK giúp kho vựa lưu công việc và đối chiếu giao dịch trong một hệ thống.</p>
        <div className="mt-8 flex flex-wrap gap-3"><Link className={primary} to={user ? workspacePath(user.role) : '/goi-dich-vu'}>{user ? 'Vào khu vực của bạn' : 'Khám phá gói quản lý kho'}<ArrowRight size={18} aria-hidden="true" /></Link><a className={secondary} href="#cach-hoat-dong">Xem cách hoạt động</a></div>
        <p className="mt-5 text-sm leading-6 text-[#52614d]">Miễn phí cho Seller và Factory. Không thu hoa hồng tiền hàng.</p>
      </div>
      <div className="relative rounded-[28px] bg-[#20351d] p-6 text-white shadow-lg sm:p-8">
        <p className="text-xs font-bold uppercase tracking-[.16em] text-[#c2df9f]">Một luồng hàng, nhiều bên phối hợp</p>
        <div className="mt-7 grid grid-cols-2 gap-3"><div className="rounded-2xl border border-white/15 bg-white/5 p-4"><Users className="mb-3 text-[#c2df9f]" aria-hidden="true" /><p className="font-bold">Seller</p><p className="mt-1 text-sm text-[#d0ddca]">Đăng bán & xác nhận</p></div><div className="rounded-2xl border border-white/15 bg-white/5 p-4"><Gavel className="mb-3 text-[#c2df9f]" aria-hidden="true" /><p className="font-bold">Phiên thanh lý</p><p className="mt-1 text-sm text-[#d0ddca]">Khảo sát & trả giá</p></div></div>
        <div className="mx-auto h-6 w-px bg-[#a3e635]/50" />
        <div className="rounded-2xl bg-[#d4f298] p-5 text-[#20351d]"><div className="flex items-center gap-3"><Warehouse size={30} aria-hidden="true" /><div><p className="text-xl font-black">Kho vựa</p><p className="text-sm">Trung tâm quản lý hàng và công việc</p></div></div><div className="mt-4 flex flex-wrap gap-2">{['Tồn kho', 'Giá vốn', 'Nhân sự', 'Lô xuất'].map(label => <span key={label} className="rounded-full bg-white/60 px-3 py-1 text-xs font-bold">{label}</span>)}</div></div>
        <div className="mx-auto h-6 w-px bg-[#a3e635]/50" />
        <div className="flex items-center gap-4 rounded-2xl border border-white/15 bg-white/5 p-4"><Factory className="shrink-0 text-[#c2df9f]" size={28} aria-hidden="true" /><div><p className="font-bold">Nhà máy tái chế</p><p className="mt-1 text-sm text-[#d0ddca]">Nhu cầu mua · cân/KCS · quyết toán</p></div></div>
        <p className="mt-5 text-xs leading-5 text-[#d0ddca]">Sơ đồ nghiệp vụ của RETRACK.</p>
      </div>
    </section>

    <section id="doi-tuong" className="scroll-mt-24 border-t border-[#dce5d5] py-16">
      <SectionTitle eyebrow="Cùng một chuỗi thu mua" title="Đúng công cụ cho từng vai trò">Kho vựa quản lý hoạt động của mình; người bán và nhà máy phối hợp qua những giao dịch liên quan.</SectionTitle>
      <div className="grid gap-5 md:grid-cols-3">{[
        [Users, 'Người bán', 'Tạo yêu cầu thu gom phế liệu hoặc đăng phiên thanh lý nhiều hạng mục. Theo dõi cân, tiền và bàn giao.', 'Miễn phí theo vai trò'],
        [Warehouse, 'Chủ kho vựa', 'Theo dõi tồn kho, giá vốn, nhân sự và lô xuất. Kết nối nguồn thu mua với nhu cầu nhà máy.', 'Gói quản lý theo từng kho'],
        [Factory, 'Nhà máy tái chế', 'Đăng nhu cầu mua, tiếp nhận lô hàng, cân và kiểm tra chất lượng, thống nhất giá với kho.', 'Miễn phí theo vai trò'],
      ].map(([Icon, title, text, label]) => <article key={title} className={`rounded-3xl border p-6 ${title === 'Chủ kho vựa' ? 'border-[#91b75e] bg-[#edf5e4]' : 'border-[#dce5d5] bg-white'}`}><Icon className="mb-6 text-[#446900]" size={30} aria-hidden="true" /><h3 className="text-xl font-extrabold text-[#14271b]">{title}</h3><p className="mt-3 leading-7 text-[#52614d]">{text}</p><p className="mt-5 text-xs font-bold uppercase tracking-wide text-[#446900]">{label}</p></article>)}</div>
    </section>

    <section id="cach-hoat-dong" className="scroll-mt-24 rounded-[28px] bg-[#eaf2e2] p-6 py-10 sm:p-10">
      <SectionTitle eyebrow="Luồng hoạt động" title="Từ nguồn hàng đến tiền thực nhận">Đơn thu gom và phiên thanh lý có các bước xác nhận riêng. Sau khi hàng đủ điều kiện nhập kho, Depot tiếp tục quản lý và xuất bán.</SectionTitle>
      <ol className="grid gap-5 sm:grid-cols-2 lg:grid-cols-4">{FLOW.map(([step, title, desc]) => <li key={step} className="border-t border-[#bacdab] pt-5"><span className="text-sm font-extrabold text-[#668c3f]">{step}</span><h3 className="mt-3 text-xl font-extrabold text-[#14271b]">{title}</h3><p className="mt-3 text-sm leading-6 text-[#52614d]">{desc}</p></li>)}</ol>
      <p className="mt-8 rounded-2xl bg-white/70 p-4 text-sm leading-6 text-[#40523a]">Các bên tự thanh toán trực tiếp. RETRACK ghi nhận thỏa thuận, chứng từ và xác nhận nhận tiền; không thu hộ tiền hàng.</p>
    </section>

    <section id="tinh-nang" className="scroll-mt-24 py-16 lg:py-20">
      <SectionTitle eyebrow="Công cụ cho kho vựa" title="Theo dõi công việc, hiểu rõ số liệu">Số liệu theo từng kho và các nghiệp vụ đã ghi nhận trên RETRACK.</SectionTitle>
      <div className="grid gap-x-8 gap-y-7 sm:grid-cols-2 lg:grid-cols-3">{FEATURES.map(([Icon, title, text]) => <article key={title} className="rounded-2xl border border-[#dce5d5] bg-white p-6"><Icon className="mb-5 text-[#446900]" size={26} aria-hidden="true" /><h3 className="text-lg font-extrabold text-[#14271b]">{title}</h3><p className="mt-3 text-sm leading-7 text-[#52614d]">{text}</p></article>)}</div>
      <p className="mt-5 text-sm leading-6 text-[#52614d]">Báo cáo giá vốn và chênh lệch dựa trên chi phí đã ghi, không thay thế báo cáo kế toán thuế hoặc kiểm kê vật lý.</p>
    </section>

    <section id="goi-quan-ly" className="grid scroll-mt-24 gap-8 rounded-[28px] bg-[#20351d] p-6 py-10 text-white sm:p-10 lg:grid-cols-[1.2fr_1fr]">
      <div><p className="text-xs font-bold uppercase tracking-[.16em] text-[#c2df9f]">Gói quản lý kho</p><h2 className="mt-4 text-3xl font-black leading-tight">Một gói cho toàn bộ<br className="hidden sm:block" /> tính năng của kho.</h2><ul className="mt-6 space-y-3 text-sm text-[#d9e5d2]">{['Tính phí theo từng kho, hạn dùng riêng', 'Seller và Factory không mua gói', 'Không thu hoa hồng giao dịch hàng hóa'].map(text => <li key={text} className="flex items-start gap-2"><Check size={18} className="shrink-0 text-[#c2df9f]" aria-hidden="true" />{text}</li>)}</ul></div>
      <div className="flex flex-col justify-center rounded-2xl border border-white/20 bg-white/5 p-6">
        {plan.isPending ? <p role="status">Đang tải thông tin gói…</p> : plan.isError ? <div role="alert"><p>Chưa tải được giá gói.</p><button type="button" onClick={() => plan.refetch()} className="mt-2 min-h-11 font-bold underline">Thử lại</button></div> : <><p className="text-4xl font-black text-[#d4f298]">{planMoney(plan.data.monthlyPrice)}</p><p className="mt-2 text-sm text-[#d9e5d2]">/ kho / tháng lịch</p><p className="mt-4 text-sm leading-6 text-[#d9e5d2]">Dùng thử {plan.data.trialDays} ngày theo điều kiện của gói. {plan.data.subscriptionOnly ? 'Không tự gia hạn hoặc tự trừ tiền.' : 'Gói hiện chưa mở bán; thông tin để tham khảo.'}</p></>}
        <Link to="/goi-dich-vu" className="mt-6 inline-flex min-h-12 items-center justify-center gap-2 rounded-full bg-[#d4f298] px-5 py-3 text-sm font-bold text-[#20351d] hover:bg-[#e1ffaf]">Xem gói và điều kiện sử dụng<ArrowUpRight size={17} aria-hidden="true" /></Link>
      </div>
    </section>

    <section id="cau-hoi" className="scroll-mt-24 py-16 lg:py-20">
      <SectionTitle eyebrow="Trước khi bắt đầu" title="Những điều bạn cần biết" />
      <div className="grid items-start gap-x-8 gap-y-3 md:grid-cols-2">{FAQ.map(([title, text]) => <details key={title} className="rounded-2xl border border-[#dce5d5] bg-white p-5"><summary className="cursor-pointer font-bold leading-6 text-[#14271b]">{title}</summary><p className="mt-4 text-sm leading-7 text-[#52614d]">{text}</p></details>)}</div>
      <div className="mt-10 flex flex-wrap items-center gap-4 border-t border-[#dce5d5] pt-8"><CircleHelp className="text-[#446900]" aria-hidden="true" /><p className="mr-auto text-sm text-[#52614d]">Xem phạm vi dịch vụ, hoàn tiền và quyền riêng tư.</p><Link to="/dieu-khoan" className={secondary}>Điều khoản & chính sách<ArrowRight size={17} aria-hidden="true" /></Link></div>
    </section>
    <section className="mb-4 flex flex-col items-start justify-between gap-5 rounded-3xl border border-[#dce5d5] bg-white p-6 sm:flex-row sm:items-center sm:p-8"><div><p className="text-xl font-extrabold text-[#14271b]">Bắt đầu với vai trò của bạn</p><p className="mt-2 text-sm leading-6 text-[#52614d]">Tạo tài khoản và chọn Seller, chủ kho hoặc Factory.</p></div><Link to={user ? workspacePath(user.role) : '/register'} className={`${primary} shrink-0`}>{user ? 'Vào khu vực của bạn' : 'Tạo tài khoản'}<ArrowRight size={18} aria-hidden="true" /></Link></section>
  </PublicShell>;
}
