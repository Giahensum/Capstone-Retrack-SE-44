import test from 'node:test';
import assert from 'node:assert/strict';
import {
  actionLabel, actionTone, entityLabel, buildParams, dateRangeError, actionsFor,
  parseSnapshot, compareSnapshots, summarize, EMPTY_FILTERS,
} from './auditHelpers.js';

test('mã đã biết có nhãn tiếng Việt, mã lạ giữ nguyên', () => {
  assert.equal(actionLabel('AUDIT_EXPORT'), 'Xuất nhật ký');
  assert.equal(actionLabel('SOMETHING_NEW'), 'SOMETHING_NEW');
  assert.equal(actionTone('SOMETHING_NEW'), 'slate');
  assert.equal(entityLabel('MarketPrice'), 'Giá thị trường');
  assert.equal(actionLabel('toString'), 'toString');
  assert.equal(entityLabel('constructor'), 'constructor');
});

test('tham số lọc bỏ ô trống và cắt khoảng trắng', () => {
  assert.deepEqual(buildParams(EMPTY_FILTERS), {});
  assert.deepEqual(buildParams({ ...EMPTY_FILTERS, action: 'UPDATE', search: '  kho  ' }), { action: 'UPDATE', search: 'kho' });
});

test('khoảng ngày ngược bị báo lỗi', () => {
  assert.equal(dateRangeError('2026-01-02', '2026-01-02'), '');
  assert.equal(dateRangeError('', '2026-01-02'), '');
  assert.notEqual(dateRangeError('2026-01-03', '2026-01-02'), '');
});

test('hành động lọc theo đối tượng đã chọn', () => {
  const options = { actions: ['CREATE', 'UPDATE'], entities: [{ name: 'User', actions: ['CREATE'] }] };
  assert.deepEqual(actionsFor(options, ''), ['CREATE', 'UPDATE']);
  assert.deepEqual(actionsFor(options, 'User'), ['CREATE']);
  assert.deepEqual(actionsFor(options, 'Khác'), []);
  assert.deepEqual(actionsFor(undefined, ''), []);
});

test('đối chiếu cũ/mới đánh dấu trường đổi, kể cả trường lồng nhau', () => {
  const result = compareSnapshots('{"a":1,"b":{"c":"x"},"d":true}', '{"a":1,"b":{"c":"y"},"e":null}');
  assert.equal(result.mode, 'table');
  assert.deepEqual(result.rows.map((r) => [r.field, r.before, r.after, r.changed]), [
    ['a', '1', '1', false], ['b.c', 'x', 'y', true], ['d', 'Có', '—', true], ['e', '—', 'null', true],
  ]);
  assert.equal(summarize({ oldData: '{"a":1}', newData: '{"a":2}' }), 'Đổi 1 trường: a');
});

test('chỉ có bản mới thì không đánh dấu thay đổi', () => {
  const result = compareSnapshots(null, '{"a":1}');
  assert.equal(result.hasBefore, false);
  assert.equal(result.rows[0].changed, false);
  assert.equal(summarize({}), 'Không kèm dữ liệu');
});

test('dữ liệu không phải đối tượng JSON thì hiện nguyên văn', () => {
  for (const raw of ['Dùng thử 14 ngày', '{"hỏng"', '[1,2]', '"chuỗi"']) {
    assert.equal(parseSnapshot(raw).ok, false);
    const result = compareSnapshots(null, raw);
    assert.equal(result.mode, 'raw');
    assert.equal(result.newText, raw);
  }
});
