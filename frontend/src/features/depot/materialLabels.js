const labels = {
  PET: 'Nhựa PET',
  HDPE: 'Nhựa HDPE',
  PVC: 'Nhựa PVC',
  PAPER: 'Giấy',
  CARDBOARD: 'Giấy carton',
  ALUMINUM: 'Nhôm',
  IRON: 'Sắt',
  STEEL: 'Thép',
  COPPER: 'Đồng',
  ELECTRONIC_WASTE: 'Rác thải điện tử',
  OTHER: 'Khác',
};

export const materialLabel = (code) => {
  if (!code) return '';
  const key = String(code).trim().toUpperCase();
  return labels[key] ?? code;
};

// Định dạng ghi chú gộp đơn từ ca thu gom: mỗi đơn 1 dòng rõ ràng (hỗ trợ cả bản cũ phân tách dấu phẩy).
export const formatHandoverNote = (note) => {
  if (!note) return '';
  if (note.includes('\n')) return note;
  const match = note.match(/^(NV khai báo .+? từ \d+ đơn:)\s*(.+)$/);
  if (!match) return note;
  const [, header, rest] = match;
  const parts = rest.split(/,\s*(?=#)/).map((p) => `• ${p.trim()}`);
  return `${header}\n${parts.join('\n')}`;
};
