// Hàm thuần của Trung tâm xác minh (không phụ thuộc React để chạy được bằng node --test).

export const HOUR_MS = 60 * 60 * 1000;
export const DAY_MS = 24 * HOUR_MS;
// Cùng mốc với AdminVerificationRules.OverdueAfter ở máy chủ.
export const OVERDUE_AFTER_MS = 3 * DAY_MS;

export const TYPES = {
  depot: { label: 'Kho vựa', noun: 'kho vựa', nameLabel: 'Tên kho' },
  factory: { label: 'Nhà máy', noun: 'nhà máy', nameLabel: 'Tên nhà máy' },
};
export const parseType = (value) => (value === 'factory' ? 'factory' : 'depot');

export const STATUS_META = {
  SUBMITTED: { label: 'Chờ duyệt', tone: 'amber' },
  APPROVED: { label: 'Đã duyệt', tone: 'primary' },
  REJECTED: { label: 'Cần bổ sung', tone: 'red' },
};
export const statusMeta = (status) => STATUS_META[status] ?? { label: 'Không rõ', tone: 'slate' };

const elapsed = (submittedAt, now) => {
  const start = submittedAt ? new Date(submittedAt).getTime() : NaN;
  return Number.isNaN(start) ? null : Math.max(0, now - start);
};

export function waitingLabel(submittedAt, now = Date.now()) {
  const ms = elapsed(submittedAt, now);
  if (ms === null) return null;
  if (ms >= DAY_MS) return `đã chờ ${Math.floor(ms / DAY_MS)} ngày`;
  if (ms >= HOUR_MS) return `đã chờ ${Math.floor(ms / HOUR_MS)} giờ`;
  return 'đã chờ dưới 1 giờ';
}

export function isOverdue(item, now = Date.now()) {
  if (item?.status !== 'SUBMITTED') return false;
  const ms = elapsed(item.submittedAt, now);
  return ms !== null && ms > OVERDUE_AFTER_MS;
}

export function formatDateTime(value) {
  const date = value ? new Date(value) : null;
  return date && !Number.isNaN(date.getTime()) ? date.toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) : '—';
}

// Kho vựa: máy chủ yêu cầu ghi chú đối soát cả khi duyệt. Nhà máy: chỉ cần lý do khi từ chối.
export const reasonRequired = (type, approve) => !approve || type === 'depot';

export function reasonError(type, approve, reason) {
  if (!reasonRequired(type, approve)) return null;
  const length = (reason ?? '').trim().length;
  if (!approve && (length < 10 || length > 1000)) return 'Cần ghi lý do yêu cầu bổ sung từ 10 đến 1.000 ký tự.';
  if (approve && (length === 0 || length > 2000)) return 'Cần ghi kết quả đối soát, tối đa 2.000 ký tự.';
  return null;
}

export function emptyMessage(status, search) {
  if (search) return { title: 'Không tìm thấy hồ sơ phù hợp', description: 'Thử từ khóa khác: tên hoặc mã số thuế.' };
  if (status === 'SUBMITTED') return { title: 'Không có hồ sơ chờ duyệt', description: 'Mọi hồ sơ đã được xử lý. Hồ sơ mới sẽ xuất hiện tại đây.' };
  if (status === 'APPROVED') return { title: 'Chưa có hồ sơ đã duyệt', description: 'Hồ sơ được chấp thuận sẽ nằm ở mục này.' };
  if (status === 'REJECTED') return { title: 'Không có hồ sơ cần bổ sung', description: 'Chưa có hồ sơ nào bị yêu cầu bổ sung.' };
  return { title: 'Chưa có hồ sơ nào', description: 'Chưa có đơn vị nào nộp hồ sơ xác minh.' };
}

export const CHECKLISTS = {
  depot: [
    'Giấy tờ kinh doanh rõ ràng, còn hiệu lực',
    'Tên kho và địa chỉ khớp giấy tờ',
    'Mã số thuế khớp giấy tờ',
    'Ảnh kho thể hiện đúng cơ sở khai báo',
    'Số điện thoại liên hệ hợp lệ',
  ],
  factory: [
    'Giấy phép kinh doanh rõ ràng, còn hiệu lực',
    'Tên nhà máy và địa chỉ khớp giấy phép',
    'Mã số thuế khớp giấy phép',
    'Giấy phép môi trường phù hợp (nếu có)',
    'Số điện thoại liên hệ hợp lệ',
  ],
};

// Chuẩn hóa hai hợp đồng API cũ về cùng một dạng để dùng chung giao diện.
export function normalizeItem(type, raw) {
  const common = {
    id: raw.id, type, status: raw.status, taxCode: raw.taxCode, submittedAt: raw.submittedAt,
    reviewedAt: raw.reviewedAt, reviewedByName: raw.reviewedByName, reason: raw.reviewReason,
    ownerName: raw.ownerName, phone: raw.contactPhone,
  };
  if (type === 'depot') {
    const files = raw.files ?? [];
    return { ...common, name: raw.depotName, address: raw.depotAddress, note: raw.note, files, fileCount: files.length };
  }
  const files = [
    raw.businessLicenseUrl && { url: raw.businessLicenseUrl, name: 'Giấy phép kinh doanh', fileName: 'giay-phep-kinh-doanh' },
    raw.environmentalLicenseUrl && { url: raw.environmentalLicenseUrl, name: 'Giấy phép môi trường', fileName: 'giay-phep-moi-truong' },
  ].filter(Boolean);
  return { ...common, name: raw.companyName, address: raw.address, note: null, files, fileCount: files.length };
}
