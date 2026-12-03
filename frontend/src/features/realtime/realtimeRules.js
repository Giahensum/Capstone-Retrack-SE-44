// Quy tắc thuần cho kênh realtime (SignalR). Tín hiệu chỉ báo "dữ liệu đã đổi"; dữ liệu luôn tải lại qua API thường.

export const REALTIME_EVENT = 'retrack:realtime';
export const REALTIME_ROLES = ['SELLER', 'DEPOT_OWNER', 'FACTORY', 'ADMIN'];

// Vercel chỉ chuyển tiếp HTTP cho /api, không giữ được WebSocket, nên bản build nối thẳng tới API.
const PRODUCTION_URL = 'https://api.160.191.242.187.sslip.io/hubs/realtime';

/** VITE_REALTIME_URL ghi đè; đặt "off" để tắt. Chạy dev thì đi qua proxy của Vite. */
export function realtimeUrl(env) {
  const custom = env?.VITE_REALTIME_URL?.trim();
  if (custom) return custom.toLowerCase() === 'off' ? null : custom;
  return env?.DEV ? '/hubs/realtime' : PRODUCTION_URL;
}

const KEYS = {
  liquidation: [['liquidation-v2'], ['seller-liquidations-v2'], ['liquidation-esign']],
  pickup: [['depot'], ['seller-requests'], ['seller-request'], ['seller-stats']],
  batch: [['depot'], ['factory']],
  partnership: [['depot'], ['factory'], ['partnership-esign']],
  shift: [['depot']],
  price: [['depot']],
  admin: [['admin']],
  notification: [],
};

export const REALTIME_SCOPES = Object.keys(KEYS);

/** Các nhóm dữ liệu cần tải lại theo loại tín hiệu. Thông báo lọc riêng bằng `isNotificationKey`. */
export function queryKeysFor(scope) {
  return KEYS[scope] ?? [];
}

/** Khóa của chuông, số chưa đọc và danh sách thông báo ở cả ba khu vực. */
export function isNotificationKey(key) {
  if (!Array.isArray(key)) return false;
  const [area, second, , path] = key;
  if (typeof area === 'string' && area.startsWith('seller-notifications')) return true;
  if (area === 'factory') return second === 'notifications';
  return area === 'depot' && typeof path === 'string' && path.startsWith('notifications');
}

/** Gộp khóa của nhiều loại tín hiệu, bỏ trùng để mỗi nhóm chỉ tải lại một lần. */
export function mergedQueryKeys(scopes) {
  const unique = new Map([...scopes].flatMap(queryKeysFor).map((key) => [key.join('/'), key]));
  return [...unique.values()];
}

/** Nối lại không giới hạn: chờ tăng dần, tối đa 30 giây. */
export function retryDelayMs(attempt) {
  return Math.min(30_000, 1000 * 2 ** Math.min(Math.max(attempt, 0), 5));
}
