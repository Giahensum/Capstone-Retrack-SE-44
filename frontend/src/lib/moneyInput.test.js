import test from 'node:test';
import assert from 'node:assert/strict';
import { parseMoneyInput, moneyInputText, moneyEditValue } from './moneyInput.js';
import { money, unitMoney } from './money.js';
import { money as mobileMoney, unitMoney as mobileUnitMoney } from '../../../mobile/src/helpers/money.js';
import { parseMoneyInput as mobileParse, moneyInputText as mobileText } from '../../../mobile/src/helpers/moneyInput.js';

test('web và mobile trình bày cùng giá trị, không mất chuỗi tiền chính xác', () => {
  for (const value of [0, 500000, '9007199254740993', '10333.333333333', '0.5', '-0.5', null, undefined, '', 'NaN', 'Infinity']) {
    assert.equal(money(value), mobileMoney(value));
    assert.equal(unitMoney(value), mobileUnitMoney(value));
  }
  assert.equal(money('500000'), '500.000 ₫');
  assert.equal(unitMoney('10333.333333333'), '10.333,33 ₫');
  assert.equal(money(null), '—'); assert.equal(money('NaN'), '—');
});

test('ô nhập tách dấu phân cách khỏi giá trị gửi API, không làm tròn hay dùng số thực', () => {
  for (const raw of ['', '0', '500000', '-180000', '10333.33', '1.234567891', '9007199254740993', '1000000000000', '0.001', '-']) {
    const text = moneyInputText(raw);
    assert.equal(parseMoneyInput(text), raw);
    assert.equal(mobileText(raw), text); assert.equal(mobileParse(text), raw);
  }
  assert.equal(moneyInputText('500000'), '500.000');
  assert.equal(moneyInputText('1000000.25'), '1.000.000,25');
  assert.equal(parseMoneyInput('500.000 ₫'), '500000');
  assert.equal(parseMoneyInput('1.000.000,25'), '1000000.25');
  assert.equal(parseMoneyInput('12.25'), '12.25');
});

test('dữ liệu không hợp lệ không bị biến âm thầm thành số tiền khác', () => {
  for (const text of ['abc', '1e5', '12-5', '1,2,3', '1.00.000', '1/2', 'NaN', 'Infinity']) assert.equal(parseMoneyInput(text), null);
  assert.equal(parseMoneyInput('1.000'), '1000');
  assert.equal(parseMoneyInput('1,000'), '1.000');
  // Chuẩn Việt Nam: chấm nhóm nghìn, phẩy số lẻ. Dấu/số lẻ chưa hoàn tất giữ để validation xử lý.
  assert.equal(parseMoneyInput('-'), '-'); assert.equal(parseMoneyInput('12,'), '12.');
});

test('gõ tiếp khi đã xuất hiện dấu nhóm không biến 12345 thành 1,2345', () => {
  let raw = '';
  for (const digit of '1234567890') raw = moneyEditValue(moneyInputText(raw) + digit, moneyInputText(raw));
  assert.equal(raw, '1234567890');
  assert.equal(moneyEditValue('1.234.56', '1.234.567'), '123456');
  assert.equal(moneyEditValue('1.234,5', '1.234,'), '1234.5');
  assert.equal(moneyEditValue('123.', '123'), '123.');
  assert.equal(moneyEditValue('1.234,567891', '1.234,56789'), '1234.567891');
});
