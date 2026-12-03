import test from 'node:test';
import assert from 'node:assert/strict';
import { DAY_MS, HOUR_MS, emptyMessage, isOverdue, normalizeItem, parseType, reasonError, statusMeta, waitingLabel, formatDateTime } from './verificationRules.js';

const now = Date.parse('2026-12-03T12:00:00Z');
const ago = (ms) => new Date(now - ms).toISOString();

test('Nhãn trạng thái và loại hồ sơ', () => {
  assert.equal(statusMeta('SUBMITTED').label, 'Chờ duyệt');
  assert.equal(statusMeta('APPROVED').label, 'Đã duyệt');
  assert.equal(statusMeta('REJECTED').label, 'Cần bổ sung');
  assert.equal(statusMeta('LA').label, 'Không rõ');
  assert.equal(parseType('factory'), 'factory');
  assert.equal(parseType(null), 'depot');
  assert.equal(parseType('khac'), 'depot');
});

test('Đã chờ: đổi đơn vị đúng mốc, bỏ qua ngày không hợp lệ', () => {
  assert.equal(waitingLabel(ago(0), now), 'đã chờ dưới 1 giờ');
  assert.equal(waitingLabel(ago(-HOUR_MS), now), 'đã chờ dưới 1 giờ');
  assert.equal(waitingLabel(ago(HOUR_MS), now), 'đã chờ 1 giờ');
  assert.equal(waitingLabel(ago(DAY_MS - 1), now), 'đã chờ 23 giờ');
  assert.equal(waitingLabel(ago(DAY_MS), now), 'đã chờ 1 ngày');
  assert.equal(waitingLabel(ago(10 * DAY_MS + HOUR_MS), now), 'đã chờ 10 ngày');
  assert.equal(waitingLabel(null, now), null);
  assert.equal(waitingLabel('sai', now), null);
  assert.equal(formatDateTime(null), '—');
});

test('Chờ lâu: chỉ hồ sơ chờ duyệt quá 3 ngày', () => {
  assert.equal(isOverdue({ status: 'SUBMITTED', submittedAt: ago(3 * DAY_MS) }, now), false);
  assert.equal(isOverdue({ status: 'SUBMITTED', submittedAt: ago(3 * DAY_MS + 1000) }, now), true);
  assert.equal(isOverdue({ status: 'APPROVED', submittedAt: ago(30 * DAY_MS) }, now), false);
  assert.equal(isOverdue({ status: 'SUBMITTED', submittedAt: null }, now), false);
});

test('Lý do: từ chối cần 10–1000 ký tự; duyệt kho cần ghi chú, duyệt nhà máy thì không', () => {
  for (const type of ['depot', 'factory']) {
    assert.ok(reasonError(type, false, '   ngắn   '));
    assert.equal(reasonError(type, false, 'a'.repeat(10)), null);
    assert.equal(reasonError(type, false, 'a'.repeat(1000)), null);
    assert.ok(reasonError(type, false, 'a'.repeat(1001)));
  }
  assert.ok(reasonError('depot', true, '  '));
  assert.equal(reasonError('depot', true, 'Đủ'), null);
  assert.ok(reasonError('depot', true, 'a'.repeat(2001)));
  assert.equal(reasonError('factory', true, ''), null);
});

test('Trạng thái trống', () => {
  assert.equal(emptyMessage('SUBMITTED', '').title, 'Không có hồ sơ chờ duyệt');
  assert.equal(emptyMessage('SUBMITTED', 'abc').title, 'Không tìm thấy hồ sơ phù hợp');
  assert.equal(emptyMessage('', '').title, 'Chưa có hồ sơ nào');
});

test('Chuẩn hóa hợp đồng kho vựa và nhà máy', () => {
  const depot = normalizeItem('depot', { id: '1', depotName: 'Kho A', depotAddress: 'Huế', files: [{ id: 'f' }], reviewReason: 'ok', contactPhone: '09' });
  assert.deepEqual([depot.name, depot.address, depot.fileCount, depot.reason, depot.phone], ['Kho A', 'Huế', 1, 'ok', '09']);
  const factory = normalizeItem('factory', { id: '2', companyName: 'NM', address: 'Đà Nẵng', businessLicenseUrl: '/api/factory/attachments/a/b', environmentalLicenseUrl: null });
  assert.deepEqual([factory.name, factory.fileCount, factory.files[0].fileName], ['NM', 1, 'giay-phep-kinh-doanh']);
});
