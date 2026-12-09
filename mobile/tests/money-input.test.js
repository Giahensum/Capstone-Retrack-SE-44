import test from 'node:test';
import assert from 'node:assert/strict';
import { moneyEditValue, moneyInputText } from '../src/helpers/moneyInput.js';
import { parsePrice, itemTotal, validateRows } from '../src/helpers/collection.js';

test('đơn giá có dấu nhóm vẫn gửi số nguyên gốc và giữ cách tính thành tiền thu gom', () => {
  let raw = '';
  for (const digit of '15001') raw = moneyEditValue(moneyInputText(raw) + digit, moneyInputText(raw));
  assert.equal(moneyInputText(raw), '15.001');
  assert.equal(parsePrice(raw), 15001);
  assert.deepEqual(validateRows([{ materialType: 'PET', weight: '1,25', price: raw }]),
    [{ materialType: 'PET', weightKg: 1.25, pricePerKg: 15001 }]);
  assert.equal(itemTotal(1.25, parsePrice(raw)), 18751);
  assert.throws(() => validateRows([{ materialType: 'PET', weight: '1,25', price: '15001.5' }]));
});
