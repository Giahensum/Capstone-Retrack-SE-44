import api from '@/lib/axios';

// Ký điện tử hợp đồng mua bán hạng mục thanh lý (phiên nhiều hạng mục V2) bằng DocuSign. Dùng chung cho Seller và Chủ kho; id là mã thỏa thuận.
// Chủ kho gửi kèm depotId của kho đang chọn (máy chủ kiểm tra quyền sở hữu kho); Seller không gửi. Backend: LiquidationEsignController.
const base = '/liquidations/v2/esign';
const unwrap = (res) => res.data?.data ?? res.data;
const scoped = (depotId) => (depotId ? { params: { depotId } } : {});

export const getLiquidationEsign = (id, depotId, signal) => api.get(`${base}/${id}`, { ...scoped(depotId), signal }).then(unwrap);

/** Trả { url }: địa chỉ trang ký DocuSign của bên người dùng; chuyển trình duyệt tới đó. */
export const startLiquidationSigning = (id, depotId) => api.post(`${base}/${id}/sign`, null, scoped(depotId)).then(unwrap);

/** Đọc lại trạng thái từ DocuSign; backend ghi mốc ký của từng bên vào thỏa thuận. */
export const refreshLiquidationEsign = (id, depotId) => api.post(`${base}/${id}/refresh`, null, scoped(depotId)).then(unwrap);

export async function downloadLiquidationContract(id, depotId, fileName) {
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
  link.download = fileName || 'hop-dong-mua-ban-da-ky.pdf';
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

export const liquidationEsignError = (error) => error?.response?.data?.message || error?.message || 'Có lỗi xảy ra, vui lòng thử lại.';
