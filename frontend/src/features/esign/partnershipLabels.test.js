import test from 'node:test';
import assert from 'node:assert/strict';
import { partnershipLabel, contractStatusLabel, contractActionLabel, contractExpired } from './partnershipLabels.js';

const pending = { contractStatus: 'PENDING_DEPOT' };
const at = '2026-12-01T00:00:00Z';

test('nhãn quan hệ hợp tác không lộ mã tiếng Anh', () => {
  assert.equal(partnershipLabel('DECLINED'), 'Không hợp tác');
  assert.equal(partnershipLabel('APPROVED'), 'Đang hợp tác');
  assert.equal(partnershipLabel(undefined), 'Chưa xác định');
});

test('hợp đồng đang chờ nói rõ còn thiếu chữ ký bên nào', () => {
  assert.equal(contractStatusLabel(pending), 'Chờ hai bên ký');
  assert.equal(contractStatusLabel({ ...pending, factorySignedAt: at }), 'Chờ chủ vựa ký');
  assert.equal(contractStatusLabel({ ...pending, depotSignedAt: at }), 'Chờ nhà máy ký');
  assert.equal(contractStatusLabel({ contractStatus: 'REJECTED' }), 'Đã từ chối');
});

test('hợp đồng quá hạn hiện "Đã hết hạn"', () => {
  const old = { contractStatus: 'ACTIVE', contractExpiresAt: '2026-01-01T00:00:00Z' };
  assert.equal(contractExpired(old, new Date(at)), true);
  assert.equal(contractStatusLabel(old, new Date(at)), 'Đã hết hạn');
  assert.equal(contractStatusLabel({ contractStatus: 'ACTIVE', contractExpiresAt: '2027-01-01T00:00:00Z' }, new Date(at)), 'Đang hiệu lực');
});

test('nút mở hợp đồng theo chữ ký của từng bên', () => {
  const factorySigned = { ...pending, factorySignedAt: at };
  assert.equal(contractActionLabel(factorySigned, 'FACTORY'), 'Xem hợp đồng');
  assert.equal(contractActionLabel(factorySigned, 'DEPOT'), 'Xem và ký hợp đồng');
  assert.equal(contractActionLabel(pending, 'FACTORY'), 'Xem và ký hợp đồng');
  assert.equal(contractActionLabel({ contractStatus: 'ACTIVE' }, 'DEPOT'), 'Xem hợp đồng');
});
