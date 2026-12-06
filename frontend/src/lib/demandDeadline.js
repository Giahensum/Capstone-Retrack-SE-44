// Hạn nhu cầu là cuối ngày Việt Nam; API/DB vẫn lưu thời điểm UTC.
export function demandDeadlineIso(day) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(day ?? '')) throw new Error('Ngày hạn nhận hàng không hợp lệ.');
  const value = new Date(`${day}T23:59:59+07:00`);
  if (!Number.isFinite(value.getTime()) || demandDeadlineDay(value) !== day) throw new Error('Ngày hạn nhận hàng không hợp lệ.');
  return value.toISOString();
}

export function demandDeadlineDay(value) {
  if (!value) return '';
  if (typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value)) return value;
  const instant = new Date(value);
  if (!Number.isFinite(instant.getTime())) return '';
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(instant);
  const get = type => parts.find(part => part.type === type).value;
  return `${get('year')}-${get('month')}-${get('day')}`;
}

export function demandDeadlineLabel(value) {
  const day = demandDeadlineDay(value);
  return day ? day.split('-').reverse().join('/') : 'Chưa cập nhật';
}
