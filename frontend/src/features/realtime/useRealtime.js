import { useEffect } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import api from '@/lib/axios';
import { useAuthStore } from '@/app/store/useAuthStore';
import { REALTIME_ROLES, queryKeysFor, realtimeUrl, retryDelayMs } from './realtimeRules';

/**
 * Giữ một kết nối SignalR cho Seller và Chủ kho: nhận tín hiệu "đã đổi" thì tải lại dữ liệu đang hiển thị.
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
        scopes.forEach((name) => queryKeysFor(name).forEach((queryKey) => client.invalidateQueries({ queryKey })));
        scopes.clear();
      }, 150);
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
        connection.onclose(() => scheduleStart());
        await connection.start();
        if (stopped) { await connection.stop(); return; }
        // Có thể đã lỡ tín hiệu trong lúc chưa nối được.
        if (attempt > 0) refresh('liquidation');
        attempt = 0;
      } catch {
        scheduleStart();
      }
    }

    start();
    return () => {
      stopped = true;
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
