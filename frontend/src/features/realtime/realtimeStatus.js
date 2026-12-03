// Trạng thái kênh realtime dùng chung: đang nối thì các màn hình không cần hỏi máy chủ định kỳ.
let connected = false;

export const isRealtimeConnected = () => connected;

/** Trả true khi trạng thái thực sự đổi. */
export function setRealtimeConnected(value) {
  const next = !!value;
  if (next === connected) return false;
  connected = next;
  return true;
}

/**
 * Nhịp hỏi máy chủ dự phòng: realtime đang nối và lần tải gần nhất thành công thì tắt (máy chủ tự báo thay đổi);
 * mất kết nối hoặc tải lỗi thì hỏi lại theo `ms`; lỗi quyền hoặc không còn dữ liệu thì dừng.
 */
export function pollUnlessPushed(query, ms, idle = false) {
  if ([401, 403, 404].includes(query.state.error?.response?.status ?? query.state.error?.status)) return false;
  if (connected && query.state.status !== 'error' && !query.state.fetchFailureCount) return idle;
  return ms;
}
