export const LIVE_INTERVAL = 5000;
export const LIST_INTERVAL = 15000;

// Chỉ đọc trạng thái máy chủ; giảm nhịp khi lỗi và không lặp lại lỗi quyền/truy cập.
export function syncInterval(query, interval = LIVE_INTERVAL) {
  if ([401, 403, 404].includes(query.state.error?.response?.status)) return false;
  return Math.min(30000, interval * 2 ** Math.min(query.state.fetchFailureCount ?? 0, 3));
}

export function campaignSyncInterval(query) {
  const data = query.state.data;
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
