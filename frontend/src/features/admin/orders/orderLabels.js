// Nhãn và hàm thuần cho trang giám sát. Trạng thái giữ đúng mã máy chủ; cờ "bị kẹt" do máy chủ tính.
const s = (label, tone, closed = false) => ({ label, tone, closed });

export const STATUS = {
  pickups: {
    PENDING: s('Chờ tiếp nhận', 'amber'),
    SCHEDULED: s('Đã lên lịch', 'blue'),
    IN_PROGRESS: s('Đang thu gom', 'blue'),
    WEIGHED: s('Chờ người bán xác nhận', 'amber'),
    SELLER_CONFIRMED: s('Người bán đã đồng ý', 'teal'),
    AWAITING_PAYMENT: s('Chờ thanh toán', 'amber'),
    PAYMENT_SENT: s('Chờ xác nhận nhận tiền', 'amber'),
    DONE: s('Hoàn tất', 'primary', true),
    CANCELLED: s('Đã hủy', 'slate', true),
  },
  batches: {
    DRAFT: s('Bản nháp', 'slate'),
    LISTED: s('Đang mở bán', 'blue'),
    MARKETPLACE: s('Trên chợ lô', 'blue'),
    PENDING_APPROVAL: s('Chờ nhà máy duyệt', 'amber'),
    PENDING_FACTORY: s('Chờ nhà máy phản hồi', 'amber'),
    READY_FOR_PICKUP: s('Sẵn sàng lấy hàng', 'teal'),
    TRANSPORT_READY: s('Sẵn sàng vận chuyển', 'teal'),
    ACCEPTED: s('Nhà máy đã nhận lô', 'teal'),
    IN_PROGRESS: s('Đang xử lý', 'blue'),
    IN_TRANSIT: s('Đang vận chuyển', 'blue'),
    DELIVERED: s('Đã giao, chờ nhận', 'amber'),
    RECEIVED: s('Nhà máy đã nhận hàng', 'blue'),
    WEIGHED: s('Đã cân, chờ KCS', 'blue'),
    VERIFIED: s('Đạt KCS', 'teal'),
    NEGOTIATING: s('Đang thương lượng', 'amber'),
    SETTLEMENT_PENDING: s('Chờ vựa đồng ý giá', 'amber'),
    SETTLEMENT_DISPUTED: s('Tranh chấp giá', 'red'),
    SETTLEMENT_ACCEPTED: s('Đã đồng ý giá', 'teal'),
    COMPLETED: s('Nhà máy báo đã trả', 'lime'),
    PAID: s('Vựa đã nhận tiền', 'primary', true),
    REJECTED: s('Bị từ chối', 'red', true),
    RETURN_REQUESTED: s('Yêu cầu trả hàng', 'amber'),
    RETURNING: s('Đang trả hàng', 'amber'),
    RETURNED: s('Đã trả hàng', 'slate', true),
    CANCELLED: s('Đã hủy', 'slate', true),
  },
  transport: {
    PENDING: s('Chờ tài xế', 'amber'),
    ACCEPTED: s('Tài xế đã nhận', 'teal'),
    PICKED_UP: s('Đã lấy hàng', 'blue'),
    IN_TRANSIT: s('Đang trên đường', 'blue'),
    ON_THE_WAY: s('Đang trên đường', 'blue'),
    EXTERNAL_WAITING: s('Chờ xe thuê ngoài', 'amber'),
    DELIVERED: s('Đã giao', 'primary', true),
  },
  liquidations: {
    PUBLISHED: s('Đang đăng', 'blue'),
    AWARDED: s('Có kho thắng', 'primary', true),
    NO_SALE: s('Không bán được', 'slate', true),
    CANCELLED: s('Đã hủy', 'slate', true),
  },
};

export const STAGE = {
  WAITING_BUYER_QUANTITY: 'Chờ kho đề xuất lượng',
  WAITING_SELLER_QUANTITY: 'Chờ người bán duyệt lượng',
  WAITING_BUYER_PAYMENT: 'Chờ kho thanh toán',
  WAITING_SELLER_CONFIRM: 'Chờ người bán xác nhận tiền',
  WAITING_HANDOVER: 'Chờ bàn giao',
  WAITING_OWNER_RECEIVE: 'Chờ kho nhận hàng',
  COMPLETED: 'Hoàn tất',
  DISPUTED: 'Chờ Admin xử lý',
  CANCELLED: 'Đã hủy',
};

export const PARTY = { SELLER: 'Người bán', DEPOT: 'Kho vựa', COLLECTOR: 'Nhân viên thu gom', FACTORY: 'Nhà máy', DRIVER: 'Tài xế' };

export const PAYMENT_METHOD = { BANK_TRANSFER: 'Chuyển khoản', CASH: 'Tiền mặt', OTHER: 'Khác' };

export const TABS = ['pickups', 'batches', 'transport', 'liquidations'];

export const tabFrom = (value) => (TABS.includes(value) ? value : TABS[0]);

export const statusInfo = (kind, status) => STATUS[kind]?.[status] ?? s(status || 'Chưa xác định', 'slate');

// Gộp số đếm theo trạng thái (đã tính trong database) thành hai nhóm cho thẻ số liệu.
export function splitCounts(kind, byStatus = []) {
  return byStatus.reduce((total, row) => {
    total[statusInfo(kind, row.status).closed ? 'closed' : 'open'] += row.count;
    return total;
  }, { open: 0, closed: 0 });
}

export const rangeInvalid = (from, to) => Boolean(from && to && from > to);

// Chỉ gửi tham số có giá trị để khóa cache ổn định và máy chủ dùng mặc định.
export function listParams({ status, from, to, search, stuckOnly, page, pageSize }) {
  const params = {};
  if (status) params.status = status;
  if (from) params.from = from;
  if (to) params.to = to;
  if (search?.trim()) params.search = search.trim();
  if (stuckOnly) params.stuckOnly = true;
  if (page) params.page = page;
  if (pageSize) params.pageSize = pageSize;
  return params;
}

export const shortCode = (id) => `#${String(id ?? '').slice(0, 8).toUpperCase()}`;

export const money = (value) => (value === null || value === undefined ? '—' : `${Number(value).toLocaleString('vi-VN')} đ`);

export const weight = (value) => (value === null || value === undefined ? '—' : `${Number(value).toLocaleString('vi-VN')} kg`);

export const dateTime = (value) => (value ? new Date(value).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour12: false }) : '—');

// DateOnly (yyyy-MM-dd) đổi trực tiếp, không qua múi giờ.
export const dateOnly = (value) => (value ? value.split('-').reverse().join('/') : '—');
