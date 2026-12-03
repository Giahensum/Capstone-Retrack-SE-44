import test from 'node:test';
import assert from 'node:assert/strict';
import { campaignSyncInterval, agreementSyncInterval, signingSyncInterval, syncInterval, LIST_INTERVAL } from './liquidationSync.js';
const q = (data, extra = {}) => ({ state: { data, ...extra } });
test('Khảo sát, chờ mở và chốt phiên đều tiếp tục đồng bộ', () => {
  for (const phase of ['UPCOMING','SURVEY','BIDDING','CLOSING']) assert.equal(campaignSyncInterval(q({ campaign: { phase } })), 5000);
  assert.equal(campaignSyncInterval(q({ campaign: { phase: 'AWARDED' }, agreements: [{ stage: 'WAITING_OWNER_RECEIVE' }] })), 5000);
  assert.equal(campaignSyncInterval(q({ campaign: { phase: 'NO_SALE' } })), 30000);
});
test('Thỏa thuận chờ đối tác/quản trị không bị ngừng làm mới', () => {
  for (const stage of ['WAITING_BUYER_QUANTITY','WAITING_SELLER_QUANTITY','WAITING_BUYER_PAYMENT','WAITING_SELLER_CONFIRM','WAITING_HANDOVER','WAITING_OWNER_RECEIVE','DISPUTED']) assert.equal(agreementSyncInterval(q({ stage })), 5000);
  assert.equal(agreementSyncInterval(q({ stage: 'COMPLETED', receiptStatus: null })), 5000);
  assert.equal(agreementSyncInterval(q({ stage: 'COMPLETED', receiptStatus: 'POSTED' })), false);
  assert.equal(agreementSyncInterval(q({ stage: 'CANCELLED' })), false);
});
test('Ký đang chờ bên kia phải cập nhật; ký xong/không bật thì dừng', () => {
  assert.equal(signingSyncInterval(q({ configured: true, state: 'SELLER_SIGNED' })), 5000);
  assert.equal(signingSyncInterval(q({ configured: true, state: 'NOT_STARTED' })), 5000);
  assert.equal(signingSyncInterval(q({ configured: true, state: 'COMPLETED' })), false);
  assert.equal(signingSyncInterval(q({ configured: false })), false);
});
test('Backoff có giới hạn và dừng khi lỗi quyền; danh sách có nhịp nhẹ hơn', () => {
  assert.equal(syncInterval(q(null), LIST_INTERVAL), 15000);
  assert.equal(syncInterval(q(null, { fetchFailureCount: 1 })), 10000);
  assert.equal(syncInterval(q(null, { fetchFailureCount: 9 })), 30000);
  for (const status of [401,403,404]) assert.equal(syncInterval(q(null, { error: { response: { status } } })), false);
});
