import test from 'node:test';
import assert from 'node:assert/strict';
import {
  payoutActions, payoutStatusMeta, providerUsable, autoTransferDefault, validateBankForm, buildBankBody, bankHelpText,
  bankStatusMeta, BANK_POLICY_TEXT, newTestKey,
} from './subscriptionPayout.js';

test('payoutActions theo trạng thái lệnh chuyển', () => {
  assert.deepEqual(payoutActions({ status: 'APPROVED', payoutStatus: null }), { start: true, retry: false, reconcile: false, manual: true, manualNeedsConfirm: false });
  assert.equal(payoutActions({ status: 'APPROVED', payoutStatus: 'FAILED' }).retry, true);
  assert.equal(payoutActions({ status: 'APPROVED', payoutStatus: 'PENDING' }).retry, true);
  const unknown = payoutActions({ status: 'APPROVED', payoutStatus: 'UNKNOWN' });
  assert.equal(unknown.reconcile, true);
  assert.equal(unknown.retry, false);
  assert.equal(unknown.manualNeedsConfirm, true);
  assert.equal(payoutActions({ status: 'APPROVED', payoutStatus: 'PROCESSING' }).manualNeedsConfirm, true);
  assert.deepEqual(payoutActions({ status: 'REFUNDED', payoutStatus: 'PAID' }), { start: false, retry: false, reconcile: false, manual: false, manualNeedsConfirm: false });
});

test('mặc định chuyển tự động chỉ khi kênh chi dùng được và tài khoản đã duyệt', () => {
  assert.equal(providerUsable({ provider: 'SIMULATED' }), true);
  assert.equal(providerUsable({ provider: 'PAYOS', payOsConfigured: false }), false);
  assert.equal(providerUsable({ provider: 'PAYOS', payOsConfigured: true }), true);
  assert.equal(autoTransferDefault({ payout: { ownerBankStatus: 'VERIFIED' } }, { provider: 'SIMULATED' }), true);
  assert.equal(autoTransferDefault({ payout: { ownerBankStatus: 'PENDING_VERIFICATION' } }, { provider: 'SIMULATED' }), false);
  assert.equal(autoTransferDefault({ payout: { ownerBankStatus: 'VERIFIED' } }, undefined), false);
});

test('nhãn trạng thái', () => {
  assert.equal(payoutStatusMeta(null), null);
  assert.equal(payoutStatusMeta('UNKNOWN').tone, 'red');
  assert.equal(bankStatusMeta(undefined).label, 'Chưa có tài khoản');
  assert.equal(bankStatusMeta('VERIFIED').label, 'Đã duyệt');
});

test('form ngân hàng: BIN 6 số, số tài khoản 6–20 số, tên chủ tài khoản', () => {
  assert.deepEqual(validateBankForm({ bankBin: '970436', accountNumber: '0123456789', accountName: 'NGUYEN VAN A' }), {});
  assert.ok(validateBankForm({ bankBin: '', accountNumber: '0123456789', accountName: 'A B' }).bankBin);
  assert.ok(validateBankForm({ bankBin: '970436', accountNumber: '12 34', accountName: 'A B' }).accountNumber);
  assert.ok(validateBankForm({ bankBin: '970436', accountNumber: '0123456789', accountName: ' ' }).accountName);
  assert.deepEqual(buildBankBody({ bankBin: '970436', accountNumber: ' 0123456789 ', accountName: ' A B ' }, [{ bin: '970436', name: 'Vietcombank' }]),
    { bankName: 'Vietcombank', bankBin: '970436', accountNumber: '0123456789', accountName: 'A B' });
});

test('giải thích tài khoản không nhắc thời gian chờ', () => {
  assert.match(bankHelpText(null), /chưa nhập/);
  assert.match(bankHelpText({ accountNumberMasked: '****1', status: 'VERIFIED' }), /đã được Admin duyệt/);
  assert.match(bankHelpText({ accountNumberMasked: '****1', status: 'PENDING_VERIFICATION' }), /chờ Admin duyệt/);
  assert.match(bankHelpText({ accountNumberMasked: '****1', status: 'REJECTED' }), /từ chối/);
  assert.match(BANK_POLICY_TEXT, /không có thời gian chờ/);
});

test('khóa chuyển thử là hex 16 ký tự', () => {
  assert.match(newTestKey(), /^[0-9a-f]{16}$/);
  assert.equal(newTestKey(() => 0), '0000000000000000');
});
