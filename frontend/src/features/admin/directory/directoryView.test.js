import assert from 'node:assert/strict';
import test from 'node:test';
import { directoryParams, formatDay, lastPage, ownerStatusImpact, subscriptionMeta, verificationMeta } from './directoryView.js';

test('nhãn xác minh và gói, giữ nguyên trạng thái lạ', () => {
  assert.equal(verificationMeta('SUBMITTED').label, 'Chờ duyệt');
  assert.equal(verificationMeta('LA').label, 'LA');
  assert.equal(subscriptionMeta('EXPIRING', true).label, 'Sắp hết hạn (dùng thử)');
  assert.equal(subscriptionMeta('NONE').label, 'Chưa mua');
});

test('chỉ gửi bộ lọc có giá trị', () => {
  assert.deepEqual(directoryParams({ page: 2, search: '  an ', verification: '', subscription: 'ACTIVE', ownerStatus: '' }, 10),
    { page: 2, pageSize: 10, search: 'an', subscription: 'ACTIVE' });
});

test('ngày theo giờ Việt Nam và trang cuối', () => {
  assert.equal(formatDay('2026-06-30T18:00:00Z'), '01/07/2026');
  assert.equal(formatDay(null), '—');
  assert.equal(formatDay('sai'), '—');
  assert.equal(lastPage(0, 10), 1);
  assert.equal(lastPage(21, 10), 3);
});

test('hộp xác nhận nêu số đơn đang chạy và các cơ sở cùng chủ', () => {
  const lock = ownerStatusImpact('depot', { owner: { isActive: true }, openPickupCount: 3, openBatchCount: 1, otherSites: [{ name: 'Kho phụ' }] });
  assert.ok(lock.some((line) => line.includes('3 đơn thu gom và 1 lô')));
  assert.ok(lock.at(-1).includes('Kho phụ'));
  const unlock = ownerStatusImpact('factory', { owner: { isActive: false }, otherSites: [] });
  assert.equal(unlock.length, 2);
});
