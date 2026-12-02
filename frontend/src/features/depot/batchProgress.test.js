import test from 'node:test';
import assert from 'node:assert/strict';
import { batchProgress, nextSteps } from './batchProgress.js';

const detail = (status, settlement) => ({ batch: { status }, settlement });
test('Mọi trạng thái hiện hành có hướng dẫn và không tự hoàn tất nhận tiền', () => {
  for (const status of Object.keys(nextSteps)) {
    const p = batchProgress(detail(status));
    assert.ok(p.message);
    assert.equal(p.states.length, 5);
    assert.equal(p.states.every(x => x === 'done'), status === 'PAID');
  }
  assert.deepEqual(batchProgress(detail('SETTLEMENT_PENDING')).states, ['done','done','done','current','todo']);
  assert.equal(batchProgress(detail('SETTLEMENT_ACCEPTED')).action, undefined);
});
test('COMPLETED và ngày quyết toán chưa thay cho xác nhận thực nhận', () => {
  const p = batchProgress(detail('COMPLETED', { settledAt: '2026-12-01', paymentProofUrl: '/proof' }));
  assert.equal(p.states[4], 'current');
  assert.equal(p.action.target, 'payment');
  assert.equal(batchProgress(detail('COMPLETED')).action, undefined);
  assert.equal(batchProgress(detail('COMPLETED', { paymentMethod: 'CASH' })).action.target, 'payment');
});
test('Hủy, trả hàng và trạng thái lạ không mang dấu hoàn tất giao dịch bán', () => {
  for (const status of ['CANCELLED','REJECTED','RETURN_REQUESTED','RETURNING','RETURNED','NEW_UNKNOWN']) {
    assert.deepEqual(batchProgress(detail(status)).states, Array(5).fill('todo'));
  }
  assert.equal(batchProgress(detail('RETURNING')).action.target, 'return');
  assert.equal(batchProgress(detail('RETURNED')).action, undefined);
  assert.equal(batchProgress().index, -1);
});
