import api from '@/lib/axios';

// Admin API — mỏng, chỉ unwrap res.data.data theo ApiResponse<T> convention của backend
export const adminApi = {
  getFactoryVerifications: (params) => api.get('/admin/factory-verifications', { params }).then((r) => r.data.data),
  reviewFactoryVerification: (id, body) => api.patch(`/admin/factory-verifications/${id}`, body).then((r) => r.data),
  // Dashboard (UC-7.1)
  getDashboardStats: () => api.get('/admin/dashboard/stats').then((r) => r.data.data),

  // Users (UC-7.2, 7.3, 7.4)
  searchUsers: (params) => api.get('/admin/users', { params }).then((r) => r.data.data),
  getUser: (id) => api.get(`/admin/users/${id}`).then((r) => r.data.data),
  createUser: (dto) => api.post('/admin/users', dto).then((r) => r.data.data),
  updateUser: (id, dto) => api.put(`/admin/users/${id}`, dto).then((r) => r.data.data),
  setUserActive: (id, isActive) => api.patch(`/admin/users/${id}/status`, { isActive }).then((r) => r.data.data),
  deleteUser: (id) => api.delete(`/admin/users/${id}`).then((r) => r.data.data),

  // Market prices (UC-7.7)
  getMarketPrices: (materialType) => api.get('/admin/market-prices', { params: { materialType } }).then((r) => r.data.data),
  createMarketPrice: (dto) => api.post('/admin/market-prices', dto).then((r) => r.data.data),
  updateMarketPrice: (id, dto) => api.put(`/admin/market-prices/${id}`, dto).then((r) => r.data.data),
  deleteMarketPrice: (id) => api.delete(`/admin/market-prices/${id}`).then((r) => r.data.data),

  // Gói quản lý kho: tài khoản nhận tiền và doanh thu
  getPaymentAccount: () => api.get('/admin/subscriptions/payment-account').then((r) => r.data.data),
  updatePaymentAccount: (dto) => api.put('/admin/subscriptions/payment-account', dto).then((r) => r.data.data),
  getRevenue: (params) => api.get('/admin/subscriptions/revenue', { params }).then((r) => r.data.data),

  // Audit logs (UC-7.6)
  getAuditLogs: (params) => api.get('/admin/audit-logs', { params }).then((r) => r.data.data),
  // Phiên thanh lý nhiều hạng mục: báo bỏ mua chờ Admin quyết định tiếp tục/hủy (không phạt, không chuyển người thắng).
  getLiquidationDisputes: (params) => api.get('/admin/liquidations/disputes', { params }).then((r) => r.data.data),
  resolveLiquidationDispute: (id, dto) => api.post(`/admin/liquidations/disputes/${id}/resolve`, dto).then((r) => r.data.data),
};

export function apiErrorMessage(error, fallback = 'Đã xảy ra lỗi, vui lòng thử lại.') {
  return error?.response?.data?.message ?? fallback;
}
