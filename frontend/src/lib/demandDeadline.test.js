import test from 'node:test';
import assert from 'node:assert/strict';
import { demandDeadlineIso, demandDeadlineDay, demandDeadlineLabel } from './demandDeadline.js';

test('hạn Factory ngày 06/12 kết thúc đúng ngày 06/12 tại Depot và khi mở sửa', () => {
  const saved = demandDeadlineIso('2026-12-06');
  assert.equal(saved, '2026-12-06T16:59:59.000Z');
  assert.equal(demandDeadlineDay(saved), '2026-12-06');
  assert.equal(demandDeadlineLabel(saved), '06/12/2026');
  assert.equal(demandDeadlineDay('2026-12-06T17:00:00Z'), '2026-12-07');
});

test('đổi năm, tháng, năm nhuận và offset vẫn cùng ngày Việt Nam', () => {
  for (const day of ['2026-12-31', '2027-01-01', '2028-02-29', '2026-01-31']) {
    assert.equal(demandDeadlineDay(demandDeadlineIso(day)), day);
    assert.equal(demandDeadlineDay(`${day}T23:59:59+07:00`), day);
  }
  assert.equal(demandDeadlineDay('2026-12-31T18:00:00Z'), '2027-01-01');
});

test('không tự chấp nhận ngày tràn hoặc làm hỏng ngày rỗng', () => {
  for (const invalid of ['2026-02-29', '2026-02-30', '2026-13-01', '', null, '06/12/2026']) assert.throws(() => demandDeadlineIso(invalid));
  assert.equal(demandDeadlineDay(null), '');
  assert.equal(demandDeadlineLabel('invalid'), 'Chưa cập nhật');
});
