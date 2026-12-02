import test from 'node:test';
import assert from 'node:assert/strict';
import { initialPartnerTab } from './partnerTabs.js';

test('Mặc định mở nhu cầu và giữ liên kết rõ tab', () => {
  for (const query of ['', 'tab=unknown']) assert.equal(initialPartnerTab(new URLSearchParams(query)), 'demand');
  for (const tab of ['list', 'demand', 'requests']) assert.equal(initialPartnerTab(new URLSearchParams({ tab })), tab);
});
test('DocuSign quay lại luôn mở hợp đồng, không bị tab mặc định che', () => {
  assert.equal(initialPartnerTab(new URLSearchParams('esign=return&tab=demand')), 'requests');
});
