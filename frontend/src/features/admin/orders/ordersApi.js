import api from '@/lib/axios';

// API giám sát đơn hàng và giao dịch (chỉ đọc). kind: pickups | batches | transport | liquidations.
const data = (request) => request.then((r) => r.data.data);

export const ordersApi = {
  list: (kind, params) => data(api.get(`/admin/orders/${kind}`, { params })),
  summary: (kind, params) => data(api.get(`/admin/orders/${kind}/summary`, { params })),
  detail: (kind, id) => data(api.get(`/admin/orders/${kind}/${id}`)),
};
