export const nextSteps = {
  DRAFT: 'Lô đang ở bản nháp, chưa gửi cho nhà máy.',
  LISTED: 'Chờ nhà máy nhận lô đang đăng công khai.', MARKETPLACE: 'Chờ nhà máy nhận lô đang đăng công khai.',
  PENDING_APPROVAL: 'Chờ nhà máy duyệt đề nghị nhận lô.', PENDING_FACTORY: 'Chờ nhà máy duyệt đề nghị nhận lô.',
  TRANSPORT_READY: 'Chờ phân công vận chuyển. Sau khi giao hàng, nhà máy sẽ cân và kiểm tra chất lượng.',
  ACCEPTED: 'Nhà máy đã nhận đề nghị. Theo dõi phân công và giao hàng ở mục vận chuyển.',
  READY_FOR_PICKUP: 'Chờ tài xế lấy hàng tại kho.',
  IN_PROGRESS: 'Hàng đang vận chuyển. Theo dõi giao nhận và liên hệ khi có sự cố.',
  IN_TRANSIT: 'Hàng đang vận chuyển. Theo dõi giao nhận và liên hệ khi có sự cố.',
  DELIVERED: 'Tài xế báo đã giao. Chờ nhà máy xác nhận nhận hàng, cân và kiểm tra chất lượng.',
  RECEIVED: 'Nhà máy đã nhận hàng; chờ cân và kiểm tra chất lượng.',
  WEIGHED: 'Nhà máy đã cân; chờ kết quả kiểm tra chất lượng (KCS).',
  VERIFIED: 'Đã có kết quả KCS. Chờ nhà máy đề xuất giá và số tiền thanh toán.',
  SETTLEMENT_PENDING: 'Đối chiếu cân, KCS và số tiền bên dưới, sau đó đồng ý hoặc yêu cầu điều chỉnh giá.',
  SETTLEMENT_DISPUTED: 'Đã yêu cầu điều chỉnh; chờ nhà máy gửi đề xuất giá mới.',
  SETTLEMENT_ACCEPTED: 'Đã đồng ý giá. Chờ nhà máy chuyển tiền và gửi chứng từ.',
  COMPLETED: 'Nhà máy báo đã chuyển tiền. Kiểm tra tài khoản ngân hàng trước khi xác nhận nhận đủ tiền.',
  PAID: 'Kho đã xác nhận nhận tiền. Có thể xem lại chứng từ và đối chiếu chi phí nội bộ.',
  NEGOTIATING: 'KCS không đạt; chờ nhà máy đề xuất giá mua theo hiện trạng.',
  RETURN_REQUESTED: 'Chờ nhà máy bàn giao trả hàng; chưa hoàn tồn kho.',
  RETURNING: 'Kiểm tra hàng trả thực tế và xác nhận nhận đủ toàn bộ lô bên dưới.',
  RETURNED: 'Đã xác nhận nhận đủ lô trả và hoàn tồn; đây không phải giao dịch bán đã thanh toán.',
  REJECTED: 'Kiểm tra lý do từ chối và phối hợp nhà máy xử lý; chưa tự hoàn tồn.',
  CANCELLED: 'Lô đã hủy; không cần xác nhận giao hàng hoặc nhận tiền cho lô này.',
};
const stages = [
  ['DRAFT','LISTED','MARKETPLACE','PENDING_APPROVAL','PENDING_FACTORY'],
  ['TRANSPORT_READY','ACCEPTED','READY_FOR_PICKUP','IN_PROGRESS','IN_TRANSIT','DELIVERED'],
  ['RECEIVED','WEIGHED','NEGOTIATING'],
  ['VERIFIED','SETTLEMENT_PENDING','SETTLEMENT_DISPUTED'],
  ['SETTLEMENT_ACCEPTED','COMPLETED','PAID'],
];
// Chỉ trình bày trạng thái máy chủ; không suy diễn nhận tiền từ ngày quyết toán.
export function batchProgress(detail) {
  const status = detail?.batch?.status;
  const stopped = ['RETURN_REQUESTED','RETURNING','RETURNED','REJECTED','CANCELLED'].includes(status);
  const index = stopped ? -1 : stages.findIndex(group => group.includes(status));
  const paid = status === 'PAID';
  const states = stages.map((_, i) => paid || i < index ? 'done' : i === index ? 'current' : 'todo');
  let action;
  if (stages[1].includes(status)) action = { target: 'transport', label: 'Xem vận chuyển và giao nhận' };
  if (status === 'SETTLEMENT_PENDING') action = { target: 'settlement', label: 'Đối chiếu và phản hồi giá' };
  if (status === 'RETURNING') action = { target: 'return', label: 'Kiểm tra và nhận hàng trả' };
  if (status === 'COMPLETED' && (detail.settlement?.paymentProofUrl || ['CASH','OTHER'].includes(detail.settlement?.paymentMethod)))
    action = { target: 'payment', label: 'Kiểm tra và xác nhận tiền' };
  return { states, index, paid, stopped, action, message: nextSteps[status] ?? 'Theo dõi thông tin lô và phản hồi của nhà máy.' };
}
