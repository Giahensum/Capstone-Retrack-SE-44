import api from '@/lib/axios';

export const auditApi = {
  getAuditLogs: (params) => api.get('/admin/audit-logs', { params }).then((r) => r.data.data),
  getAuditOptions: () => api.get('/admin/audit-logs/entities').then((r) => r.data.data),
  exportCsv: (params) => api.get('/admin/audit-logs/export', { params, responseType: 'blob', timeout: 120000 }).then((r) => ({
    blob: r.data,
    fileName: /filename="?([^";]+)"?/i.exec(r.headers['content-disposition'] ?? '')?.[1] ?? 'audit-logs.csv',
    rowCount: Number(r.headers['x-audit-row-count'] ?? 0),
    truncated: r.headers['x-audit-truncated'] === 'true',
  })),
};

export function saveBlob(blob, fileName) {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

// Khi tải file, phản hồi lỗi cũng là Blob nên phải đọc lại để lấy thông báo của máy chủ.
export async function auditErrorMessage(error, fallback) {
  const data = error?.response?.data;
  if (data instanceof Blob) {
    try { return JSON.parse(await data.text()).message ?? fallback; } catch { return fallback; }
  }
  return data?.message ?? fallback;
}
