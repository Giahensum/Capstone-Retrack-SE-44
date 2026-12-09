// Chuỗi tiền trong state/API dùng dấu chấm thập phân, tuyệt đối không làm tròn lúc nhập.
export function parseMoneyInput(text) {
  const value = String(text).trim().replace(/\s/g, '').replace(/(?:₫|đ|VND)$/i, '');
  if (/^-?\d{1,3}(?:\.\d{3})+(?:,\d*)?$/.test(value)) return value.replace(/\./g, '').replace(',', '.');
  if (/^-?\d*(?:,\d*)?$/.test(value)) return value.replace(',', '.');
  if (/^-?\d*(?:\.\d*)?$/.test(value)) return value;
  return null;
}

export function moneyInputText(raw) {
  const value = String(raw ?? '');
  if (!/^-?\d*(?:\.\d*)?$/.test(value)) return value;
  const [whole, fraction] = value.split('.');
  return whole.replace(/\B(?=(\d{3})+(?!\d))/g, '.') + (fraction === undefined ? '' : ',' + fraction);
}

// Khi đang gõ, dấu chấm đã có trên màn hình là dấu nhóm, không phải số lẻ.
// Nhận cả dấu chấm từ bàn phím decimal và chuyển thành dấu phẩy Việt Nam.
export function moneyEditValue(text, previous) {
  let start = 0, end = 0;
  while (start < text.length && start < previous.length && text[start] === previous[start]) start++;
  while (end < text.length - start && end < previous.length - start && text[text.length - 1 - end] === previous[previous.length - 1 - end]) end++;
  const added = text.slice(start, text.length - end), removed = previous.slice(start, previous.length - end);
  if (added.length + removed.length === 1) {
    if (added === '.') text = text.slice(0, start) + ',' + text.slice(start + 1);
    return parseMoneyInput(text.replace(/\./g, ''));
  }
  return parseMoneyInput(text);
}

// Giữ vị trí con trỏ theo ký tự có nghĩa, không tính dấu phân cách hàng nghìn.
export function moneyCaret(text, count) {
  if (!count) return 0;
  let seen = 0;
  for (let i = 0; i < text.length; i++) if (text[i] !== '.' && ++seen === count) return i + 1;
  return text.length;
}
