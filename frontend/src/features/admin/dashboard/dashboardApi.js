import api from '@/lib/axios';

export const ADMIN_OVERVIEW_KEY = ['admin', 'dashboard', 'overview'];

export const dashboardApi = {
  // Hàng đợi "Cần xử lý ngay" và KPI mở rộng; huy hiệu menu dùng chung dữ liệu này.
  getOverview: () => api.get('/admin/dashboard/overview').then((r) => r.data.data),
};
