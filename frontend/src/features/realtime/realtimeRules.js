// Quy tắc thuần cho kênh realtime (SignalR). Tín hiệu chỉ báo "dữ liệu đã đổi"; dữ liệu luôn tải lại qua API thường.

export const REALTIME_ROLES = ['SELLER', 'DEPOT_OWNER'];

// Vercel chỉ chuyển tiếp HTTP cho /api, không giữ được WebSocket, nên bản build nối thẳng tới API.
const PRODUCTION_URL = 'https://api.160.191.242.187.sslip.io/hubs/realtime';

/** VITE_REALTIME_URL ghi đè; đặt "off" để tắt. Chạy dev thì đi qua proxy của Vite. */
export function realtimeUrl(env) {
  const custom = env?.VITE_REALTIME_URL?.trim();
  if (custom) return custom.toLowerCase() === 'off' ? null : custom;
  return env?.DEV ? '/hubs/realtime' : PRODUCTION_URL;
}

/** Các nhóm dữ liệu cần tải lại theo loại tín hiệu. */
export function queryKeysFor(scope) {
  return scope === 'liquidation' ? [['liquidation-v2'], ['seller-liquidations-v2'], ['liquidation-esign']] : [];
}

/** Nối lại không giới hạn: chờ tăng dần, tối đa 30 giây. */
export function retryDelayMs(attempt) {
  return Math.min(30_000, 1000 * 2 ** Math.min(Math.max(attempt, 0), 5));
}
