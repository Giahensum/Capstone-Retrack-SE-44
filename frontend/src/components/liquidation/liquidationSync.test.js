import test from 'node:test';
import assert from 'node:assert/strict';
import { campaignSyncInterval, agreementSyncInterval, signingSyncInterval, syncInterval, listSyncInterval, untilNextPhase, LIST_INTERVAL } from './liquidationSync.js';
import { setRealtimeConnected } from '../../features/realtime/realtimeStatus.js';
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

test('Có realtime thì không hỏi định kỳ; mất kết nối thì hỏi lại như cũ', (t) => {
  t.after(() => setRealtimeConnected(false));
  setRealtimeConnected(true);
  assert.equal(agreementSyncInterval(q({ stage: 'WAITING_SELLER_CONFIRM' })), false);
  assert.equal(signingSyncInterval(q({ configured: true, state: 'SELLER_SIGNED' })), false);
  assert.equal(listSyncInterval(q({ items: [] })), false);
  assert.equal(campaignSyncInterval(q({ campaign: { phase: 'AWARDED' } })), false);
  assert.equal(syncInterval(q(null, { fetchFailureCount: 1 })), 10000); // tải lỗi thì vẫn thử lại
  setRealtimeConnected(false);
  assert.equal(agreementSyncInterval(q({ stage: 'WAITING_SELLER_CONFIRM' })), 5000);
});

test('Mốc giờ của phiên được hẹn tải lại theo giờ máy chủ', () => {
  const server = '2026-12-03T10:00:00Z';
  const campaign = { serverTime: server, phase: 'SURVEY', surveyStart: '2026-12-03T09:00:00Z', surveyEnd: '2026-12-03T10:01:00Z', biddingStart: '2026-12-03T10:02:00Z', biddingEnd: '2026-12-03T10:05:00Z' };
  assert.equal(untilNextPhase([campaign], 1000, 1000), 60500);
  assert.equal(untilNextPhase([campaign], 1000, 31000), 30500);
  assert.equal(untilNextPhase([{ ...campaign, serverTime: '2026-12-03T11:00:00Z' }], 1000, 1000), false);
  assert.equal(untilNextPhase([{ serverTime: server, phase: 'CLOSING' }], 1000, 1000), 15000);
  assert.equal(untilNextPhase([{ serverTime: server, biddingEnd: '2026-12-09T10:00:00Z' }], 1000, 1000), 300000);
});
