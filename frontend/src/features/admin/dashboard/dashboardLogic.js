// Hàm thuần cho Dashboard Admin và huy hiệu menu (kiểm thử bằng node --test).

const QUEUE_ITEMS = [
  { key: 'depotVerifications', title: 'Hồ sơ kho vựa chờ duyệt', description: 'Đối soát giấy tờ rồi duyệt hoặc yêu cầu bổ sung.', to: '/admin/verifications?type=depot' },
  { key: 'factoryVerifications', title: 'Hồ sơ nhà máy chờ duyệt', description: 'Xác minh nhà máy trước khi được giao dịch với kho.', to: '/admin/verifications?type=factory' },
  { key: 'subscriptionOrders', title: 'Đơn gói dịch vụ chờ xác nhận', description: 'Chủ kho đã gửi chứng từ; kiểm tra tiền thực nhận rồi kích hoạt.', to: '/admin/billing' },
  { key: 'refundsRequested', title: 'Yêu cầu hoàn tiền gói chờ xử lý', description: 'Xem lý do và chứng từ, sau đó duyệt hoặc từ chối.', to: '/admin/billing' },
  { key: 'refundsAwaitingTransfer', title: 'Đã duyệt hoàn, chưa chuyển tiền', description: 'Trong mục Hoàn tiền gói, chọn trạng thái đã duyệt để chuyển hoặc đối soát.', to: '/admin/billing' },
  { key: 'liquidationDisputes', title: 'Báo bỏ mua thanh lý đang mở', description: 'Xem lý do và quyết định tiếp tục hoặc hủy thỏa thuận.', to: '/admin/liquidation-disputes' },
];

const count = (value) => (Number.isFinite(Number(value)) && Number(value) > 0 ? Math.trunc(Number(value)) : 0);

/** Chỉ giữ mục còn việc, theo thứ tự cố định. */
export function buildQueueItems(queue) {
  return QUEUE_ITEMS.map((item) => ({ ...item, count: count(queue?.[item.key]) })).filter((item) => item.count > 0);
}

/** Số trên huy hiệu menu; 0 thì AppShell không hiện huy hiệu. */
export function menuBadges(queue) {
  return {
    verifications: count(queue?.depotVerifications) + count(queue?.factoryVerifications),
    disputes: count(queue?.liquidationDisputes),
    billing: count(queue?.subscriptionOrders) + count(queue?.refundsRequested) + count(queue?.refundsAwaitingTransfer),
  };
}

export function newUserTrend(current, previous) {
  const diff = Number(current ?? 0) - Number(previous ?? 0);
  if (diff === 0) return 'Bằng 7 ngày trước đó';
  return `${diff > 0 ? 'Tăng' : 'Giảm'} ${Math.abs(diff).toLocaleString('vi-VN')} so với 7 ngày trước đó`;
}

export const PICKUP_CHART_LABELS = {
  PENDING: 'Chờ nhận đơn',
  SCHEDULED: 'Đã nhận đơn',
  IN_PROGRESS: 'Đang thu gom',
  WEIGHED: 'Chờ xác nhận cân',
  SELLER_CONFIRMED: 'Đã xác nhận cân',
  AWAITING_PAYMENT: 'Chờ chuyển tiền',
  PAYMENT_SENT: 'Chờ nhận tiền',
  DONE: 'Hoàn tất',
  CANCELLED: 'Đã hủy',
};

export const LOT_CHART_LABELS = {
  PUBLISHED: 'Đang công bố',
  AWARDED: 'Có người thắng',
  NO_SALE: 'Không bán được',
  CANCELLED: 'Đã hủy',
};

/**
 * Đổi { TRẠNG_THÁI: số } thành dòng biểu đồ theo thứ tự của bảng nhãn (vòng đời), trạng thái lạ xếp cuối và giữ mã gốc.
 * Các trạng thái cùng nhãn (ví dụ LISTED và MARKETPLACE) được cộng chung.
 */
export function statusRows(byStatus, labels) {
  const order = Object.keys(labels);
  const rank = (status) => { const i = order.indexOf(status); return i < 0 ? order.length : i; };
  const rows = new Map();
  Object.entries(byStatus ?? {})
    .filter(([, value]) => count(value) > 0)
    .sort(([a], [b]) => rank(a) - rank(b) || a.localeCompare(b))
    .forEach(([status, value]) => {
      const label = labels[status] ?? status;
      rows.set(label, (rows.get(label) ?? 0) + count(value));
    });
  return [...rows].map(([label, value]) => ({ label, value }));
}

export const sumRows = (rows) => rows.reduce((total, row) => total + row.value, 0);
