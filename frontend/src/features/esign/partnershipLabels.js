// Nhãn hợp tác và hợp đồng dùng chung cho trang Nhà máy, trang Chủ vựa và bản xem hợp đồng, để hai bên luôn thấy cùng một trạng thái.

export const PARTNERSHIP_LABELS = {
  APPROVED: 'Đang hợp tác',
  PENDING: 'Chưa hợp tác',
  DECLINED: 'Không hợp tác',
  BLOCKED: 'Đã chặn',
};

export const CONTRACT_STATUS_LABELS = {
  PENDING_DEPOT: 'Đang chờ ký',
  ACTIVE: 'Đang hiệu lực',
  REJECTED: 'Đã từ chối',
  TERMINATED: 'Đã chấm dứt',
};

export const partnershipLabel = (status) => PARTNERSHIP_LABELS[status] ?? status ?? 'Chưa xác định';

export const contractExpired = (contract, now = new Date()) =>
  contract?.contractStatus === 'ACTIVE' && !!contract.contractExpiresAt && new Date(contract.contractExpiresAt) <= now;

/** Trạng thái hợp đồng; khi đang chờ ký thì nói rõ còn thiếu chữ ký của bên nào (theo mốc ký máy chủ ghi). */
export function contractStatusLabel(contract, now = new Date()) {
  const status = contract?.contractStatus;
  if (!status) return 'Chưa xác định';
  if (contractExpired(contract, now)) return 'Đã hết hạn';
  if (status === 'PENDING_DEPOT') {
    if (contract.factorySignedAt && !contract.depotSignedAt) return 'Chờ chủ vựa ký';
    if (contract.depotSignedAt && !contract.factorySignedAt) return 'Chờ nhà máy ký';
    if (!contract.factorySignedAt && !contract.depotSignedAt) return 'Chờ hai bên ký';
  }
  return CONTRACT_STATUS_LABELS[status] ?? status;
}

/** Chữ trên nút mở hợp đồng: bên còn thiếu chữ ký thấy "Xem và ký", bên đã ký chỉ thấy "Xem". side: 'FACTORY' | 'DEPOT'. */
export function contractActionLabel(contract, side) {
  const signedAt = side === 'FACTORY' ? contract?.factorySignedAt : contract?.depotSignedAt;
  return contract?.contractStatus === 'PENDING_DEPOT' && !signedAt ? 'Xem và ký hợp đồng' : 'Xem hợp đồng';
}
