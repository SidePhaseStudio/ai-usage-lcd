const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const crypto = require('node:crypto');
const { capture } = require('./claude-statusline.cjs');
const now = new Date('2026-08-28T18:00:00Z');
const reset = now.getTime() / 1000 + 18000;
const payload = { rate_limits: { five_hour: { used_percentage: 23.5, resets_at: reset }, seven_day: { used_percentage: 41.2, resets_at: reset + 600000 } } };
function fixture(t) {
  const file = path.join(os.tmpdir(), `ai-usage-lcd-feed-test-${crypto.randomUUID()}.json`);
  t.after(() => { if (fs.existsSync(file)) fs.unlinkSync(file); });
  return { file, read: () => JSON.parse(fs.readFileSync(file, 'utf8')), write: (data, revision = 'test', date = now) => capture(data, file, revision, date) };
}
test('captures only quotas and reset times; never raw session data', t => {
  const f = fixture(t);
  assert.equal(f.write({ ...payload, session_id: 'PRIVATE_SESSION', transcript_path: 'PRIVATE_PATH', model: { id: 'PRIVATE_MODEL' } }), '5-hour: 23.5% used | Weekly: 41.2% used');
  assert.deepEqual(Object.keys(f.read()).sort(), ['CapturedAt', 'CredentialRevision', 'SchemaVersion', 'Windows']);
  assert.equal(fs.readFileSync(f.file, 'utf8').includes('PRIVATE'), false);
  assert.equal(f.read().Windows[0].ResetsAt, new Date(reset * 1000).toISOString());
});
test('redraws preserve age instead of pretending to refresh service data', t => {
  const f = fixture(t); f.write(payload); f.write(payload, 'test', new Date(now.getTime() + 120000));
  assert.equal(f.read().CapturedAt, now.toISOString());
});
test('changed percentages update the saved sample atomically', t => {
  const f = fixture(t); f.write(payload);
  const changed = structuredClone(payload); changed.rate_limits.five_hour.used_percentage = 24;
  const later = new Date(now.getTime() + 120000); f.write(changed, 'test', later);
  assert.equal(f.read().Windows[0].UsedPercent, 24); assert.equal(f.read().CapturedAt, later.toISOString());
});
test('new login metadata replaces cached ownership even with identical quotas', t => {
  const f = fixture(t); f.write(payload); f.write(payload, 'changed', new Date(now.getTime() + 120000));
  assert.equal(f.read().CredentialRevision, 'changed'); assert.notEqual(f.read().CapturedAt, now.toISOString());
});
test('absent limits cannot erase or refresh an existing sample', t => {
  const f = fixture(t); f.write(payload); const old = fs.readFileSync(f.file, 'utf8');
  assert.match(f.write({ context_window: { used_percentage: 99 } }), /waiting/);
  assert.equal(fs.readFileSync(f.file, 'utf8'), old);
});
test('unknown quotas never become zero', t => {
  const f = fixture(t); f.write({}); assert.equal(fs.existsSync(f.file), false);
});
test('weekly-only data remains weekly, and actual zero is accepted', t => {
  const f = fixture(t); f.write({ rate_limits: { seven_day: { used_percentage: 0, resets_at: reset } } });
  assert.deepEqual(f.read().Windows.map(w => [w.Label, w.UsedPercent]), [['Weekly', 0]]);
});
test('invalid percentages and reset times are rejected', t => {
  const f = fixture(t);
  for (const value of [-1, 101, NaN, Infinity, null, '23']) {
    f.write({ rate_limits: { five_hour: { used_percentage: value, resets_at: reset } } });
    assert.equal(fs.existsSync(f.file), false);
  }
  for (const value of [0, null, '123', 1e20]) {
    f.write({ rate_limits: { five_hour: { used_percentage: 3, resets_at: value } } });
    assert.equal(fs.existsSync(f.file), false);
  }
});
test('expired limits are not written back as current', t => {
  const f = fixture(t); f.write(payload, 'test', new Date((reset + 1) * 1000));
  assert.deepEqual(f.read().Windows.map(w => w.Label), ['Weekly']);
});
test('damaged old cache is replaced by a valid snapshot', t => {
  const f = fixture(t); fs.writeFileSync(f.file, '{broken'); f.write(payload);
  assert.equal(f.read().Windows.length, 2);
});
