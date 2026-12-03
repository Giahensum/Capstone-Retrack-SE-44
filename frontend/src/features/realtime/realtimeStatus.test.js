import test from 'node:test';
import assert from 'node:assert/strict';
import { pollUnlessPushed, setRealtimeConnected } from './realtimeStatus.js';

const q = (extra = {}) => ({ state: { status: 'success', ...extra } });

test('chỉ hỏi định kỳ khi realtime không dùng được', (t) => {
  t.after(() => setRealtimeConnected(false));
  assert.equal(pollUnlessPushed(q(), 5000), 5000);
  setRealtimeConnected(true);
  assert.equal(pollUnlessPushed(q(), 5000), false);
  assert.equal(pollUnlessPushed(q({ status: 'error' }), 5000), 5000);
  assert.equal(pollUnlessPushed(q({ fetchFailureCount: 2 }), 5000), 5000);
  setRealtimeConnected(false);
  assert.equal(pollUnlessPushed(q({ status: 'error', error: { response: { status: 403 } } }), 5000), false);
});
