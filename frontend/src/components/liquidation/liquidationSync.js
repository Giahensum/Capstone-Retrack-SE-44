import { isRealtimeConnected } from '../../features/realtime/realtimeStatus.js';

export const LIVE_INTERVAL = 5000;
export const LIST_INTERVAL = 15000;
const MAX_BOUNDARY_WAIT = 300000;
const CLOSING_CHECK = 15000;

// Realtime đang nối và dữ liệu đang tải bình thường: không hỏi máy chủ định kỳ nữa (máy chủ tự báo khi có thay đổi).
const pushed = (query) => isRealtimeConnected() && query.state.status !== 'error' && !query.state.fetchFailureCount;

/**
 * Mốc giờ của phiên (mở khảo sát, mở/đóng trả giá) không tạo thay đổi dữ liệu nên realtime không báo: hẹn tải lại đúng lúc tới mốc.
 * Tính theo giờ máy chủ để không lệch đồng hồ máy người dùng. Không còn mốc nào thì trả false.
 */
export function untilNextPhase(campaigns, fetchedAt, now = Date.now()) {
  let wait = Infinity;
  for (const c of campaigns ?? []) {
    if (!c) continue;
    const server = Date.parse(c.serverTime);
    const current = Number.isFinite(server) && fetchedAt ? server + (now - fetchedAt) : now;
    for (const key of ['surveyStart', 'surveyEnd', 'biddingStart', 'biddingEnd']) {
      const at = Date.parse(c[key]);
      if (at > current) wait = Math.min(wait, at - current + 500);
    }
    if (c.phase === 'CLOSING') wait = Math.min(wait, CLOSING_CHECK);
  }
  return Number.isFinite(wait) ? Math.min(wait, MAX_BOUNDARY_WAIT) : false;
}

// Chỉ đọc trạng thái máy chủ; giảm nhịp khi lỗi và không lặp lại lỗi quyền/truy cập.
export function syncInterval(query, interval = LIVE_INTERVAL) {
  if ([401, 403, 404].includes(query.state.error?.response?.status) || pushed(query)) return false;
  return Math.min(30000, interval * 2 ** Math.min(query.state.fetchFailureCount ?? 0, 3));
}

export function campaignSyncInterval(query) {
  const data = query.state.data;
  if (data && pushed(query)) return untilNextPhase([data.campaign], query.state.dataUpdatedAt);
  const active = !data || ['UPCOMING', 'SURVEY', 'BIDDING', 'CLOSING'].includes(data.campaign?.phase) ||
    data.agreements?.some(a => !['COMPLETED', 'CANCELLED'].includes(a.stage));
  return syncInterval(query, active ? LIVE_INTERVAL : 30000);
}

export function agreementSyncInterval(query) {
  const data = query.state.data;
  if (data?.stage === 'CANCELLED' || data?.stage === 'COMPLETED' && data?.receiptStatus === 'POSTED') return false;
  return syncInterval(query);
}

export function signingSyncInterval(query) {
  const data = query.state.data;
  if (data && (!data.configured || data.legacyAllowed || data.state === 'COMPLETED')) return false;
  return syncInterval(query);
}

/** Danh sách phiên: có realtime thì chỉ chờ mốc giờ gần nhất; mất kết nối thì hỏi lại theo nhịp danh sách. */
export function listSyncInterval(query) {
  if (pushed(query) && query.state.data) return untilNextPhase(query.state.data.items, query.state.dataUpdatedAt);
  return syncInterval(query, LIST_INTERVAL);
}
