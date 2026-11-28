import { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import toast from 'react-hot-toast';
import { sellerApi } from '../api';
import { useAuth } from '@/hooks/useAuth';
import { MaterialIcon } from '@/features/depot/components/DepotIcon';
import { Loader2, Eye, EyeOff, KeyRound, ShieldAlert, AlertTriangle, CheckCircle2 } from 'lucide-react';
import { PageHeader } from '@/components/ui/kit';

export default function SellerProfile() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { logout } = useAuth();

  const [editing, setEditing] = useState(false);
  const [form, setForm] = useState({
    fullName: '',
    phone: '',
    bankName: '',
    bankAccountNumber: '',
    bankAccountName: '',
    bankQrUrl: '',
  });
  const [uploadingQr, setUploadingQr] = useState(false);

  // ── Đổi mật khẩu state ──
  const [showPasswordSection, setShowPasswordSection] = useState(false);
  const [pwdForm, setPwdForm] = useState({
    currentPassword: '',
    newPassword: '',
    confirmPassword: '',
  });
  const [showCurrentPwd, setShowCurrentPwd] = useState(false);
  const [showNewPwd, setShowNewPwd] = useState(false);
  const [showConfirmPwd, setShowConfirmPwd] = useState(false);

  // ── Vô hiệu hóa tài khoản state ──
  const [showDeactivateModal, setShowDeactivateModal] = useState(false);
  const [deactivateForm, setDeactivateForm] = useState({
    currentPassword: '',
    reason: '',
    confirmed: false,
  });
  const [showDeactivatePwd, setShowDeactivatePwd] = useState(false);

  const { data: profile, isLoading } = useQuery({
    queryKey: ['seller-profile'],
    queryFn: sellerApi.getProfile,
  });

  useEffect(() => {
    if (profile && !editing) {
      setForm({
        fullName: profile.fullName || '',
        phone: profile.phone || '',
        bankName: profile.bankName || '',
        bankAccountNumber: profile.bankAccountNumber || '',
        bankAccountName: profile.bankAccountName || '',
        bankQrUrl: profile.bankQrUrl || '',
      });
    }
  }, [profile, editing]);

  const updateMutation = useMutation({
    mutationFn: sellerApi.updateProfile,
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['seller-profile'] });
      toast.success('Cập nhật thông tin thành công!');
      setEditing(false);
    },
    onError: (err) => {
      toast.error(err?.response?.data?.message || 'Có lỗi xảy ra khi cập nhật');
    },
  });

  const changePasswordMutation = useMutation({
    mutationFn: sellerApi.changePassword,
    onSuccess: (res) => {
      toast.success(res?.message || 'Đổi mật khẩu thành công!');
      setPwdForm({ currentPassword: '', newPassword: '', confirmPassword: '' });
      setShowPasswordSection(false);
    },
    onError: (err) => {
      toast.error(err?.response?.data?.message || 'Không thể đổi mật khẩu. Vui lòng kiểm tra lại.');
    },
  });

  const deactivateMutation = useMutation({
    mutationFn: sellerApi.deactivateAccount,
    onSuccess: (res) => {
      toast.success(res?.message || 'Tài khoản của bạn đã được vô hiệu hóa.');
      setShowDeactivateModal(false);
      queryClient.clear();
      logout();
      navigate('/login', { replace: true });
    },
    onError: (err) => {
      toast.error(err?.response?.data?.message || 'Không thể vô hiệu hóa tài khoản.');
    },
  });

  const pwdChecks = [
    { label: 'Từ 8 đến 64 ký tự, không khoảng trắng', ok: pwdForm.newPassword.length >= 8 && pwdForm.newPassword.length <= 64 && !pwdForm.newPassword.includes(' ') },
    { label: 'Có chữ in hoa (A-Z) và chữ thường (a-z)', ok: /[A-Z]/.test(pwdForm.newPassword) && /[a-z]/.test(pwdForm.newPassword) },
    { label: 'Có ít nhất 1 chữ số (0-9) và 1 ký tự đặc biệt', ok: /\d/.test(pwdForm.newPassword) && /[^a-zA-Z0-9]/.test(pwdForm.newPassword) },
    { label: 'Khớp mật khẩu xác nhận', ok: pwdForm.newPassword.length > 0 && pwdForm.newPassword === pwdForm.confirmPassword },
  ];

  const handlePasswordSubmit = (e) => {
    e.preventDefault();
    if (!pwdForm.currentPassword || !pwdForm.newPassword || !pwdForm.confirmPassword) {
      toast.error('Vui lòng nhập đầy đủ thông tin mật khẩu.');
      return;
    }
    if (pwdForm.newPassword !== pwdForm.confirmPassword) {
      toast.error('Mật khẩu xác nhận không khớp.');
      return;
    }
    changePasswordMutation.mutate({
      currentPassword: pwdForm.currentPassword,
      newPassword: pwdForm.newPassword,
      confirmPassword: pwdForm.confirmPassword,
    });
  };

  const handleDeactivateSubmit = (e) => {
    e.preventDefault();
    if (!deactivateForm.confirmed) {
      toast.error('Vui lòng tích xác nhận bạn hiểu hệ quả khi vô hiệu hóa tài khoản.');
      return;
    }
    if (!deactivateForm.currentPassword) {
      toast.error('Vui lòng nhập mật khẩu hiện tại để xác nhận.');
      return;
    }
    deactivateMutation.mutate({
      currentPassword: deactivateForm.currentPassword,
      reason: deactivateForm.reason?.trim() || null,
    });
  };

  if (isLoading) {
    return (
      <div className="flex justify-center items-center h-64">
        <div className="w-8 h-8 border-3 border-d-primary border-t-transparent rounded-full animate-spin" />
      </div>
    );
  }

  const initials = (profile?.fullName ?? 'S')
    .trim()
    .split(/\s+/)
    .slice(-2)
    .map((s) => s[0])
    .join('')
    .toLocaleUpperCase('vi-VN') || 'NB';

  return (
    <div className="flex flex-col p-4 md:p-6 gap-6 w-full max-w-3xl mx-auto">
      <PageHeader title="Hồ sơ cá nhân" description="Quản lý thông tin liên hệ, tài khoản ngân hàng và bảo mật tài khoản." />

      {/* Avatar Banner Card */}
      <div className="relative overflow-hidden rounded-2xl bg-gradient-to-r from-d-primary to-[#2a4400] text-d-on-primary p-6 md:p-8 text-center shadow-sm">
        <div className="absolute top-0 right-0 w-64 h-64 bg-white/5 rounded-full -translate-y-1/2 translate-x-1/2 blur-xl" />
        <div className="relative z-10 flex flex-col items-center">
          <div className="w-20 h-20 bg-d-primary-container text-d-on-primary-container rounded-full flex items-center justify-center mb-3 text-2xl font-bold shadow-md">
            {initials}
          </div>
          <h2 className="text-xl font-bold">{profile?.fullName}</h2>
          <p className="text-xs text-white/80 mt-0.5">{profile?.email}</p>
          <span className="inline-block mt-3 text-[11px] font-bold bg-white/15 text-d-primary-container px-3 py-1 rounded-full uppercase tracking-wider">
            Người bán phế liệu ReTrack
          </span>
        </div>
      </div>

      {/* Thông tin liên hệ */}
      <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl shadow-sm overflow-hidden">
        <div className="flex items-center justify-between px-6 py-4 border-b border-d-border-subtle bg-d-surface-container-low">
          <h3 className="text-sm font-bold text-d-on-surface">Thông tin liên hệ</h3>
          {!editing ? (
            <button
              type="button"
              onClick={() => {
                setForm({
                  fullName: profile?.fullName || '',
                  phone: profile?.phone || '',
                  bankName: profile?.bankName || '',
                  bankAccountNumber: profile?.bankAccountNumber || '',
                  bankAccountName: profile?.bankAccountName || '',
                  bankQrUrl: profile?.bankQrUrl || '',
                });
                setEditing(true);
              }}
              className="inline-flex items-center gap-1.5 text-xs font-semibold text-d-primary hover:underline cursor-pointer"
            >
              <MaterialIcon name="fact_check" className="text-sm" />
              <span>Chỉnh sửa thông tin</span>
            </button>
          ) : (
            <button
              type="button"
              onClick={() => setEditing(false)}
              className="text-xs font-semibold text-d-on-surface-variant hover:text-d-error cursor-pointer"
            >
              ✕ Hủy bỏ
            </button>
          )}
        </div>

        {!editing ? (
          <div className="divide-y divide-d-border-subtle">
            <InfoRow
              icon={<MaterialIcon name="inventory_2" className="text-d-primary text-base" />}
              label="Họ và tên"
              value={profile?.fullName}
            />
            <InfoRow
              icon={<MaterialIcon name="notifications" className="text-d-primary text-base" />}
              label="Địa chỉ email"
              value={profile?.email}
            />
            <InfoRow
              icon={<MaterialIcon name="local_shipping" className="text-d-primary text-base" />}
              label="Số điện thoại"
              value={profile?.phone || '(Chưa cập nhật)'}
            />
          </div>
        ) : (
          <div className="p-6 space-y-4">
            <div>
              <label htmlFor="seller-fullname" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Họ và tên
              </label>
              <input
                id="seller-fullname"
                value={form.fullName}
                onChange={(e) => setForm({ ...form, fullName: e.target.value })}
                className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
              />
            </div>

            <div>
              <label htmlFor="seller-phone" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Số điện thoại
              </label>
              <input
                id="seller-phone"
                value={form.phone}
                onChange={(e) => setForm({ ...form, phone: e.target.value })}
                placeholder="0909 xxx xxx"
                className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
              />
            </div>

            <div className="pt-2">
              <button
                type="button"
                onClick={() => updateMutation.mutate(form)}
                disabled={updateMutation.isPending}
                className="w-full rounded-full bg-d-primary hover:bg-[#385500] text-d-on-primary font-bold py-3 text-sm transition-all shadow-sm active:scale-95 disabled:opacity-50 flex items-center justify-center gap-2 cursor-pointer"
              >
                {updateMutation.isPending ? (
                  <Loader2 size={18} className="animate-spin" />
                ) : (
                  <span>Lưu thông tin liên hệ</span>
                )}
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Thông tin tài khoản ngân hàng */}
      <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl shadow-sm overflow-hidden">
        <div className="px-6 py-4 border-b border-d-border-subtle bg-d-surface-container-low flex justify-between items-center">
          <div>
            <h3 className="text-sm font-bold text-d-on-surface">
              Tài khoản ngân hàng nhận tiền
            </h3>
            <p className="text-xs text-d-on-surface-variant mt-0.5">
              Dùng để kho vựa chuyển tiền thanh toán tiền bán phế liệu
            </p>
          </div>
        </div>

        {!editing ? (
          <div className="divide-y divide-d-border-subtle">
            <InfoRow label="Ngân hàng" value={profile?.bankName || '(Chưa cập nhật)'} />
            <InfoRow label="Số tài khoản" value={profile?.bankAccountNumber || '(Chưa cập nhật)'} />
            <InfoRow label="Tên chủ tài khoản" value={profile?.bankAccountName || '(Chưa cập nhật)'} />
            {profile?.bankQrUrl && (
              <div className="p-6 flex flex-col items-center gap-2 bg-d-surface-container-low">
                <span className="text-xs font-semibold text-d-on-surface-variant">
                  Mã QR chuyển khoản cá nhân:
                </span>
                <img
                  src={profile.bankQrUrl}
                  alt="QR Code"
                  className="w-36 h-36 rounded-xl object-contain border border-d-border-subtle bg-white p-2 shadow-xs"
                />
              </div>
            )}
          </div>
        ) : (
          <div className="p-6 space-y-4">
            <div>
              <label htmlFor="seller-bankname" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Tên Ngân hàng
              </label>
              <input
                id="seller-bankname"
                value={form.bankName}
                onChange={(e) => setForm({ ...form, bankName: e.target.value })}
                placeholder="VD: Vietcombank, MB Bank, Techcombank..."
                className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
              />
            </div>

            <div>
              <label htmlFor="seller-bankacc" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Số tài khoản
              </label>
              <input
                id="seller-bankacc"
                value={form.bankAccountNumber}
                onChange={(e) => setForm({ ...form, bankAccountNumber: e.target.value })}
                placeholder="Nhập số tài khoản"
                className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
              />
            </div>

            <div>
              <label htmlFor="seller-bankowner" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Tên chủ tài khoản (Viết in hoa không dấu)
              </label>
              <input
                id="seller-bankowner"
                value={form.bankAccountName}
                onChange={(e) => setForm({ ...form, bankAccountName: e.target.value })}
                placeholder="VD: NGUYEN VAN A"
                className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
              />
            </div>

            <div>
              <label className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Ảnh mã QR thanh toán (Tải lên Cloudinary)
              </label>
              {form.bankQrUrl ? (
                <div className="flex items-start gap-4">
                  <img
                    src={form.bankQrUrl}
                    alt="QR preview"
                    className="w-28 h-28 rounded-xl object-contain border border-d-border-subtle bg-white p-2"
                  />
                  <button
                    type="button"
                    onClick={() => setForm({ ...form, bankQrUrl: '' })}
                    className="text-xs text-d-error hover:underline font-semibold mt-1 cursor-pointer"
                  >
                    ✕ Xóa ảnh QR
                  </button>
                </div>
              ) : (
                <div className="flex items-center gap-3">
                  <label className="cursor-pointer inline-flex items-center gap-2 text-xs font-semibold text-d-primary bg-d-surface-container hover:bg-d-surface-container-high border border-d-border-subtle px-4 py-2.5 rounded-xl transition-all">
                    <MaterialIcon name="inventory_2" className="text-base" />
                    <span>Chọn ảnh mã QR từ máy</span>
                    <input
                      type="file"
                      accept="image/*"
                      className="hidden"
                      onChange={async (e) => {
                        if (e.target.files && e.target.files[0]) {
                          setUploadingQr(true);
                          try {
                            const url = await sellerApi.uploadImage(e.target.files[0]);
                            setForm({ ...form, bankQrUrl: url });
                            toast.success('Tải ảnh QR thành công');
                          } catch {
                            toast.error('Lỗi khi tải ảnh lên Cloudinary');
                          } finally {
                            setUploadingQr(false);
                          }
                        }
                      }}
                    />
                  </label>
                  {uploadingQr && (
                    <span className="text-xs text-d-on-surface-variant flex items-center gap-1">
                      <Loader2 size={14} className="animate-spin text-d-primary" />
                      <span>Đang tải ảnh lên...</span>
                    </span>
                  )}
                </div>
              )}
            </div>

            <div className="pt-2">
              <button
                type="button"
                onClick={() => updateMutation.mutate(form)}
                disabled={updateMutation.isPending}
                className="w-full rounded-full bg-d-primary hover:bg-[#385500] text-d-on-primary font-bold py-3 text-sm transition-all shadow-sm active:scale-95 disabled:opacity-50 flex items-center justify-center gap-2 cursor-pointer"
              >
                {updateMutation.isPending ? (
                  <Loader2 size={18} className="animate-spin" />
                ) : (
                  <span>Lưu thông tin ngân hàng</span>
                )}
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Bảo mật & Đổi mật khẩu */}
      <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl shadow-sm overflow-hidden">
        <div className="flex items-center justify-between px-6 py-4 border-b border-d-border-subtle bg-d-surface-container-low">
          <div className="flex items-center gap-2.5">
            <KeyRound size={17} className="text-d-primary" />
            <div>
              <h3 className="text-sm font-bold text-d-on-surface">Bảo mật & Đổi mật khẩu</h3>
              <p className="text-xs text-d-on-surface-variant mt-0.5">
                Cập nhật mật khẩu định kỳ để bảo vệ tài khoản của bạn
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={() => {
              setShowPasswordSection((prev) => !prev);
              setPwdForm({ currentPassword: '', newPassword: '', confirmPassword: '' });
            }}
            className="inline-flex items-center gap-1.5 text-xs font-semibold text-d-primary hover:underline cursor-pointer"
          >
            {showPasswordSection ? '✕ Đóng' : 'Đổi mật khẩu'}
          </button>
        </div>

        {!showPasswordSection ? (
          <div className="px-6 py-4 flex items-center justify-between text-sm">
            <span className="text-xs text-d-on-surface-variant font-medium">Mật khẩu đăng nhập</span>
            <span className="font-semibold text-d-on-surface tracking-widest">••••••••••••</span>
          </div>
        ) : (
          <form onSubmit={handlePasswordSubmit} className="p-6 space-y-4">
            <div>
              <label htmlFor="current-password" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Mật khẩu hiện tại
              </label>
              <div className="relative">
                <input
                  id="current-password"
                  type={showCurrentPwd ? 'text' : 'password'}
                  value={pwdForm.currentPassword}
                  onChange={(e) => setPwdForm({ ...pwdForm, currentPassword: e.target.value })}
                  placeholder="Nhập mật khẩu hiện tại"
                  autoComplete="current-password"
                  className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 pr-10 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
                />
                <button
                  type="button"
                  onClick={() => setShowCurrentPwd((v) => !v)}
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-d-on-surface-variant hover:text-d-on-surface cursor-pointer"
                  aria-label="Ẩn/hiện mật khẩu hiện tại"
                >
                  {showCurrentPwd ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </div>
            </div>

            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div>
                <label htmlFor="new-password" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                  Mật khẩu mới
                </label>
                <div className="relative">
                  <input
                    id="new-password"
                    type={showNewPwd ? 'text' : 'password'}
                    value={pwdForm.newPassword}
                    onChange={(e) => setPwdForm({ ...pwdForm, newPassword: e.target.value })}
                    placeholder="Nhập mật khẩu mới"
                    autoComplete="new-password"
                    className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 pr-10 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
                  />
                  <button
                    type="button"
                    onClick={() => setShowNewPwd((v) => !v)}
                    className="absolute right-3 top-1/2 -translate-y-1/2 text-d-on-surface-variant hover:text-d-on-surface cursor-pointer"
                    aria-label="Ẩn/hiện mật khẩu mới"
                  >
                    {showNewPwd ? <EyeOff size={16} /> : <Eye size={16} />}
                  </button>
                </div>
              </div>

              <div>
                <label htmlFor="confirm-password" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                  Xác nhận mật khẩu mới
                </label>
                <div className="relative">
                  <input
                    id="confirm-password"
                    type={showConfirmPwd ? 'text' : 'password'}
                    value={pwdForm.confirmPassword}
                    onChange={(e) => setPwdForm({ ...pwdForm, confirmPassword: e.target.value })}
                    placeholder="Nhập lại mật khẩu mới"
                    autoComplete="new-password"
                    className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 pr-10 text-sm text-d-on-surface focus:border-d-primary focus:ring-1 focus:ring-d-primary outline-none transition-all"
                  />
                  <button
                    type="button"
                    onClick={() => setShowConfirmPwd((v) => !v)}
                    className="absolute right-3 top-1/2 -translate-y-1/2 text-d-on-surface-variant hover:text-d-on-surface cursor-pointer"
                    aria-label="Ẩn/hiện mật khẩu xác nhận"
                  >
                    {showConfirmPwd ? <EyeOff size={16} /> : <Eye size={16} />}
                  </button>
                </div>
              </div>
            </div>

            <div className="rounded-xl bg-d-surface-container-low border border-d-border-subtle p-3.5 grid grid-cols-1 sm:grid-cols-2 gap-2">
              {pwdChecks.map((item) => (
                <div key={item.label} className="flex items-center gap-2 text-xs">
                  <CheckCircle2
                    size={14}
                    className={item.ok ? 'text-emerald-600 shrink-0' : 'text-d-on-surface-variant/40 shrink-0'}
                  />
                  <span className={item.ok ? 'text-emerald-700 font-medium' : 'text-d-on-surface-variant'}>
                    {item.label}
                  </span>
                </div>
              ))}
            </div>

            <div className="pt-1 flex justify-end gap-3">
              <button
                type="button"
                onClick={() => {
                  setShowPasswordSection(false);
                  setPwdForm({ currentPassword: '', newPassword: '', confirmPassword: '' });
                }}
                disabled={changePasswordMutation.isPending}
                className="px-5 py-2.5 rounded-full border border-d-border-subtle text-xs font-semibold text-d-on-surface-variant hover:bg-d-surface-container transition-all cursor-pointer"
              >
                Hủy
              </button>
              <button
                type="submit"
                disabled={changePasswordMutation.isPending}
                className="px-6 py-2.5 rounded-full bg-d-primary hover:bg-[#385500] text-d-on-primary font-bold text-xs transition-all shadow-sm active:scale-95 disabled:opacity-50 flex items-center gap-2 cursor-pointer"
              >
                {changePasswordMutation.isPending ? (
                  <>
                    <Loader2 size={15} className="animate-spin" />
                    <span>Đang cập nhật...</span>
                  </>
                ) : (
                  <span>Cập nhật mật khẩu</span>
                )}
              </button>
            </div>
          </form>
        )}
      </div>

      {/* Thông tin trạng thái tài khoản */}
      <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl shadow-sm overflow-hidden divide-y divide-d-border-subtle">
        <div className="px-6 py-4 bg-d-surface-container-low">
          <h3 className="text-sm font-bold text-d-on-surface">Trạng thái tài khoản</h3>
        </div>
        <InfoRow label="Vai trò hệ thống" value="Người bán (Seller)" />
        <InfoRow
          label="Tình trạng"
          value={profile?.isActive !== false ? '✅ Đang hoạt động' : '⛔ Đang bị khóa'}
        />
        <InfoRow
          label="Ngày tham gia"
          value={
            profile?.createdAt
              ? new Date(profile.createdAt).toLocaleDateString('vi-VN')
              : '–'
          }
        />
      </div>

      {/* Vùng nguy hiểm: Vô hiệu hóa tài khoản */}
      <div className="bg-red-50/50 dark:bg-red-950/15 border border-red-200 dark:border-red-900/50 rounded-2xl shadow-sm overflow-hidden">
        <div className="px-6 py-4 border-b border-red-200/80 dark:border-red-900/40 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
          <div className="flex items-start gap-2.5">
            <ShieldAlert size={18} className="text-red-600 shrink-0 mt-0.5" />
            <div>
              <h3 className="text-sm font-bold text-red-700 dark:text-red-400">
                Vô hiệu hóa tài khoản
              </h3>
              <p className="text-xs text-red-600/85 dark:text-red-300/80 mt-0.5">
                Tạm ngưng quyền truy cập tài khoản người bán của bạn trên hệ thống ReTrack.
              </p>
            </div>
          </div>
          {!showDeactivateModal && (
            <button
              type="button"
              onClick={() => {
                setDeactivateForm({ currentPassword: '', reason: '', confirmed: false });
                setShowDeactivateModal(true);
              }}
              className="shrink-0 px-4 py-2 rounded-full border border-red-300 bg-white hover:bg-red-600 text-red-600 hover:text-white text-xs font-bold transition-all cursor-pointer"
            >
              Vô hiệu hóa tài khoản
            </button>
          )}
        </div>

        {showDeactivateModal && (
          <form onSubmit={handleDeactivateSubmit} className="p-6 space-y-4 bg-white dark:bg-d-surface-container-lowest">
            <div className="flex items-start gap-2.5 p-3.5 rounded-xl bg-amber-50 border border-amber-200 text-amber-900 text-xs leading-relaxed">
              <AlertTriangle size={16} className="text-amber-600 shrink-0 mt-0.5" />
              <div>
                <p className="font-bold mb-1">Lưu ý quan trọng trước khi tiếp tục:</p>
                <ul className="list-disc pl-4 space-y-0.5">
                  <li>Bạn sẽ bị đăng xuất ngay lập tức và không thể đăng nhập lại cho đến khi quản trị viên mở khóa.</li>
                  <li>Nếu đang có đơn thu gom hoặc phiên thanh lý chưa hoàn tất, bạn cần hoàn tất hoặc hủy trước khi vô hiệu hóa.</li>
                </ul>
              </div>
            </div>

            <div>
              <label htmlFor="deactivate-password" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Nhập mật khẩu hiện tại để xác nhận <span className="text-red-600">*</span>
              </label>
              <div className="relative">
                <input
                  id="deactivate-password"
                  type={showDeactivatePwd ? 'text' : 'password'}
                  value={deactivateForm.currentPassword}
                  onChange={(e) => setDeactivateForm({ ...deactivateForm, currentPassword: e.target.value })}
                  placeholder="Nhập mật khẩu của bạn"
                  autoComplete="current-password"
                  className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 pr-10 text-sm text-d-on-surface focus:border-red-500 focus:ring-1 focus:ring-red-500 outline-none transition-all"
                />
                <button
                  type="button"
                  onClick={() => setShowDeactivatePwd((v) => !v)}
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-d-on-surface-variant hover:text-d-on-surface cursor-pointer"
                  aria-label="Ẩn/hiện mật khẩu xác nhận"
                >
                  {showDeactivatePwd ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </div>
            </div>

            <div>
              <label htmlFor="deactivate-reason" className="text-xs font-semibold text-d-on-surface mb-1.5 block">
                Lý do vô hiệu hóa (Không bắt buộc)
              </label>
              <textarea
                id="deactivate-reason"
                rows={2}
                maxLength={500}
                value={deactivateForm.reason}
                onChange={(e) => setDeactivateForm({ ...deactivateForm, reason: e.target.value })}
                placeholder="Chia sẻ lý do để ReTrack cải thiện dịch vụ..."
                className="w-full rounded-xl border border-d-border-subtle bg-d-surface-container-lowest p-3 text-sm text-d-on-surface focus:border-red-500 focus:ring-1 focus:ring-red-500 outline-none transition-all resize-none"
              />
            </div>

            <label className="flex items-start gap-2.5 text-xs text-d-on-surface cursor-pointer select-none">
              <input
                type="checkbox"
                checked={deactivateForm.confirmed}
                onChange={(e) => setDeactivateForm({ ...deactivateForm, confirmed: e.target.checked })}
                className="mt-0.5 rounded border-d-border-subtle text-red-600 focus:ring-red-500"
              />
              <span>
                Tôi hiểu rằng tài khoản sẽ bị vô hiệu hóa và đăng xuất khỏi thiết bị này ngay sau khi xác nhận.
              </span>
            </label>

            <div className="pt-1 flex justify-end gap-3">
              <button
                type="button"
                onClick={() => setShowDeactivateModal(false)}
                disabled={deactivateMutation.isPending}
                className="px-5 py-2.5 rounded-full border border-d-border-subtle text-xs font-semibold text-d-on-surface-variant hover:bg-d-surface-container transition-all cursor-pointer"
              >
                Giữ lại tài khoản
              </button>
              <button
                type="submit"
                disabled={deactivateMutation.isPending || !deactivateForm.confirmed}
                className="px-6 py-2.5 rounded-full bg-red-600 hover:bg-red-700 text-white font-bold text-xs transition-all shadow-sm active:scale-95 disabled:opacity-50 flex items-center gap-2 cursor-pointer"
              >
                {deactivateMutation.isPending ? (
                  <>
                    <Loader2 size={15} className="animate-spin" />
                    <span>Đang xử lý...</span>
                  </>
                ) : (
                  <span>Xác nhận vô hiệu hóa</span>
                )}
              </button>
            </div>
          </form>
        )}
      </div>
    </div>
  );
}

function InfoRow({ icon, label, value }) {
  return (
    <div className="flex items-center justify-between px-6 py-4 text-sm">
      <div className="flex items-center gap-2.5">
        {icon}
        <span className="text-xs text-d-on-surface-variant font-medium">{label}</span>
      </div>
      <span className="font-semibold text-d-on-surface text-right">{value}</span>
    </div>
  );
}
