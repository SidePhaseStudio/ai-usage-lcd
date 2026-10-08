# Working build — 28 August 2026

## Verified

- Release executable: `publish/AI Usage LCD.exe` (self-contained Windows x64, .NET 10).
- SHA256: `094980CD31B7975E21418BDF59F0F2F608DCAE52F5AAE13B60481636EF0A67B0`.
- Release build/publish: successful, zero compiler warnings/errors.
- Published executable self-tests: **110 passed**, plus **10 Node capture tests**, including both protocols, shared-VID identity rejection, legacy byte order/init/window frames, failure/reconnect handling, usage parsing and stale readings.
- Latest portrait and saved-landscape LCD diagnostics at 21:17 both exited 0; each read 10/10 handshake bytes and sent 307200 bytes to COM11. The live tray worker is now streaming Landscape.
- Connected LCD: `USB\VID_1A86&PID_5722\2017-2-25`, COM11, **legacy XFZX**.
- Legacy handshake read: 10 of 10 bytes; full RGB565 big-endian payload: 307200 bytes.
- User physical confirmation after the protocol fix: **"yer display is alive"**.
- App left running with `--tray`; local heartbeat shows matching process and legacy LCD streaming.
- Earlier dependency audit reported no known vulnerable packages in the configured NuGet sources. No package changes were made after that audit.

## Important correction

The first handover described a different Rev A screen. Both screens use VID/PID 1A86:5722, so VID/PID-only auto-detection silently chose the wrong protocol. The current build identifies the serial/product, disables RTS/CTS for legacy, sends CA/CE/CB/CC legacy framing and swaps pixels to big-endian. Brightness is N/A on legacy hardware. This correction, not the account readers or artwork, made the physical screen respond.

## Account limitation still outstanding

Claude subscription mode reports Pro. Codex's currently authenticated CLI account reports **Plus**, not the Pro account originally requested. The app truthfully displays the returned account plan and usage. Sign Codex CLI into the intended Pro account and refresh to monitor that subscription. No account changes or purchases were made.

## Evidence and reproduction

See `README.md` for build, self-test and diagnostic commands. Local results are in `artifacts/self-tests.txt`, `artifacts/diagnostics.json` and `artifacts/live-preview.png`. The app's overwritten transport heartbeat is `%LOCALAPPDATA%\CraigyBabyJ\AiUsageLcd\lcd-status.json` and contains no account tokens or usage.

The executable and source file hashes are recorded in `artifacts/checkpoint-hashes.json`. Source handovers are preserved under `reference`.

Not yet physically verified: unplug/replug recovery, Windows startup after reboot, and movement between monitors of different DPI. The terminal-only status-line experiment was reverted after Craig confirmed he uses Claude Desktop. The current subscription reader works without terminal session activity. No browser automation was used after Craig asked about Chrome; subsequent checks used code, serial diagnostics and the local heartbeat only.

## Requested display cleanup

Removed the subtitle (Subscription allowance / % used) and both bottom footer lines. Usage cards, their update indicators, reset times and the clock remain. Rebuilt with zero warnings/errors; all 50 tests pass; published LCD diagnostic returned exit 0 and the tray monitor was restarted.


## Larger small labels

Increased window labels from 13px to 16px, reset/update text from 10px to 12px, and plan labels from 11px to 13px. Colours, card positions, percentages and the clock remain unchanged. Rendered preview visually inspected; 50 tests pass; updated full frame sent successfully to COM11.


## Large LCD text and reclaimed space

Window labels are now 22px bold; reset times, plan labels and update times are 18px. The cards start at y=46 and y=262, using the gap below the title and the space left by the removed footer. Each card is 210px tall. Percentages increased to 18px to remain balanced. No screen footer or subtitle has been restored. The rendered 320x480 frame was inspected for overlap, all 50 published self-tests passed, and a full legacy frame was sent directly to COM11 before restarting the tray monitor.


## Remaining text enlarged

Title and provider names are now 28px. Clock, plan labels and percentages are 22px; reset and update times are 20px. Approved window labels stay at 22px bold. Added two layout-fit checks for 99.9% used and the long reset string; all 52 published tests pass. Normal, high-usage and offline frame renders were inspected. Published full-frame hardware diagnostic returned exit 0 and the tray monitor was restarted.


## Remove repeated update timestamps

Fresh LCD cards no longer show Updated HH:mm. The desktop last-successful-read details remain unchanged. Stale, unavailable and additional-limit notices are retained. Two rendered-state checks cover fresh omission and stale-warning preservation; all 54 published tests pass. Full repaint sent directly to the legacy LCD and tray monitor restarted.


## Claude throttle and misleading login message fixed

Verified a real HTTP 429 (Retry-After: 0), not HTTP 401. The saved Claude credential expiry remained 03:35 on 29 August; no credential or login changes were made. Added typed failure categories and a persisted 5/10/20/40/60-minute cooldown, honoring longer service Retry-After values. Restart and manual refresh preserve the cooldown. Successful reads clear it. Twelve new checks cover heading classification, stale-value retention, cooldown persistence and backoff: all 66 published tests pass.

Published build sent the corrected RATE LIMITED / No sign-in needed screen directly to COM11 and restarted the tray app. Latest diagnostic at 20:41 returned exit 2, with Claude retry eligibility after 20:46. Service recovery is not yet verified; it must not be reported as working live until a later read succeeds.

The user-supplied Reddit post describes a Chrome extension reading Claude website usage data. It is a possible alternative integration, not evidence that switching avoids HTTP 429. No extension installed and no Chrome session accessed.


## Documented Claude status-line integration (21:00)

Replaced Claude HTTP polling completely with the documented Claude Code stdin status-line feed. Removed token reading, private endpoint code, old cooldown and the unshipped 15-minute wrapper. Both monitor readers use the requested 120-second interval. The helper runs on normal Claude Code status-line events and saves only filtered quotas, reset times, a conservative sample timestamp and credential-file metadata (not contents). Identical redraws do not refresh the timestamp. Reset windows disappear rather than becoming invented zeroes, and idle values become stale after six minutes.

Installed C:\Users\Craig\.claude\ai-usage-lcd-statusline.cjs and statusLine.command. Original settings: C:\Users\Craig\.claude\settings.json.ai-usage-lcd-20260828-205907433.bak. Verified all non-statusLine settings were preserved. The configured Git Bash command, given an empty synthetic payload, exited 0 with the expected waiting output. No Claude prompts or inference were sent. The synthetic Node-to-C# quota contract test uses an isolated temporary file, never the production feed.

Release build/publish passed with zero warnings/errors. Published self-tests: 75. Node capture tests: 10. Rendered waiting screen visually inspected; approved large type and card layout preserved. Published --diagnose --lcd read 10/10 handshake bytes and sent 307200 big-endian pixels on COM11. The Claude card now says WAITING FOR CLAUDE CODE, not a sign-in or rate-limit failure. A real status-line quota sample has not yet arrived, so end-to-end live Claude delivery is still pending normal session activity.

Tray process 27068 was verified against the published executable path. Its heartbeat at 21:00:29 reported legacy streaming on COM11, 316160 pixel bytes across two regions. No optical confirmation of this particular repaint has been requested; successful serial delivery is verified. Codex still reports Plus (66% five-hour, 20% weekly at this checkpoint).
## Reverted to subscription polling for Claude Desktop (21:05)

Craig confirmed activity is in Desktop, then explicitly requested the previous reader with both providers at two minutes. The documented status-line callback was the wrong source for that workflow. Restored account-wide OAuth subscription usage, with a persisted two-minute schedule and 429 backoff, while retaining the terminal integration only as optional source code. Removed the exact statusLine.command installed earlier and the unchanged installed helper, preserving other Claude settings and the original backup. No desktop sessions were stopped and no test prompts were sent.

Both default and user settings select ClaudeSource=Subscription and RefreshSeconds=120. Added 16 tests covering cadence, restart/manual-refresh persistence, backoff, longer Retry-After, account metadata invalidation, recovery and parsing. Published self-tests: 91; zero build warnings/errors. Latest hardware diagnostic exited 0, read 10/10 handshake bytes and sent 307200 RGB565 big-endian bytes on COM11. Preview inspected with real Claude and Codex readings. Tray process 19704 restarted; subsequent heartbeat and cache metadata verified. The two-minute cache ensures this restart reused the successful reading rather than sending another immediate Claude request.
## Saved Portrait/Landscape selection; Landscape default (21:17)

Added the Layout dropdown beneath the app preview. Selection saves immediately, updates the upright preview and wakes the panel worker for a full repaint without refreshing provider usage. Landscape is the default in both bundled and class settings, and Craig's user settings are saved to Landscape. Portrait preserves the previous stacked layout. The approved side-by-side landscape cards retain Weekly 28px lower than the initial preview.

The desktop window now reserves a 480px preview area and centers either aspect ratio. Both the live worker and diagnostics share the same pixel conversion: portrait unchanged, landscape rotated 270 degrees into the fixed 320x480 wire frame, so physical clockwise rotation is upright. No new hardware orientation commands or brightness commands were introduced. Changing layout invalidates the diff cache and sends a complete frame. The heartbeat records the last transmitted orientation.

Added settings persistence/default tests, exact wire/preview rotation checks, and actual ComboBox interaction tests, including rollback on a failed save. Hidden form renders of both layouts were inspected for spacing; these are DrawToBitmap artifacts rather than desktop screenshots. A WinForms synchronization context introduced by the UI tests was explicitly restored before asynchronous provider tests. Published tests: 104 passed. Release build/publish: zero warnings/errors.

Both physical orientation diagnostics succeeded. Tray process 20940 resumed automatic monitoring; heartbeat at 21:17:29 verified Landscape on COM11 and 307200 bytes sent. User settings remain RefreshSeconds=120 and ClaudeSource=Subscription. The LCD is no longer a static preview. Optical confirmation of the newly added selector's live switching remains with the user; the approved static layouts and both serial transfers are verified.
## Branded EXE/tray icon, dark window styling and full README

Added original monitor/two-card artwork using the dashboard's navy, mint and peach colours. Assets/app.ico contains nine PNG-backed sizes (16 through 256px); its vector drawing source is Generate-Icon.ps1, with app-icon.png for documentation. The ICO is embedded in the Win32 executable and as a managed resource; the form and NotifyIcon use the managed resource. The existing shortcut now points its IconLocation at the published EXE.

Windows 11 native DWM caption/text/border colours match the UI; standard caption buttons, resizing and snapping are retained. Theme/settings messages reapply the attributes; high contrast restores system caption colours. The tray menu and input controls use the same dark palette, and the layout combo explicitly draws readable selected text. No Windows-wide theme or Explorer process was changed.

Published self-tests: 110 passed. New checks verify form/tray artwork, DPI-dependent Explorer EXE extraction, runtime icon sizes, the 256px ICO image and successful native DWM attribute calls. DwmGetWindowAttribute does not provide readback for these setter attributes on this installation, so tests verify the setter results rather than claiming unsupported readback. Client-area renders were inspected; a composed desktop screenshot of the title bar was not taken. Final publish succeeded without compiler warnings or errors; tray PID 62544 restarted with Landscape and 120-second polling preserved.

README.md was rewritten as a full user/developer guide: purpose, installation, both CLI login paths, Claude endpoint and credential-policy caveats, optional terminal feed, tray/startup controls, orientation, hardware protocols, configuration/cache/privacy, troubleshooting, build/tests/live diagnostics and publishing/licensing considerations. Its JSON settings example matches bundled defaults and code fences are paired. No project license was invented and no GitHub upload was performed.

## 2026-08-30 — Windows startup repaired and live-tested

The enabled HKCU Run entry had not launched the app after the 13:18 Windows boot, despite the executable existing on the local fixed `R:` volume and Windows showing no StartupApproved disable marker. A per-user Task Scheduler replacement was rejected by Windows with `Access is denied` (exit 1), so it was not retained.

The published build now creates `AI Usage LCD.lnk` in Craig's per-user Startup folder without elevation, removes the older Run entry only after the shortcut is saved, and launches with `--tray --startup`. The startup path records an evidence file and waits 20 seconds before starting services so USB devices can settle. Disabling startup removes both current and legacy registrations.

The Release build completed with zero warnings/errors and the published single-file executable passed all 113 tests. SHA-256: `124A1E4DCA313ADE1C3C2DB8D075DDBE74FB21A3441EA2F9E3EC377A127DD8E2`.

The exact installed shortcut was launched manually as a sign-in simulation. `startup-attempt.json` recorded process 43992 completing its delay at 14:04:10. The live LCD heartbeat at 14:04:14 confirmed the same process streaming Landscape to legacy XFZX on COM11, with one 307200-byte RGB565 big-endian frame sent. The app was left running in the tray. The remaining real-world check is the next actual Windows sign-in.

## 2026-08-30 — Claude access-token renewal hardening

The Claude card's 29%/31% values were retained from 28 August. The five-hour reset had passed, producing `Reset due · awaiting data`; the weekly reset remained in the future. Inspection established that Claude Code's access token expired on 29 August while `claude auth status` still reported logged in because refresh metadata remained.

Anthropic documents noninteractive refresh-token input to `claude auth login` through `CLAUDE_CODE_OAUTH_REFRESH_TOKEN` plus `CLAUDE_CODE_OAUTH_SCOPES`. A live exchange using the saved refresh token returned HTTP 400 and the Claude CLI cleared its token fields, showing that the existing refresh credential was server-rejected despite its local expiry date. This validation logged Claude Code out; Craig must perform one normal `claude auth login --claudeai` to establish a fresh credential.

The app now attempts the official CLI exchange five minutes before access-token expiry and once after an unexpected 401. It makes no model prompt, suppresses all child output, passes the refresh token only in the child environment, rejects empty token fields, and restores the original credential atomically if a failed CLI exchange clears it. Authentication failures with retained values now show `SIGN-IN REQUIRED` instead of an ambiguous retry label.

Release and published self-tests: 116 passed. Published SHA-256: `91A90AAD33A6C0145BE31CB6C00BE670B57BE9C7A6F1174D208B59B71FA6C42A`. Process 46376 was left streaming the LCD from the new build. The rollback path is tested; successful automatic renewal awaits a fresh login and a subsequent real expiry/forced 401 validation.

## 2026-09-09 — Frozen Codex display recovered

The LCD transport heartbeat stopped at 23:20:03 on 8 September and process 25972 no longer existed. Windows Application and System logs contained no matching crash, .NET Runtime, power, shutdown or service-failure event around the stop, so the exact exit cause is unconfirmed. The previous UI treated the dashboard window's X button as a full application exit, making an accidental normal close the leading explanation rather than a Codex reader failure.

A direct diagnostic at 00:08:12 succeeded through the Codex app-server `account/rateLimits/read` route: ChatGPT login was valid, plan was Plus, five-hour usage was 1% and weekly usage was 0%. Claude also returned a fresh successful reading. The reader was therefore healthy; the frozen LCD held the last frame because no application process remained.

The X button now hides the dashboard to the system tray. Only the tray menu's Exit command, Windows shutdown, or an external termination stops monitoring. This distinction has automated coverage. The Release and published executable passed all 117 tests, SHA-256 `AC8B6214BAE04156ABB92BBAC12B15604ADFC75676C7C900116D05081A2F135D`. Published process 55372 was left running; its 00:11:09 heartbeat confirmed Landscape streaming on legacy XFZX COM11 with a fresh 307200-byte frame.

## 2026-10-05 — Kimi membership card added; monthly pool corrected

Added Kimi as a third dashboard card alongside Codex and Claude. Key discovery reuses the sk-kimi coding key auto-provisioned by the signed-in Kimi desktop app (%APPDATA%\kimi-desktop\daimon-share\config.toml), with KIMI_API_KEY/KIMI_CODING_API_KEY and the KimiApiKey setting as overrides; only a SHA-256 fingerprint is persisted. The reader (KimiUsageReader.cs) mirrors the Claude subscription schedule: five-minute minimum poll, persisted across restarts, 5/10/20/40/60-minute 429 backoff honouring longer Retry-After.

Both landscape (three 150px cards) and portrait (three stacked cards, windows side by side) were reworked; reset countdowns use a compact "1h 53m · Mon 03:46" form to fit the narrow columns. Rendered previews were visually inspected at native size; layout-fit measurement checks protect the percentage and reset text widths. The desktop form gained a third provider status panel; diagnostics JSON and exit code include Kimi.

Live verification: the undocumented https://api.kimi.com/coding/v1/usages endpoint returns a different shape than community documentation described (remaining counts in limits[].detail plus used_ratio objects under usages). The parser accepts both that shape and the older weekly-strings shape; bursts past a soft limit clamp to a full bar. First deployment read the code-only monthly pool (always 0% for this account); corrected the same day to the account-level limit_month_total — the pool desktop/web usage actually draws from — with limit_month_code as fallback. Confirmed live while the user was active: monthly climbed 26.5% to 30.9% in real time while the 5-hour code-rate window stayed 0/100, matching Kimi's split metering (desktop chat counts monthly only; the 5h window only ticks for Kimi Code agent requests).

Release build/publish: zero warnings/errors. Self-tests grew from 110 to 133, covering key cadence, 429 backoff, key rotation, negative/burst parsing and both response shapes. Commits 8e9001b and 4ca5bb4 on main; pre-change state preserved on branch/tag backup/before-kimi and in the sibling folder "BACKUP before Kimi 2026-10-05". Tray process 55784 streaming Landscape on legacy XFZX COM11 with the corrected monthly reading; serial delivery verified, optical confirmation remains with the user.

## 2026-10-06 — Purchased top-up credit balances on Codex and Claude cards

The user asked for the purchased top-up ("credits") balance at the foot of each provider column, especially Codex and Claude. Live probing established the data sources: Codex's existing `account/rateLimits/read` response already carries a `credits` block (`hasCredits`, `unlimited`, `balance` as a decimal string — this account reads "468.7479400000"); Claude's `api.anthropic.com/api/oauth/usage` returns `extra_usage` (`monthly_limit`, `used_credits`, `currency`, `decimal_places`, `is_enabled`), where remaining = limit − used and can be negative (this account is £-23.00 over its £2000 monthly top-up). Kimi's usage endpoint exposes no balance field — /balance, /credits, /wallet and /extra_usage all 404 — so the Kimi card intentionally shows no credits line.

`UsageSnapshot` gained an optional trailing `Credits` string; `UsageParser.Codex` formats the balance rounded with invariant `#,##0` ("469") or "Unlimited" when flagged; `UsageParser.Claude` maps the currency (GBP £, USD $, EUR €, JPY ¥) and keeps the signed remainder (`N{decimal_places}`) without clamping. A missing `credits`/`extra_usage` block yields null and no line. The renderer draws "Credits {value}" in bold accent at the card foot (landscape y=289 width 130; portrait top+121 width 266), with the plan/notice text shifted up to make room. `Describe()` appends the value for screen-reader/tray text.

Self-tests grew from 133 to 139: Codex balance and Unlimited parsing, absent-block null, Claude signed-currency remainder, and two MeasureString layout-fit checks ("Credits £-23.00", "Credits Unlimited" ≤ 130px at 13px bold). The HasNotice pixel-scan band in the offline-card test moved to y 148..160 after the credits glyphs intruded into the old band. Live `--diagnose` confirmed Codex "Credits 469" and Claude "Credits £-23.00" in both landscape and portrait JSON, and both rendered previews were visually inspected at native size with no overlap.

Release build/publish: zero warnings/errors. Published SHA-256: `A9AD09BACDDF4F14CA8AEDA6EACCAA4E2B9444C452FE35CE30D9FE96920EF3B1`. Tray process 50084 streaming Landscape on legacy XFZX COM11 with fresh heartbeats after the swap; optical confirmation of the credits line on the physical panel remains with the user.

## 2026-10-06 (later) — Claude disabled top-ups read as zero; credits line enlarged

User feedback on the first credits build: the Claude balance should not read £-23.00 because the account has no top-up credits. Inspection of the live `extra_usage` block confirmed `is_enabled: false` — the limit/used pair is not a live balance when top-ups are disabled, so `UsageParser.ClaudeCredits` now reports £0.00 in that case (the signed remainder is still shown for enabled accounts that run past their limit). The credits line was also bumped from 13px to 15px bold in landscape (width allowance 130→140) and 12px to 14px in portrait per the "make it a bit bigger" request; the plan/notice text moved up slightly to keep clearance.

Self-tests: 140 passed — the signed-remainder fixture now sets `is_enabled: true`, a new fixture asserts the disabled case formats "£0.00", and both MeasureString fit checks run at the new 15px size against the 140px allowance. Live `--diagnose` confirmed Codex "469" and Claude "£0.00"; the landscape preview was re-inspected at native size with no clipping or overlap.

Release build/publish: zero warnings/errors. Published SHA-256: `E7B84D44B3678C38B1BD5689F7E7F2633DC78E22D3EA70AAC65396315262DD1E`. Tray process 58992 streaming Landscape on legacy XFZX COM11 with fresh heartbeats; optical confirmation remains with the user.

## 2026-10-06 (later still) — Codex balance dollar-labelled

The Codex credits response carries no currency field; ChatGPT bills purchased credits in USD, so the balance now renders as "$458"-style dollar figures instead of a bare number (the "Unlimited" label is unchanged). Self-tests still 140 passed with the "$469" expectation; live diagnose read "$458" — down from $469 earlier in the evening, confirming the polling reflects real top-up spend. Published SHA-256: `C0838D936CE62B3614B34BE52B7418373F7FC03DAB377AD20661FCF77B2173FD`. Tray process 44704 streaming Landscape on legacy XFZX COM11 with fresh heartbeats; optical confirmation remains with the user.

## 2026-10-06 (correction) — Codex balance is a credit count, not dollars

The dollar label from the previous entry was wrong and is reverted: OpenAI documents Codex usage credits as a metering unit consumed per token at model-specific rates (one credit ≈ $0.04 of API-equivalent value), and the rateLimits balance is a credit count, not a dollar amount. The user — who bought the top-up — flagged it as tokens, and the research backed them. The Codex credits line is a bare number again ("458"-style); README corrected to match. Self-tests still 140 passed. Published SHA-256: `878BE8398FDF918EB3ABF92AE2A2C87C59C7225F2DDEDAB9C88CD7D2BED7075B`. Tray process 17572 streaming Landscape on legacy XFZX COM11; optical confirmation remains with the user.

## 2026-10-08 — Claude credits line hidden while top-ups are disabled

User feedback: a permanent "£0.00" on the Claude card is noise when the account has no top-up credits. `ClaudeCredits` now returns null when `extra_usage.is_enabled` is false, so the card omits the line entirely (Codex already behaved this way for accounts without a credits block). Enabled accounts still show the signed remainder. The disabled-fixture self-test now asserts null. Self-tests still 140 passed. Published SHA-256: `E91873736143BC9F9EFD73AD27A59C5BCC867EDDC0D7547F17F215C5D4DFCFE6`. Tray process 13984 streaming Landscape on legacy XFZX COM11; optical confirmation remains with the user.
