// Hàm thuần cho trang Audit logs: nhãn, tham số lọc và đối chiếu dữ liệu cũ/mới.
// Dữ liệu nhạy cảm đã được máy chủ che trước khi tới đây.

const ACTIONS = {
  CREATE: ['Tạo mới', 'primary'],
  UPDATE: ['Cập nhật', 'amber'],
  DELETE: ['Xóa', 'red'],
  ACTIVATE: ['Mở khóa', 'teal'],
  DEACTIVATE: ['Khóa', 'red'],
  MARK_PAID: ['Đánh dấu đã trả', 'teal'],
  GENERATE: ['Phát sinh', 'lime'],
  AUDIT_EXPORT: ['Xuất nhật ký', 'blue'],
  RENEW_CONTRACT: ['Gia hạn hợp đồng', 'blue'],
  REVIEW_FACTORY_VERIFICATION: ['Duyệt hồ sơ nhà máy', 'teal'],
  OWNER_BANK_UPDATED: ['Đổi tài khoản ngân hàng', 'amber'],
  OWNER_BANK_VERIFIED: ['Xác nhận tài khoản ngân hàng', 'teal'],
  OWNER_BANK_REJECTED: ['Từ chối tài khoản ngân hàng', 'red'],
  PAYOUT_SETTINGS_UPDATED: ['Đổi cấu hình chi hộ', 'amber'],
  PAYOUT_TEST_TRANSFER: ['Chuyển tiền thử', 'blue'],
  SUBSCRIPTION_PRICE_UPDATED: ['Đổi giá gói', 'amber'],
  SUBSCRIPTION_TRIAL_STARTED: ['Bắt đầu dùng thử', 'lime'],
  SUBSCRIPTION_ORDER_CREATED: ['Tạo đơn gói', 'primary'],
  SUBSCRIPTION_PROOF_SUBMITTED: ['Gửi chứng từ gói', 'blue'],
  SUBSCRIPTION_PROOF_REJECTED: ['Từ chối chứng từ gói', 'red'],
  SUBSCRIPTION_ACTIVATED: ['Kích hoạt gói', 'teal'],
  SUBSCRIPTION_LATE_PAYMENT: ['Tiền về muộn', 'amber'],
  SUBSCRIPTION_REFUND_REQUESTED: ['Yêu cầu hoàn tiền', 'amber'],
  SUBSCRIPTION_REFUND_APPROVED: ['Duyệt hoàn tiền', 'teal'],
  SUBSCRIPTION_REFUND_REJECTED: ['Từ chối hoàn tiền', 'red'],
  SUBSCRIPTION_REFUND_TRANSFERRED: ['Đã chuyển tiền hoàn', 'teal'],
  SUBSCRIPTION_REFUND_PAYOUT_PAID: ['Chi hộ hoàn tiền thành công', 'teal'],
};

const ENTITIES = {
  User: 'Người dùng',
  users: 'Tài khoản ngân hàng người dùng',
  MarketPrice: 'Giá thị trường',
  SystemConfig: 'Cấu hình hệ thống',
  system_configs: 'Cấu hình chi hộ',
  PlatformPaymentAccount: 'Tài khoản nhận tiền gói',
  PlatformInvoice: 'Hóa đơn nền tảng',
  Factory: 'Nhà máy',
  FactoryDepotPartnership: 'Hợp đồng đối tác',
  depot_subscriptions: 'Gói quản lý kho',
  depot_subscription_refunds: 'Hoàn tiền gói',
  payout_test: 'Chuyển tiền thử',
  AuditLog: 'Nhật ký hệ thống',
};

const own = (map, key) => (Object.hasOwn(map, key) ? map[key] : undefined);

// Mã chưa có nhãn vẫn hiện nguyên mã để không che mất thông tin.
export const actionLabel = (action) => own(ACTIONS, action)?.[0] ?? action ?? '—';
export const actionTone = (action) => own(ACTIONS, action)?.[1] ?? 'slate';
export const entityLabel = (entity) => own(ENTITIES, entity) ?? entity ?? '—';

export const EMPTY_FILTERS = Object.freeze({ entityName: '', action: '', userId: '', from: '', to: '', search: '' });

export function buildParams(filters) {
  return Object.fromEntries(Object.entries(filters)
    .map(([key, value]) => [key, typeof value === 'string' ? value.trim() : value])
    .filter(([, value]) => value !== '' && value != null));
}

export function dateRangeError(from, to) {
  return from && to && from > to ? 'Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.' : '';
}

export function actionsFor(options, entityName) {
  if (!options) return [];
  if (!entityName) return options.actions ?? [];
  return options.entities?.find((e) => e.name === entityName)?.actions ?? [];
}

const isPlainObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);

// Parse an toàn: chỉ nhận đối tượng JSON; còn lại giữ nguyên văn.
export function parseSnapshot(raw) {
  if (raw == null || String(raw).trim() === '') return { empty: true, ok: true, value: {} };
  try {
    const value = JSON.parse(raw);
    return isPlainObject(value) ? { empty: false, ok: true, value } : { empty: false, ok: false, value: null };
  } catch {
    return { empty: false, ok: false, value: null };
  }
}

function flatten(value, prefix, out, depth) {
  for (const [key, child] of Object.entries(value)) {
    const path = prefix ? `${prefix}.${key}` : key;
    if (isPlainObject(child) && depth < 4 && Object.keys(child).length > 0) flatten(child, path, out, depth + 1);
    else out.set(path, child);
  }
  return out;
}

export function displayValue(value) {
  if (value === undefined) return '—';
  if (value === null) return 'null';
  if (typeof value === 'boolean') return value ? 'Có' : 'Không';
  if (typeof value === 'object') return JSON.stringify(value);
  return String(value) === '' ? '(trống)' : String(value);
}

export function compareSnapshots(oldData, newData) {
  const before = parseSnapshot(oldData);
  const after = parseSnapshot(newData);
  if (!before.ok || !after.ok) return { mode: 'raw', rows: [], oldText: oldData ?? '', newText: newData ?? '' };
  const left = flatten(before.value, '', new Map(), 0);
  const right = flatten(after.value, '', new Map(), 0);
  const rows = [...new Set([...left.keys(), ...right.keys()])].map((field) => {
    const a = displayValue(left.get(field));
    const b = displayValue(right.get(field));
    // Chỉ đánh dấu thay đổi khi có cả bản cũ lẫn bản mới để so.
    return { field, before: a, after: b, changed: !before.empty && !after.empty && a !== b };
  });
  return { mode: 'table', rows, hasBefore: !before.empty, hasAfter: !after.empty, oldText: oldData ?? '', newText: newData ?? '' };
}

export function summarize(log) {
  const result = compareSnapshots(log.oldData, log.newData);
  if (result.mode === 'raw') return (result.newText || result.oldText).slice(0, 120);
  if (result.rows.length === 0) return 'Không kèm dữ liệu';
  const changed = result.rows.filter((r) => r.changed);
  const list = changed.length ? changed : result.rows;
  const names = list.slice(0, 3).map((r) => r.field).join(', ');
  const more = list.length > 3 ? ` +${list.length - 3}` : '';
  return `${changed.length ? `Đổi ${changed.length} trường` : `${list.length} trường`}: ${names}${more}`;
}
