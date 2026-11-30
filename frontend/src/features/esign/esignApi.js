import api from '@/lib/axios';

// Ký điện tử hợp đồng hợp tác Nhà máy – Vựa bằng DocuSign. Dùng chung cho cả hai bên; id là mã quan hệ hợp tác
// (cột `id` của danh sách đối tác ở trang Chủ vựa, `partnershipId` ở trang Nhà máy). Chủ vựa gửi kèm depotId của kho
// đang chọn (máy chủ kiểm tra quyền sở hữu kho); Nhà máy không gửi. Backend: ContractEsignController.
const base = '/contracts/esign';
const unwrap = (res) => res.data?.data ?? res.data;
const scoped = (depotId) => (depotId ? { params: { depotId } } : {});

export const getEsignStatus = (id, depotId) => api.get(`${base}/${id}`, scoped(depotId)).then(unwrap);

/** Trả { url }: địa chỉ trang ký DocuSign của bên người dùng; chuyển trình duyệt tới đó. */
export const startEsignSigning = (id, depotId) => api.post(`${base}/${id}/sign`, null, scoped(depotId)).then(unwrap);

/** Đọc lại trạng thái từ DocuSign; ký đủ hai bên thì hợp đồng có hiệu lực. */
export const refreshEsign = (id, depotId) => api.post(`${base}/${id}/refresh`, null, scoped(depotId)).then(unwrap);

export async function downloadSignedContract(id, depotId, fileName) {
  let res;
  try {
    res = await api.get(`${base}/${id}/document`, { ...scoped(depotId), responseType: 'blob' });
  } catch (error) {
    // Với responseType 'blob' thông báo lỗi của máy chủ nằm trong Blob: đọc ra để người dùng thấy lý do tiếng Việt.
    const blob = error?.response?.data;
    if (blob instanceof Blob) {
      try { error.response.data = JSON.parse(await blob.text()); } catch { /* giữ thông báo mặc định */ }
    }
    throw error;
  }
  const url = URL.createObjectURL(res.data);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName || 'hop-dong-hop-tac-da-ky.pdf';
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

export const esignErrorMessage = (error) => error?.response?.data?.message || error?.message || 'Có lỗi xảy ra, vui lòng thử lại.';
