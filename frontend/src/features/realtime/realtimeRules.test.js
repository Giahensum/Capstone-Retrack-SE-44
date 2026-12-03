import test from 'node:test';
import assert from 'node:assert/strict';
import { queryKeysFor, realtimeUrl, retryDelayMs } from './realtimeRules.js';

test('địa chỉ kênh realtime theo môi trường', () => {
  assert.equal(realtimeUrl({ DEV: true }), '/hubs/realtime');
  assert.match(realtimeUrl({ DEV: false }), /^https:\/\/.+\/hubs\/realtime$/);
  assert.equal(realtimeUrl({ DEV: false, VITE_REALTIME_URL: ' https://api.example.test/hubs/realtime ' }), 'https://api.example.test/hubs/realtime');
  assert.equal(realtimeUrl({ DEV: true, VITE_REALTIME_URL: 'OFF' }), null);
});

test('tín hiệu đấu giá tải lại dữ liệu cả hai phía, tín hiệu lạ không làm gì', () => {
  const keys = queryKeysFor('liquidation').map((k) => k[0]);
  assert.deepEqual(keys, ['liquidation-v2', 'seller-liquidations-v2', 'liquidation-esign']);
  assert.deepEqual(queryKeysFor('khac'), []);
});

test('nối lại chờ tăng dần và không quá 30 giây', () => {
  assert.equal(retryDelayMs(0), 1000);
  assert.equal(retryDelayMs(3), 8000);
  assert.equal(retryDelayMs(50), 30_000);
});
