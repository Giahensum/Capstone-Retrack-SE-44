import { useEffect } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '@/hooks/useAuth';
import { ADMIN_OVERVIEW_KEY, dashboardApi } from './dashboardApi';
import { menuBadges } from './dashboardLogic';
import { pollUnlessPushed } from '@/features/realtime/realtimeStatus';

/**
 * Số việc đang chờ cho huy hiệu menu. Chỉ AdminLayout dùng hook này nên chỉ gọi khi đang ở khu Admin;
 * làm mới mỗi 60 giây (tạm dừng khi tab ẩn) và ngay sau một thao tác ghi thành công.
 */
export function useAdminPending() {
  const { role } = useAuth();
  const client = useQueryClient();
  const query = useQuery({
    queryKey: ADMIN_OVERVIEW_KEY,
    queryFn: dashboardApi.getOverview,
    enabled: role === 'ADMIN',
    refetchInterval: (q) => pollUnlessPushed(q, 60_000),
  });

  useEffect(() => client.getMutationCache().subscribe((event) => {
    if (event.type === 'updated' && event.action.type === 'success') client.invalidateQueries({ queryKey: ADMIN_OVERVIEW_KEY });
  }), [client]);

  return { queue: query.data?.queue, badges: menuBadges(query.data?.queue) };
}
