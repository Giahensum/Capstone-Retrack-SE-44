// Chỉ định dạng số từ API, không tính lại số tiền ghi sổ bằng số thực JavaScript.
export function decimalText(value, digits = 0) {
  if (value == null || value === '') return '—';
  const match = /^([+-]?)(\d+)(?:\.(\d*))?(?:e([+-]?\d+))?$/i.exec(String(value));
  if (!match || !Number.isInteger(digits) || digits < 0 || digits > 9) return '—';
  const exponent = Number(match[4] || 0);
  if (Math.abs(exponent) > 100 || match[2].length + (match[3]?.length || 0) > 100) return '—';
  const coefficient = BigInt(match[2] + (match[3] || ''));
  const shift = digits - (match[3]?.length || 0) + exponent;
  const divisor = 10n ** BigInt(Math.max(0, -shift));
  const rounded = shift >= 0 ? coefficient * 10n ** BigInt(shift) : (coefficient + divisor / 2n) / divisor;
  const scale = 10n ** BigInt(digits);
  const fraction = digits ? (rounded % scale).toString().padStart(digits, '0').replace(/0+$/, '') : '';
  return `${match[1] === '-' && rounded > 0n ? '-' : ''}${(rounded / scale).toString().replace(/\B(?=(\d{3})+(?!\d))/g, '.')}${fraction ? ',' + fraction : ''}`;
}
export const amount = (row, key) => row?.amounts && Object.hasOwn(row.amounts, key) ? row.amounts[key] : row?.[key];
export const money = value => { const text = value == null || value === '' ? '—' : decimalText(value); return text === '—' ? text : `${text} ₫`; };
export const unitMoney = value => { const text = value == null || value === '' ? '—' : decimalText(value, 2); return text === '—' ? text : `${text} ₫`; };
export const number = value => decimalText(value ?? 0, 3);
