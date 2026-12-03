// Hàm thuần cho trang danh bạ kho vựa và nhà máy (kiểm thử bằng node --test).

export const VERIFICATION = {
  UNVERIFIED: { label: 'Chưa xác minh', tone: 'slate' },
  SUBMITTED: { label: 'Chờ duyệt', tone: 'amber' },
  APPROVED: { label: 'Đã xác minh', tone: 'primary' },
  REJECTED: { label: 'Cần bổ sung', tone: 'red' },
};

export const SUBSCRIPTION = {
  ACTIVE: { label: 'Đang dùng', tone: 'primary' },
  EXPIRING: { label: 'Sắp hết hạn', tone: 'amber' },
  EXPIRED: { label: 'Hết hạn', tone: 'red' },
  NONE: { label: 'Chưa mua', tone: 'slate' },
};

export const verificationMeta = (status) => VERIFICATION[status] ?? { label: status || '—', tone: 'slate' };

export function subscriptionMeta(status, isTrial = false) {
  const meta = SUBSCRIPTION[status] ?? { label: status || '—', tone: 'slate' };
  return isTrial ? { ...meta, label: `${meta.label} (dùng thử)` } : meta;
}

export function formatDay(value) {
  if (!value) return '—';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '—' : date.toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric' });
}

/** Chỉ gửi bộ lọc có giá trị. */
export function directoryParams(filters, pageSize) {
  const params = { page: filters.page, pageSize };
  for (const key of ['search', 'verification', 'subscription', 'ownerStatus']) {
    const value = filters[key]?.trim();
    if (value) params[key] = value;
  }
  return params;
}

export const lastPage = (totalCount, pageSize) => Math.max(1, Math.ceil(totalCount / pageSize));

/** Nội dung hộp xác nhận khóa/mở: nêu rõ phạm vi ảnh hưởng trước khi Admin đồng ý. */
export function ownerStatusImpact(kind, detail) {
  const place = kind === 'depot' ? 'kho' : 'nhà máy';
  const others = detail.otherSites?.length
    ? `Tài khoản này còn sở hữu: ${detail.otherSites.map((s) => s.name).join(', ')}. Tất cả đều bị ảnh hưởng.`
    : null;
  if (!detail.owner.isActive) {
    return [
      `Chủ ${place} đăng nhập lại được và các thao tác bị chặn do tài khoản khóa sẽ hoạt động trở lại.`,
      'Trạng thái xác minh, hạn gói và các đơn hiện có được giữ nguyên.',
      others,
    ].filter(Boolean);
  }
  const lines = kind === 'depot'
    ? [
      'Chủ kho bị chặn ngay ở mọi phiên đăng nhập và không đăng nhập lại được.',
      'Nhân viên thu gom và tài xế của kho không thao tác nghiệp vụ được; người bán không tạo được yêu cầu thu gom mới tới kho.',
      `Đang có ${detail.openPickupCount} đơn thu gom và ${detail.openBatchCount} lô chưa kết thúc: không tự hủy, không tự hoàn tiền, sẽ dừng ở bước cần phía kho.`,
      'Hạn gói dịch vụ vẫn tính tiếp. Tin đăng lô và phiên thanh lý đã mở không tự đóng.',
    ]
    : [
      'Chủ nhà máy bị chặn ngay ở mọi phiên đăng nhập và không đăng nhập lại được.',
      'Kho không gửi được đề nghị mới trực tiếp tới nhà máy; chuyến chưa có tài xế đến nhà máy không còn trong danh sách nhận.',
      `Đang có ${detail.openBatchCount} lô chưa kết thúc: không tự hủy, không tự thanh toán, sẽ dừng ở bước cần phía nhà máy.`,
      'Hợp đồng đối tác được giữ nguyên.',
    ];
  return others ? [...lines, others] : lines;
}
