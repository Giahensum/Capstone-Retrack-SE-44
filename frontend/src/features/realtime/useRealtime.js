import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import api from '@/lib/axios';
import { setRealtimeConnected } from './realtimeStatus';
import { useAuthStore } from '@/app/store/useAuthStore';
import { REALTIME_EVENT, REALTIME_ROLES, REALTIME_SCOPES, isNotificationKey, mergedQueryKeys, realtimeUrl, retryDelayMs } from './realtimeRules';

/**
 * Giữ một kết nối SignalR cho Seller, Chủ kho, Nhà máy và Admin: nhận tín hiệu "đã đổi" thì tải lại dữ liệu đang hiển thị.
 * Mất kết nối không làm hỏng chức năng: màn hình vẫn tự tải lại định kỳ.
 * JWT không đi lên URL: mỗi lần nối xin một vé dùng một lần qua API đã đăng nhập.
 */
export function useRealtime() {
  const client = useQueryClient();
  const token = useAuthStore((s) => s.token);
  const role = useAuthStore((s) => s.user?.role);

  useEffect(() => {
    const url = realtimeUrl(import.meta.env);
    if (!url || !token || !REALTIME_ROLES.includes(role)) return undefined;
    let stopped = false;
    let connection;
    let timer;
    let flush;
    let attempt = 0;
    const scopes = new Set();

    // Gộp nhiều tín hiệu sát nhau thành một lần tải lại.
    const refresh = (scope) => {
      scopes.add(scope);
      clearTimeout(flush);
      flush = setTimeout(() => {
        const changed = [...scopes];
        scopes.clear();
        mergedQueryKeys(changed).forEach((queryKey) => client.invalidateQueries({ queryKey }));
        if (changed.includes('notification')) client.invalidateQueries({ predicate: (query) => isNotificationKey(query.queryKey) });
        // Dữ liệu không nằm trong React Query (số liệu tổng quan Nhà máy) nghe sự kiện này.
        window.dispatchEvent(new CustomEvent(REALTIME_EVENT, { detail: { scopes: changed } }));
      }, 150);
    };

    // Đổi trạng thái nối: tải lại để lấy phần có thể đã lỡ và để các màn hình tính lại nhịp (tắt hoặc bật lại hỏi định kỳ).
    const setConnected = (value) => {
      if (setRealtimeConnected(value) && !stopped) REALTIME_SCOPES.forEach(refresh);
    };

    const scheduleStart = () => {
      if (stopped) return;
      clearTimeout(timer);
      timer = setTimeout(start, retryDelayMs(attempt++));
    };

    async function start() {
      try {
        // Nạp thư viện khi cần để trang đăng nhập và trang công khai không phải tải.
        const { HubConnectionBuilder, HttpTransportType, LogLevel } = await import('@microsoft/signalr');
        if (stopped) return;
        connection = new HubConnectionBuilder()
          .withUrl(url, {
            skipNegotiation: true,
            transport: HttpTransportType.WebSockets,
            accessTokenFactory: async () => (await api.post('/realtime/ticket')).data.data.ticket,
          })
          .configureLogging(LogLevel.None) // địa chỉ kết nối chứa vé, không ghi ra console
          .build();
        connection.on('changed', (message) => refresh(message?.scope));
        connection.onclose(() => { setConnected(false); scheduleStart(); });
        await connection.start();
        if (stopped) { await connection.stop(); return; }
        attempt = 0;
        setConnected(true);
      } catch {
        scheduleStart();
      }
    }

    start();
    return () => {
      stopped = true;
      setRealtimeConnected(false);
      clearTimeout(timer);
      clearTimeout(flush);
      connection?.stop().catch(() => {});
    };
  }, [token, role, client]);
}

export default function RealtimeBridge() {
  useRealtime();
  return null;
}
