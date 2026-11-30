import test from 'node:test';
import assert from 'node:assert/strict';
import { IMAGE_TOO_LARGE_MESSAGE, MAX_IMAGE_BYTES, splitBySize } from './imageRules.js';

test('ảnh lớn hơn 10MB bị chặn trước khi gửi', () => {
  const big = { name: 'big.jpg', size: MAX_IMAGE_BYTES + 1 };
  const exact = { name: 'exact.jpg', size: MAX_IMAGE_BYTES };
  const small = { name: 'small.jpg', size: 1024 };
  const { accepted, oversized } = splitBySize([big, exact, small]);
  assert.deepEqual(accepted, [exact, small]);
  assert.deepEqual(oversized, [big]);
});

test('thông báo nêu rõ giới hạn 10MB', () => {
  assert.equal(IMAGE_TOO_LARGE_MESSAGE, 'Kích thước ảnh tối đa là 10MB');
});
