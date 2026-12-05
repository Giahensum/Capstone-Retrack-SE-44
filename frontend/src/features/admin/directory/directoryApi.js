import api from '@/lib/axios';

// Danh bạ kho vựa và nhà máy (Admin). Chỉ unwrap ApiResponse<T> như các API admin khác.
const get = (url, params) => api.get(url, { params }).then((r) => r.data.data);

const resource = (base) => ({
  list: (params) => get(base, params),
  summary: () => get(`${base}/summary`),
  detail: (id) => get(`${base}/${id}`),
  setOwnerActive: (id, isActive) => api.patch(`${base}/${id}/owner-status`, { isActive }).then((r) => r.data),
});

export const depotDirectoryApi = resource('/admin/depots');
export const factoryDirectoryApi = resource('/admin/factories');
