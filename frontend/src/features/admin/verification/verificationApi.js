import api from '@/lib/axios';
import { normalizeItem } from './verificationRules';

const BASE = { depot: '/admin/depot-verifications', factory: '/admin/factory-verifications' };
const data = (response) => response.data.data;

export const verificationApi = {
  async list(type, { page, pageSize, status, search }) {
    // Hàng chờ duyệt xếp hồ sơ cũ nhất lên đầu để không bỏ sót hồ sơ chờ lâu.
    const params = { page, pageSize, status: status || undefined, search: search || undefined, sort: status === 'SUBMITTED' ? 'oldest' : 'newest' };
    const result = data(await api.get(BASE[type], { params }));
    return { ...result, items: result.items.map((item) => normalizeItem(type, item)) };
  },
  summary: async (type) => data(await api.get(`${BASE[type]}/summary`)),
  history: async (type, id) => data(await api.get(`${BASE[type]}/${id}/history`)),
  review: (type, id, { approve, reason }) => api.patch(`${BASE[type]}/${id}`,
    type === 'depot' ? { approve, reason } : { decision: approve ? 'APPROVED' : 'REJECTED', reason: approve ? null : reason }),
  // Tệp nhà máy nội bộ cần JWT nên tải qua axios dạng blob, cùng đường dẫn với downloadFactoryAttachment.
  factoryFile: async (url) => (await api.get(url.replace(/^\/api/, ''), { responseType: 'blob' })).data,
};

export const verificationError = (error, fallback = 'Đã xảy ra lỗi, vui lòng thử lại.') =>
  error?.response?.data?.message ?? fallback;
