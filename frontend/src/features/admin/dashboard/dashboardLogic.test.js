import test from 'node:test';
import assert from 'node:assert/strict';
import { buildQueueItems, menuBadges, newUserTrend, statusRows, sumRows, PICKUP_CHART_LABELS } from './dashboardLogic.js';

const queue = { depotVerifications: 2, factoryVerifications: 1, subscriptionOrders: 0, refundsRequested: 3, refundsAwaitingTransfer: 1, liquidationDisputes: 0 };

test('hàng đợi chỉ giữ mục còn việc và dẫn đúng trang xử lý', () => {
  const items = buildQueueItems(queue);
  assert.deepEqual(items.map((i) => [i.key, i.count]), [['depotVerifications', 2], ['factoryVerifications', 1], ['refundsRequested', 3], ['refundsAwaitingTransfer', 1]]);
  assert.equal(items[0].to, '/admin/verifications?type=depot');
  assert.equal(items[1].to, '/admin/verifications?type=factory');
  assert.equal(items[2].to, '/admin/billing');
  assert.deepEqual(buildQueueItems(undefined), []);
  assert.deepEqual(buildQueueItems({ depotVerifications: 0, liquidationDisputes: -1 }), []);
});

test('huy hiệu menu cộng đúng nhóm và bằng 0 khi chưa có dữ liệu', () => {
  assert.deepEqual(menuBadges(queue), { verifications: 3, disputes: 0, billing: 4 });
  assert.deepEqual(menuBadges(undefined), { verifications: 0, disputes: 0, billing: 0 });
});

test('so sánh người dùng mới với 7 ngày trước đó', () => {
  assert.equal(newUserTrend(5, 2), 'Tăng 3 so với 7 ngày trước đó');
  assert.equal(newUserTrend(1, 4), 'Giảm 3 so với 7 ngày trước đó');
  assert.equal(newUserTrend(0, 0), 'Bằng 7 ngày trước đó');
});

test('dòng biểu đồ theo vòng đời, gộp nhãn trùng và giữ trạng thái lạ', () => {
  const rows = statusRows({ DONE: 4, ZZZ: 1, PENDING: 2, CANCELLED: 0 }, PICKUP_CHART_LABELS);
  assert.deepEqual(rows, [{ label: 'Chờ nhận đơn', value: 2 }, { label: 'Hoàn tất', value: 4 }, { label: 'ZZZ', value: 1 }]);
  assert.equal(sumRows(rows), 7);
  assert.deepEqual(statusRows({ MARKETPLACE: 1, LISTED: 2 }, { LISTED: 'Đang đăng', MARKETPLACE: 'Đang đăng' }), [{ label: 'Đang đăng', value: 3 }]);
  assert.deepEqual(statusRows(undefined, PICKUP_CHART_LABELS), []);
});
