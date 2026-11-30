// Hàm thuần cho chuyển tiền hoàn gói tự động (chi hộ) và tài khoản ngân hàng nhận tiền của chủ kho.
// Lấy lại từ money-admin/moneyLabels.js và money-payee/payeeBank.js cũ, chỉ giữ phần cần cho hoàn tiền gói.
// Không import React/axios để kiểm thử được bằng `node --test`. Server vẫn là nơi quyết định cuối cùng.

/** Trạng thái lệnh chuyển tự động cho Admin (cột payout_status). */
export const PAYOUT_STATUS = {
  PROCESSING: { label: 'Đang chuyển', tone: 'blue', hint: 'Lệnh đã gửi, chờ ngân hàng xác nhận. Hệ thống tự đối soát mỗi 30 giây.' },
  PENDING: { label: 'Chờ gửi', tone: 'amber', hint: 'Chưa gửi được (ví dụ số dư tài khoản chi chưa đủ). Xử lý rồi bấm Thử lại.' },
  PAID: { label: 'Đã chuyển', tone: 'primary', hint: 'Tiền đã tới tài khoản chủ kho.' },
  FAILED: { label: 'Chuyển thất bại', tone: 'red', hint: 'Nhà cung cấp từ chối lệnh. Thử lại (dùng mã lệnh mới) hoặc chuyển tay.' },
  UNKNOWN: { label: 'Chưa rõ kết quả', tone: 'red', hint: 'Không biết lệnh đã tới ngân hàng chưa. Bấm Đối soát, không chuyển tay khi chưa đối soát.' },
  MANUAL: { label: 'Đã chuyển tay', tone: 'slate', hint: 'Admin đã chuyển tay và ghi nhận thay cho lệnh tự động.' },
};

export function payoutStatusMeta(status) {
  if (!status) return null;
  return PAYOUT_STATUS[status] ?? { label: status, tone: 'slate', hint: '' };
}

/** Thao tác Admin được phép theo trạng thái (khớp server). */
export function payoutActions(refund) {
  const status = refund?.payoutStatus ?? null;
  const approved = refund?.status === 'APPROVED';
  return {
    start: approved && !status,
    retry: approved && (status === 'PENDING' || status === 'FAILED'),
    reconcile: approved && (status === 'PROCESSING' || status === 'UNKNOWN'),
    manual: approved,
    // Lệnh có thể đang chạy ở nhà cung cấp: chuyển tay cần xác nhận rõ để tránh chi trùng.
    manualNeedsConfirm: approved && (status === 'PROCESSING' || status === 'UNKNOWN'),
  };
}

/** Kênh chi có dùng được không: mô phỏng luôn được; PAYOS cần đủ khóa. */
export function providerUsable(settings) {
  if (!settings) return false;
  return settings.provider === 'SIMULATED' || (settings.provider === 'PAYOS' && !!settings.payOsConfigured);
}

/** Mặc định "Duyệt và chuyển tự động" khi kênh chi dùng được và chủ kho có tài khoản đã duyệt. */
export function autoTransferDefault(refund, settings) {
  return providerUsable(settings) && refund?.payout?.ownerBankStatus === 'VERIFIED';
}

/** Trạng thái tài khoản ngân hàng (chủ kho và Admin). Mọi thay đổi đều chờ Admin duyệt, không có thời gian chờ. */
export const BANK_STATUS = {
  NONE: { label: 'Chưa có tài khoản', tone: 'slate' },
  INCOMPLETE: { label: 'Thiếu thông tin', tone: 'amber' },
  PENDING_VERIFICATION: { label: 'Chờ Admin duyệt', tone: 'amber' },
  VERIFIED: { label: 'Đã duyệt', tone: 'primary' },
  REJECTED: { label: 'Bị từ chối', tone: 'red' },
};

export function bankStatusMeta(status) {
  return BANK_STATUS[status || 'NONE'] ?? { label: status, tone: 'slate' };
}

export function validateBankForm({ bankBin, accountNumber, accountName }) {
  const errors = {};
  if (!/^\d{6}$/.test(bankBin ?? '')) errors.bankBin = 'Chọn ngân hàng.';
  if (!/^\d{6,20}$/.test((accountNumber ?? '').trim())) errors.accountNumber = 'Số tài khoản gồm 6 đến 20 chữ số, không có khoảng trắng.';
  const name = (accountName ?? '').trim();
  if (name.length < 2) errors.accountName = 'Nhập tên chủ tài khoản đúng như trên ngân hàng.';
  else if (name.length > 100) errors.accountName = 'Tên chủ tài khoản tối đa 100 ký tự.';
  return errors;
}

export function buildBankBody(form, banks = []) {
  const bank = banks.find((b) => b.bin === form.bankBin);
  return { bankName: bank?.name ?? '', bankBin: form.bankBin, accountNumber: form.accountNumber.trim(), accountName: form.accountName.trim() };
}

export const BANK_POLICY_TEXT = 'Tài khoản mới hoặc đã đổi cần Admin duyệt trước khi RETRACK chuyển tiền hoàn gói tự động; không có thời gian chờ.';

/** Giải thích trạng thái tài khoản cho chủ kho (không lộ chi tiết nhà cung cấp). */
export function bankHelpText(bank) {
  if (!bank || !bank.accountNumberMasked) return 'Bạn chưa nhập tài khoản nhận tiền hoàn gói. Cần nhập và được Admin duyệt để được hoàn tiền tự động.';
  switch (bank.status) {
    case 'VERIFIED': return 'Tài khoản đã được Admin duyệt; tiền hoàn gói sẽ chuyển vào tài khoản này.';
    case 'REJECTED': return 'Tài khoản bị Admin từ chối. Kiểm tra và nhập lại đúng thông tin để được duyệt lại.';
    default: return 'Tài khoản đang chờ Admin duyệt. Trong lúc chờ, Admin vẫn có thể chuyển tay khoản hoàn đã duyệt.';
  }
}

/** Khóa chuyển thử (hex 16 ký tự), giao diện giữ lại để gửi lại không chuyển trùng. */
export function newTestKey(random = Math.random) {
  return Array.from({ length: 16 }, () => Math.floor(random() * 16).toString(16)).join('');
}
