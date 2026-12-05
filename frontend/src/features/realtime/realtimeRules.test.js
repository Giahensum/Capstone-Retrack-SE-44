import test from 'node:test';
import assert from 'node:assert/strict';
import { REALTIME_SCOPES, isNotificationKey, mergedQueryKeys, queryKeysFor, realtimeUrl, retryDelayMs } from './realtimeRules.js';

test('địa chỉ kênh realtime theo môi trường', () => {
  assert.equal(realtimeUrl({ DEV: true }), '/hubs/realtime');
  assert.match(realtimeUrl({ DEV: false }), /^https:\/\/.+\/hubs\/realtime$/);
  assert.equal(realtimeUrl({ DEV: false, VITE_REALTIME_URL: ' https://api.example.test/hubs/realtime ' }), 'https://api.example.test/hubs/realtime');
  assert.equal(realtimeUrl({ DEV: true, VITE_REALTIME_URL: 'OFF' }), null);
});

test('mỗi loại tín hiệu tải lại đúng phía liên quan, tín hiệu lạ không làm gì', () => {
  const names = (scope) => queryKeysFor(scope).map((k) => k[0]);
  assert.ok(names('liquidation').includes('seller-liquidations-v2'));
  assert.ok(names('pickup').includes('seller-requests') && names('pickup').includes('depot'));
  assert.ok(names('batch').includes('factory') && names('batch').includes('depot'));
  assert.ok(names('partnership').includes('partnership-esign'));
  assert.deepEqual(queryKeysFor('khac'), []);
});

test('nhiều tín hiệu cùng lúc chỉ tải lại mỗi nhóm một lần', () => {
  const keys = mergedQueryKeys(REALTIME_SCOPES).map((k) => k[0]);
  assert.equal(new Set(keys).size, keys.length);
  assert.deepEqual(mergedQueryKeys([]), []);
});

test('nối lại chờ tăng dần và không quá 30 giây', () => {
  assert.equal(retryDelayMs(0), 1000);
  assert.equal(retryDelayMs(3), 8000);
  assert.equal(retryDelayMs(50), 30_000);
});

test('tín hiệu thông báo chỉ tải lại chuông và danh sách thông báo; việc của Admin tải lại khu Admin', () => {
  assert.ok(isNotificationKey(['seller-notifications-unread', 'u']));
  assert.ok(isNotificationKey(['factory', 'notifications', 'u', 'count']));
  assert.ok(isNotificationKey(['depot', 'u', 'd', 'notifications/unread-count', {}]));
  assert.ok(!isNotificationKey(['depot', 'u', 'd', 'batches', {}]));
  assert.ok(!isNotificationKey(['factory', 'orders', {}]));
  assert.deepEqual(queryKeysFor('admin'), [['admin']]);
});
