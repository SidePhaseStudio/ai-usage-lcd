# AI Usage LCD 3.5

<img src="LcdPanelApp/Assets/app-icon.png" width="96" height="96" alt="AI Usage LCD icon">

A native Windows 11 app that shows **Codex, Claude and Kimi subscription usage on a compatible 3.5-inch USB LCD**. It includes an on-screen preview, a system tray menu, saved portrait/landscape layouts, and automatic usage updates.

This is a usage dashboard, not a chat client. It does not send AI prompts, estimate usage from token counts, purchase credits, or redeem subscription resets.

> **Claude integration notice:** the default Claude reader uses an undocumented endpoint and a locally saved Claude Code OAuth credential. It is not an officially supported third-party subscription API. Anthropic restricts third-party use of subscription credentials; signing in through its official CLI does not by itself settle whether a separate reader is permitted. Review [Anthropic's authentication and credential rules](https://code.claude.com/docs/en/legal-and-compliance#authentication-and-credential-use) and obtain clarification before distributing this integration. The documented terminal status-line alternative has different limitations, explained below.

## Features

- Five-hour and weekly (or monthly, for newer Kimi plans) usage percentages when supplied by the account.
- Progress bars, reset countdowns and local reset dates/times.
- Purchased top-up credit balances at the foot of the Codex and Claude cards (Codex from the `rateLimits.credits` block — a credit count, since Codex meters usage in credits per token rather than money; Claude from `extra_usage` monthly top-ups — the line is hidden while top-ups are disabled and signed when enabled spend runs past the limit). Kimi's endpoint exposes no balance, so its card shows no credits line.
- Optional **API today** spend on the Codex card, read from OpenAI's documented organization costs API when an Admin API key is saved through the app settings. The key is protected for the current Windows user and never stored in the repository, cache or diagnostics.
- **Landscape by default:** three cards side by side (Codex, Claude, Kimi), each showing its rolling window and weekly/monthly quota.
- Portrait option with three stacked cards; each card shows its two usage windows side by side.
- Layout changes save immediately and repaint the LCD without extra usage queries.
- Two-minute provider refresh by default; display changes are checked every five seconds.
- Cached Claude readings and persistent rate-limit backoff.
- Clear stale, unavailable, authentication and rate-limit states; unknown usage is never displayed as zero.
- Custom EXE, window and system tray icon.
- Dark Windows 11 title bar, controls and tray menu matching the dashboard.
- One-click setup and repair actions that open the official Codex or Claude sign-in when a local CLI session needs attention.
- Optional startup in the system tray when signing into Windows.
- Automatic USB reconnect attempts and partial screen updates.

The percentages mean **subscription allowance consumed**, not money spent, remaining allowance, model context fullness or a count of tokens. The app displays the plan reported by the provider; it does not assume every account is Pro.

## Requirements

| Component | Requirement |
| --- | --- |
| Operating system | Windows 11, x64 |
| LCD | A supported 320 × 480 USB serial panel; see hardware compatibility below |
| Internet | Required to retrieve account usage |
| Codex | Installed Codex CLI, signed into the relevant ChatGPT account |
| Claude subscription mode | Installed Claude Code with a saved subscription login for the relevant account; see the integration notice above |
| Kimi | Kimi desktop app signed in (its auto-provisioned coding key is discovered automatically), a `KIMI_API_KEY`/`KIMI_CODING_API_KEY` environment variable, or `KimiApiKey` in settings |
| .NET runtime | Included in the published application; a separate runtime installation is not required |
| Node.js | Needed for the optional status-line helper and development tests; also if installing a CLI through npm |

You can use the desktop preview without connecting an LCD. The app will report that it is looking for a supported device.

## Install and run

1. Obtain a trusted Windows x64 release, or build the project using the instructions below. This repository does not contain the generated `publish` directory.
2. Keep `AI Usage LCD.exe` and `appsettings.json` together in a permanent folder. There is currently no installer or automatic updater.
3. Install and sign into the provider CLI tools as described below.
4. Connect the LCD with a USB data cable. Close the vendor's screen software so it does not hold the serial port.
5. Run `AI Usage LCD.exe`. Automatic device selection is the default.
6. For landscape, turn the physical panel **90° clockwise** from its portrait position.

The application is currently unsigned. Windows may display a publisher warning; verify the source and release before running it. Administrator privileges are not required by the app itself.

An existing shortcut in a developer's checkout may contain machine-specific paths. For a different PC, create a new shortcut to that PC's executable rather than reusing the developer shortcut.

## Signing in

The LCD app has **Set up / repair Codex** and **Set up / repair Claude** actions in its window and tray menu. They open the official CLI sign-in on the user's own Windows account and PC, so a new user does not need to find or type a command. Complete the browser step; the dashboard detects the refreshed login automatically, and **Refresh now** checks immediately. Do not copy somebody else's authentication files or paste tokens into this project's settings.

### Codex / ChatGPT

1. Install the official [Codex CLI](https://developers.openai.com/codex/cli).
2. Open PowerShell or Windows Terminal and run:

   ```powershell
   codex login
   ```

3. Complete the browser sign-in with the ChatGPT account whose Codex allowance you want to monitor. Use ChatGPT subscription login, not an API key, for subscription allowance.
4. Check the login if necessary:

   ```powershell
   codex login status
   ```

5. Open the LCD app or choose **Refresh now**.

The LCD app launches a short-lived local `codex app-server` and sends `initialize`, `initialized`, and `account/rateLimits/read`. It does not start a conversation or submit a model request. Authentication and token renewal are handled by Codex itself. `CODEX_HOME` is respected when configured.

#### Optional OpenAI API spend

To add API spend to the Codex card, create an [OpenAI Admin API key](https://platform.openai.com/settings/organization/admin-keys) for the API organization whose spend you want to monitor. Open the LCD app, paste it in **OpenAI admin key**, and choose **Save settings**. The box remains blank after saving and the encrypted value can be removed with **Clear API key**. The app reads the documented organization costs API once every five minutes and displays today's and month-to-date spend, including `$0.00` when the key is valid but there has been no spend. A rejected key is shown plainly on the LCD. This is API spend only; OpenAI does not provide a supported live prepaid-credit-balance API.

If the app shows Plus when you expected Pro, check which account the CLI is using. The displayed plan comes from the provider and cannot be fixed by editing a label.

For account switching, use `codex logout`, then `codex login` with the intended account. See the [official authentication documentation](https://developers.openai.com/codex/auth) and [app-server protocol](https://developers.openai.com/codex/app-server).

### Claude subscription mode — current default

Read the Claude integration notice at the top before using or distributing this mode.

1. Install [Claude Code using Anthropic's instructions](https://code.claude.com/docs/en/quickstart).
2. Start the interactive terminal application:

   ```powershell
   claude
   ```

3. Complete the official sign-in flow. If already signed into a different account or authentication method, enter `/login` inside Claude Code and choose your Claude subscription account.
4. Use the **same account as Claude Desktop or claude.ai** if that is the activity you want reflected in the subscription totals.
5. Open the LCD app or choose **Refresh now**. A saved polling deadline or rate-limit cooldown may delay the next request.

Signing into Claude Desktop alone is not enough for this implementation: the reader looks for Claude Code's local credential at `%USERPROFILE%\.claude\.credentials.json`, or inside `CLAUDE_CONFIG_DIR` when set. It sends the access token only to the fixed HTTPS usage endpoint. Before a short-lived access token expires, the dashboard starts the installed official Claude Code client briefly and lets that client renew and rotate its own credential. The dashboard never calls an undocumented OAuth token endpoint or copies a refresh token. If Claude Code cannot renew its own login, select **Set up / repair Claude** to run the official interactive sign-in.

Unlike the status-line alternative, this mode does **not** require ongoing terminal activity. Do not spend tokens sending test prompts just to refresh the LCD.

If the refresh token itself has been revoked or corrupted, use **Set up / repair Claude** once; automatic renewal cannot repair a server-rejected refresh token. **HTTP 429 is a rate limit, not a request to sign in again.**

The endpoint is `https://api.anthropic.com/api/oauth/usage`. It is undocumented and may change, reject access or rate-limit requests. Claude subscription checks use a minimum five-minute cache interval; restarts and **Refresh now** honour the same saved deadline. API keys and Anthropic Console billing endpoints are not substitutes for these consumer subscription allowance figures.

### Optional Claude terminal status-line mode

This alternative consumes the [documented Claude Code status-line data](https://code.claude.com/docs/en/statusline) rather than making its own Claude usage requests.

**It requires activity in an interactive Claude Code terminal session. Claude Desktop activity does not produce this local status-line feed.** It is therefore not a replacement for independent monitoring of desktop usage.

To configure it:

1. Install Node.js and sign into Claude Code with the intended subscription account.
2. Close the LCD app.
3. From the project folder, run:

   ```powershell
   .\integration\Install-ClaudeStatusLine.ps1
   ```

4. Edit the LCD app's user settings and set `"ClaudeSource": "StatusLine"`.
5. Restart the LCD app and use Claude Code normally.

The installer backs up Claude's settings in its configuration directory, preserves unrelated settings, and refuses to replace an unrelated existing status line. It copies the helper there and adds `statusLine.command`. It honors `CLAUDE_CONFIG_DIR`; rerun the installer after updating the helper.

Claude Code supplies quota fields after an API response in the session. Either window may be absent. The helper saves only filtered quotas, reset times and cache metadata. Repeated identical redraws do not make old values fresh; the LCD marks old data stale and removes expired windows instead of inventing zero usage. This feed does not provide plan tier, so its card displays PLAN.

To revert, close the LCD app, change `ClaudeSource` back to `Subscription`, and remove only this project's `statusLine` entry from Claude's settings. Once no command references it, remove `ai-usage-lcd-statusline.cjs` from that directory. Keep any unrelated settings changes; do not blindly overwrite them with an old backup.

### Kimi

Kimi usage comes from the Kimi Code platform's `https://api.kimi.com/coding/v1/usages` endpoint. Like the Claude subscription endpoint, it is undocumented and may change, reject access or rate-limit requests; the app parses both the current response shape (remaining counts, monthly ratios) and the older weekly shape.

No separate sign-in step is needed when the Kimi desktop app is installed and signed in: the dashboard discovers the `sk-kimi-...` coding key that app auto-provisions at `%APPDATA%\kimi-desktop\daimon-share\config.toml`. That key shares the same Kimi membership quota as the desktop app, the CLI and third-party tools. Alternatively set a `KIMI_API_KEY` / `KIMI_CODING_API_KEY` environment variable or the `KimiApiKey` setting. Only a SHA-256 fingerprint of the resolved key is cached locally, never the key itself.

The card shows the rolling 5-hour window plus the weekly quota on legacy plans, or the account-level monthly total on newer plans that removed the weekly limit (the same pool Kimi desktop and web usage draw from; a code-only pool is used as fallback when the total is not reported). If no key is found, the Kimi card shows a sign-in notice and no request is made. The Kimi usage endpoint does not expose any purchased top-up balance, so unlike Codex and Claude the Kimi card has no credits line.

## App controls and system tray

| Control | Behaviour |
| --- | --- |
| Layout | Select Landscape or Portrait; saves and repaints immediately |
| Refresh (sec) | Provider refresh interval, 60–3600 seconds; default 120 |
| LCD port | Blank for automatic detection, or an explicit port such as `COM11` |
| Brightness | Available only on identified Rev A hardware; N/A for the legacy panel |
| Save settings | Saves the port, refresh interval and brightness controls |
| Refresh now | Requests a read; does not bypass Claude's saved polling deadline or cooldown |
| Reconnect LCD | Repeats device identification and initialization, then sends a full frame |
| Hide to tray | Hides the window while monitoring continues |
| Usage page buttons | Open the selected provider's usage page in your default browser |
| Start in tray when I sign in to Windows | Opt-in startup for the current Windows user |

Double-click the tray icon to reopen the dashboard. Right-click it for **Open dashboard**, **Refresh usage**, or **Exit**. Windows may place the icon in the tray overflow area.

Closing the dashboard window with **X hides it to the tray**, so monitoring and LCD updates continue. Use **Exit** from the tray icon's right-click menu to stop the app. The LCD retains the last image after exit, but that image no longer updates.

Startup creates `AI Usage LCD.lnk` in the current user's Windows Startup folder. The app waits twenty seconds after Windows launches it, giving USB devices time to become available, then opens directly in the tray. This method does not need administrator rights. Put the executable in its permanent location before enabling startup. If you move it later, disable and re-enable startup from the new copy. Older releases used the current user's Windows Run key; the app migrates that entry automatically.

The title bar uses native Windows 11 colours, preserving normal window controls, dragging and snapping. High-contrast mode leaves title-bar colours under Windows control. Changing the app appearance does not change the Windows-wide theme.

## Refresh, cache and error handling

Both providers normally refresh every **120 seconds**. Provider refresh is separate from screen drawing: changed pixels are checked every five seconds, and a layout change wakes the display worker immediately.

Claude subscription and Kimi reads reserve their next allowed request time before networking. Manual refresh, app restart and diagnostics respect this persisted deadline. Consecutive HTTP 429 responses back off for **5, 10, 20, 40 and then 60 minutes**; a longer provider `Retry-After` is honoured. A successful read resets the escalating failure count.

An existing quota reading is retained as stale after a failure. With the default refresh interval, a reading older than six minutes is also stale. Unknown data remains unknown. A reset timestamp passing does not prove that the allowance is zero; the app waits for provider data.

Switching layout does not trigger a provider request or alter the refresh interval.

## Hardware compatibility

This is not a universal USB-monitor driver. It supports two known protocol families and requires a recognised device identity.

| Identity | Protocol | Serial flow control | Pixels |
| --- | --- | --- | --- |
| XFZX legacy, serial `2017-2-25` | Legacy | None | RGB565 big-endian |
| Turing / UsbMonitor Rev A, serial `USB35INCHIPSV2` | Rev A | RTS/CTS | RGB565 little-endian |

Both families may use `VID_1A86&PID_5722`. That shared ID alone is insufficient: the wrong protocol can appear to send successfully while leaving the screen blank. Unknown or conflicting identities are rejected. Choosing a COM port does not bypass this safety check. Unrelated displays, including the `PID_CA21` device, are ignored.

If multiple recognised panels are attached, select the intended COM port. Windows Device Manager can help identify it. Do not guess the device from the screen size or a shared VID/PID alone.

### Legacy panel details

- 115200 baud, 8 data bits, no parity, 1 stop bit, DTR enabled, no flow control.
- One-second settling period after opening the port.
- Ten-byte CA/HELLO exchange, followed by CE/INIT1 and CB/INIT2.
- CC/window command uses inclusive coordinates, followed by contiguous big-endian RGB565 pixels.
- A complete 320 × 480 frame contains 307,200 pixel bytes.
- Partial updates send changed bands without repeating initialization.

**The original legacy panel has no confirmed software brightness control.** The app deliberately disables brightness for it and never sends Rev A brightness commands to it.

Landscape is implemented by rotating rendered pixels into the known 320 × 480 wire format; it does not depend on an undocumented hardware rotation command. Turn the panel clockwise to view it upright.

A serial failure disconnects the transport. The app retries after ten seconds, identifies the device again, initializes it and sends a full frame. The legacy panel has been physically confirmed working; Rev A packet behaviour and failure recovery have automated coverage, but not every hardware variant has been physically tested.

## Configuration and local files

User settings are stored at:

```text
%LOCALAPPDATA%\CraigyBabyJ\AiUsageLcd\settings.json
```

The `appsettings.json` beside the executable supplies defaults only when no user settings file exists. Advanced settings require restarting the app after manual edits.

```json
{
  "BrightnessPercent": 65,
  "ComPort": "",
  "RefreshSeconds": 120,
  "Orientation": "Landscape",
  "CodexExecutable": "",
  "ClaudeStatusLinePath": "",
  "ClaudeSource": "Subscription",
  "KimiApiKey": ""
}
```

`CodexExecutable` can specify a native `codex.exe` if discovery fails. The installed npm native binary is preferred over Windows Store aliases and PATH shims. `ClaudeStatusLinePath` optionally selects a different producer's compatible local feed; the supplied helper writes to the default location. `KimiApiKey` optionally overrides the discovered Kimi coding key; leave it blank to use the Kimi desktop app's provisioned key or the environment variables above.

The same local application directory may contain:

| File | Contents |
| --- | --- |
| `claude-subscription-cache.json` | Quotas, sample time, polling deadline, failure count and non-secret credential-file metadata |
| `claude-statusline.json` | Filtered quotas from the optional terminal helper |
| `kimi-cache.json` | Kimi quotas, sample time, polling deadline, failure count and a SHA-256 fingerprint (never the key itself) |
| `lcd-status.json` | Process ID, orientation, transmit counters, transport state and heartbeat time |
| `startup-attempt.json` | Last Windows Startup launch time, executable path, process ID and startup result; no account data |
| `claude-cooldown.json` | Legacy cooldown metadata from older builds; respected if still active |

The credential revision uses a path hash, modification time and file size to invalidate an old cache after login metadata changes. It is not a provider account identifier. Do not mix multiple Claude accounts across simultaneous sessions and assume the cache can identify them reliably.

## Privacy and security

- Each user supplies their own provider login through the official tools.
- No credentials belong in this repository or the LCD app's settings.
- The app does not write tokens to its cache, logs or diagnostics. Claude subscription mode does read an existing token in memory to authenticate its fixed usage request. The Kimi reader reads its API key only in memory; persisted state stores a SHA-256 fingerprint.
- Codex authentication stays with its CLI. Raw CLI stderr is discarded rather than logged.
- The app does not send telemetry, AI prompts, purchases or reset requests.
- It does not automatically launch browsers; only the explicit usage-page buttons do so. Official CLI login may open a browser as part of authentication.
- Diagnostic JSON and images can contain private usage percentages, plan names and timestamps. Do not upload them without reviewing them.

`publish/`, `artifacts/`, build outputs and logs are ignored by Git. That is not a substitute for checking what will be committed. Review `reference/`, `KNOWN-GOOD.md`, shortcuts, local paths and any copied files before publishing; never include `.credentials.json`, Codex authentication files or other secrets.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| Codex CLI not found | Install the official CLI, verify `codex --version`, or set `CodexExecutable` to the native executable |
| Codex asks for sign-in | Choose **Set up / repair Codex** and complete the ChatGPT browser login |
| Wrong Codex plan | Check the CLI account with `codex login status`; sign into the intended ChatGPT account |
| Claude asks for sign-in | Choose **Set up / repair Claude** and complete the Claude browser login. Normal access-token expiry is renewed automatically; this message means the refresh token was rejected or absent |
| Claude says RATE LIMITED | Wait for the retry time; repeated clicks or logins will not bypass the cooldown |
| Kimi says SIGN-IN REQUIRED | Open the Kimi desktop app and sign in, or set `KimiApiKey` / `KIMI_API_KEY`; the dashboard reuses that same membership quota |
| WAITING FOR CLAUDE CODE | StatusLine mode is selected; it needs a terminal session, not desktop activity |
| Numbers are stale | Check the desktop status, connectivity and retry deadline; stale data is not a fresh measurement |
| Panel not detected | Check its identity in Device Manager, USB data cable and serial driver; unknown panels are deliberately rejected |
| Port busy | Close the vendor software or another copy of the dashboard using the port |
| Blank or corrupted screen | Confirm the panel protocol and use Reconnect LCD; matching VID/PID alone is not enough |
| Brightness is disabled | Expected for the original legacy XFZX panel |
| Landscape looks sideways | Physically rotate the panel 90° clockwise, or select Portrait |
| LCD frozen after closing the window | The app exited; restart it and use Hide to tray next time |
| Tray icon is not obvious | Check Windows' hidden-icons/overflow area |
| Settings edit has no effect | Edit the user settings file, not just bundled defaults, and restart after advanced changes |

Do not delete a cooldown or cache just to force extra requests. A corrupt scheduling file intentionally fails closed; close the app and diagnose the file rather than creating a tight retry loop.

## Build from source

Development requires the **.NET 10 SDK**, Windows x64, and Node.js for the status-line and cross-runtime tests. The published desktop app does not require the SDK.

From the repository root in PowerShell:

```powershell
dotnet restore .\LcdPanelApp\LcdPanelApp.csproj
dotnet build .\LcdPanelApp\LcdPanelApp.csproj -c Release
dotnet publish .\LcdPanelApp\LcdPanelApp.csproj -c Release -o .\publish
```

Close the running app before replacing its published executable. The output is a self-contained Windows x64 EXE plus its default settings; it includes the .NET runtime and the embedded icon.

The `.ico` contains sizes from 16 to 256 pixels. Its editable drawing generator is `LcdPanelApp/Assets/Generate-Icon.ps1`; the generated assets are already included. Regenerating them currently requires PowerShell 7.6/.NET 10 on Windows.

### Tests

Run from the repository root so fixtures and the optional helper can be located:

```powershell
node --test .\integration\claude-statusline.test.cjs
$exe = (Resolve-Path '.\publish\AI Usage LCD.exe').Path
$test = Start-Process -FilePath $exe -ArgumentList '--self-test' -WindowStyle Hidden -PassThru -Wait
$test.ExitCode
Get-Content .\artifacts\self-tests.txt
```

The self-tests use synthetic quotas and simulated LCD transports. They do not contact provider usage endpoints, send prompts or transmit to real LCD hardware. They cover protocol framing, device identification, pixel conversion, stale readings, cache/backoff behaviour, layout switching and persistence, icon resources, and Windows title-bar attribute application. UI test renders are generated without desktop capture.

### Live diagnostics

Diagnostics read real account usage. `--lcd` also writes to a real recognised screen, so **exit the running tray app first**.

```powershell
$exe = (Resolve-Path '.\publish\AI Usage LCD.exe').Path
$diagnostic = Start-Process -FilePath $exe -ArgumentList '--diagnose','--lcd' -WindowStyle Hidden -PassThru -Wait
$diagnostic.ExitCode
```

The saved layout is used by default. Add `--portrait` or `--landscape` for a one-run override; this does not save a different preference.

| Layout | Diagnostic files |
| --- | --- |
| Portrait | `artifacts/diagnostics.json`, `artifacts/live-preview.png` |
| Landscape | `artifacts/landscape-diagnostics.json`, `artifacts/landscape-preview.png` |

Exit code `0` means both provider reads succeeded; `2` means at least one provider was unavailable; `1` means a program or diagnostic failure. A cached successful Claude sample can satisfy a diagnostic without a new network request. Inspect its timestamp and status.

A diagnostic sends one frame and exits. It does **not** leave monitoring running. Start normal monitoring afterwards:

```powershell
Start-Process -FilePath $exe -ArgumentList '--tray' -WindowStyle Hidden
```

Inspect `lcd-status.json` to confirm a current process, recent heartbeat, selected orientation and successful writes. Serial delivery proves that bytes were sent, not that the panel's image has been optically inspected.

## Project structure

```text
LcdPanelApp/
  MainForm.cs                 Desktop UI and tray controls
  AppAppearance.cs            Embedded icons and Windows dark title-bar/menu styling
  MonitorService.cs           Settings, polling and LCD worker
  UsageSources.cs             Shared models/parsers and Codex app-server reader
  ClaudeSubscriptionReader.cs Claude quota reader, persisted schedule and backoff
  ClaudeStatusLineReader.cs   Optional local terminal-feed reader
  KimiUsageReader.cs          Kimi membership reader, key discovery, persisted schedule and backoff
  DashboardRenderer.cs       Portrait/landscape three-card artwork and pixel conversion
  LcdProtocol.cs              Device matching and serial protocols
  Program.cs                  App, test and diagnostic entry points
  SelfTests.cs                Built-in synthetic and native integration checks
  Assets/                    Icon source, PNG and multi-resolution ICO
integration/                 Optional Claude terminal helper, installer and tests
reference/                   Historical handovers and starter-code snapshots
KNOWN-GOOD.md                Local validation history and release checkpoints
```

## Limitations and publishing

- The Claude and Kimi subscription endpoints are undocumented; availability and permission to distribute those integrations are not guaranteed.
- Optional status-line mode cannot independently track Claude Desktop or web activity.
- Only the currently selected CLI accounts are monitored; there is no multi-account aggregation.
- Compatibility is restricted to recognised LCD identities. Physical unplug/replug recovery, every Rev A variant, mixed-monitor DPI movement and the next real sign-in after installing the Startup shortcut have not all been verified.
- This is an unsigned portable application, without an installer or automatic updater.
- No project-wide open-source licence has been selected yet. Choose and add an appropriate `LICENSE` before presenting a public repository as licensed for reuse, and review dependency notices and the provenance of reference material.

This project is independent of OpenAI and Anthropic. Product names identify the services being monitored and do not imply endorsement.
