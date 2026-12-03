import test from 'node:test';
import assert from 'node:assert/strict';
import { STATUS, TABS, tabFrom, statusInfo, splitCounts, rangeInvalid, listParams, shortCode, money, dateOnly } from './orderLabels.js';

test('mọi tab đều có bảng nhãn trạng thái tiếng Việt', () => {
  for (const tab of TABS) assert.ok(Object.keys(STATUS[tab]).length > 0);
  assert.equal(statusInfo('pickups', 'AWAITING_PAYMENT').label, 'Chờ thanh toán');
  assert.equal(statusInfo('batches', 'SETTLEMENT_PENDING').label, 'Chờ vựa đồng ý giá');
});

test('trạng thái lạ vẫn hiện mã gốc, không làm hỏng trang', () => {
  assert.equal(statusInfo('transport', 'LA_LUNG').label, 'LA_LUNG');
  assert.equal(statusInfo('transport', undefined).label, 'Chưa xác định');
});

test('tab không hợp lệ trên URL quay về thu gom', () => {
  assert.equal(tabFrom('batches'), 'batches');
  assert.equal(tabFrom('abc'), 'pickups');
  assert.equal(tabFrom(null), 'pickups');
});

test('gộp số đếm theo trạng thái đang xử lý và đã kết thúc', () => {
  const rows = [{ status: 'DONE', count: 3 }, { status: 'CANCELLED', count: 1 }, { status: 'WEIGHED', count: 2 }];
  assert.deepEqual(splitCounts('pickups', rows), { open: 2, closed: 4 });
  assert.deepEqual(splitCounts('pickups'), { open: 0, closed: 0 });
});

test('tham số lọc bỏ giá trị trống', () => {
  assert.deepEqual(listParams({ status: '', from: '', to: '', search: '  ', stuckOnly: false, page: 1, pageSize: 20 }), { page: 1, pageSize: 20 });
  assert.deepEqual(listParams({ status: 'DONE', search: ' kho ', stuckOnly: true }), { status: 'DONE', search: 'kho', stuckOnly: true });
});

test('kiểm tra khoảng ngày và định dạng', () => {
  assert.equal(rangeInvalid('2026-02-02', '2026-02-01'), true);
  assert.equal(rangeInvalid('2026-02-01', '2026-02-01'), false);
  assert.equal(rangeInvalid('', '2026-02-01'), false);
  assert.equal(shortCode('abcdef12-0000'), '#ABCDEF12');
  assert.equal(money(null), '—');
  assert.equal(dateOnly('2026-12-03'), '03/12/2026');
});
