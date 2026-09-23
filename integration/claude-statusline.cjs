'use strict';
// Documented stdin feed only. No HTTP, token reads or raw payload storage.
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');

function credentialRevision() {
  const file = path.resolve(process.env.CLAUDE_CONFIG_DIR || path.join(process.env.USERPROFILE, '.claude'), '.credentials.json');
  const hash = crypto.createHash('sha256').update(file.toUpperCase()).digest('hex').toUpperCase();
  try {
    const stat = fs.statSync(file);
    return `${hash}:${Math.floor(stat.mtimeMs)}:${stat.size}`;
  } catch (error) {
    if (error.code === 'ENOENT') return `${hash}:missing`;
    throw error;
  }
}

function capture(data, output, revision, now = new Date()) {
  const windows = [];
  for (const [key, label] of [['five_hour', '5-hour'], ['seven_day', 'Weekly']]) {
    const w = data?.rate_limits?.[key];
    if (!w || typeof w.used_percentage !== 'number' || !Number.isFinite(w.used_percentage) || w.used_percentage < 0 || w.used_percentage > 100 ||
        !Number.isSafeInteger(w.resets_at) || w.resets_at <= now.getTime() / 1000 || w.resets_at > 253402300799) continue;
    windows.push({ Label: label, UsedPercent: w.used_percentage, ResetsAt: new Date(w.resets_at * 1000).toISOString() });
  }
  if (!windows.length) return 'Claude LCD: waiting for quota data';
  let previous;
  try { previous = JSON.parse(fs.readFileSync(output, 'utf8')); } catch { }
  // A redraw is not a fresh provider response. Unchanged quotas keep their age.
  if (previous?.SchemaVersion !== 1 || previous.CredentialRevision !== revision || JSON.stringify(previous.Windows) !== JSON.stringify(windows) || !Number.isFinite(Date.parse(previous.CapturedAt))) {
    fs.mkdirSync(path.dirname(output), { recursive: true });
    const temporary = `${output}.${process.pid}.${crypto.randomUUID()}.tmp`;
    try {
      fs.writeFileSync(temporary, JSON.stringify({ SchemaVersion: 1, CapturedAt: now.toISOString(), CredentialRevision: revision, Windows: windows }));
      fs.renameSync(temporary, output);
    } finally {
      try { fs.unlinkSync(temporary); } catch { }
    }
  }
  return windows.map(w => `${w.Label}: ${w.UsedPercent}% used`).join(' | ');
}

if (require.main === module) {
  try {
    const data = JSON.parse(fs.readFileSync(0, 'utf8'));
    const output = path.join(process.env.LOCALAPPDATA, 'CraigyBabyJ', 'AiUsageLcd', 'claude-statusline.json');
    process.stdout.write(capture(data, output, credentialRevision()) + '\n');
  } catch {
    process.stdout.write('Claude LCD: feed unavailable\n');
  }
}
module.exports = { capture, credentialRevision };
