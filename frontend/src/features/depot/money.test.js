import test from 'node:test';
import assert from 'node:assert/strict';
import { amount, decimalText, money, unitMoney } from './money.js';

test('làm tròn nửa đồng ra xa 0, cùng quy tắc backend', () => {
  assert.equal(money('2.5'), '3 ₫');
  assert.equal(money('-2.5'), '-3 ₫');
  assert.equal(money('-0.49'), '0 ₫');
});
test('giữ nguyên chuỗi tiền lớn vượt số nguyên an toàn JavaScript', () => {
  assert.equal(money('9007199254740993'), '9.007.199.254.740.993 ₫');
  assert.equal(unitMoney('9007199254740993.555'), '9.007.199.254.740.993,56 ₫');
});
test('đơn giá 2 số lẻ và lượng 3 số lẻ chỉ là cách hiển thị', () => {
  assert.equal(unitMoney('30003.000300030'), '30.003 ₫');
  assert.equal(unitMoney('6666.666666667'), '6.666,67 ₫');
  assert.equal(decimalText('1.111', 3), '1,111');
  assert.equal(decimalText('1e-3', 3), '0,001');
});
test('lấy trường decimal chính xác của API và giữ nguyên null chưa xác định', () => {
  assert.equal(amount({ cost: 9007199254740992, amounts: { cost: '9007199254740993' } }, 'cost'), '9007199254740993');
  assert.equal(amount({ cost: 1, amounts: { cost: null } }, 'cost'), null);
  assert.equal(amount({ cost: 5 }, 'cost'), 5);
});
test('không hiển thị NaN/Infinity hoặc chuỗi không hợp lệ thành số tiền', () => {
  for (const value of ['NaN','Infinity','abc','1e999']) assert.equal(decimalText(value), '—');
});
