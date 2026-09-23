# Windows App Handover — 3.5" LCD Panel

Craig wants a native Windows 11 app to replace the vendor's TURZX/UsbMonitor
software for driving his 3.5" USB LCD panel — his own app, his own branding,
no dependency on the closed-source vendor tool. This doc gives a fresh agent
everything it needs to start building without rediscovering context from a
long prior session. Read the whole thing before writing code.

## What this project is replacing, and why

The panel currently runs as a Linux systemd service
(`/home/craig/projects/LCD/server_lcd_stats.py`) rendering a live stats
dashboard — system metrics, crypto prices, and business/social stats for
Craig's own services — and streaming it to the panel over a reverse-engineered
serial protocol. That Python implementation is the **working reference
implementation** for this Windows app: same panel, same protocol, proven
correct. Port its behavior, don't redesign from scratch — the layout, refresh
logic, and data sources are already tuned and working.

The vendor's own Windows software (TURZX/UsbMonitor.exe) was investigated as
an alternative and ruled out — it's closed-source, obfuscated, bundled with
its own licensing/DRM system, and (during testing under Wine) crashes on a
privileged CPU instruction from its hardware-sensor polling. A custom app was
the deliberate choice, not a fallback.

## Hardware & protocol — proven, not guesswork

Full protocol reference below is already verified working against the actual
physical panel (a Linux/Python implementation using it has been running this
panel in production).

### Identification

- **Panel**: Turing Smart Screen "Revision A" family, sold under "UsbMonitor"
  branding. 3.5" IPS, 320×480 portrait.
- **USB VID:PID**: `1A86:5722` (QinHeng/WCH USB-serial chip — standard
  CDC/ACM serial port). Windows should pick it up with the built-in/Windows
  Update WCH CH34x driver; if not, that's the driver to grab.
- **USB serial/product string**: `USB35INCHIPSV2` — use this plus the VID:PID
  to positively identify the right COM port, don't hardcode a port number.
  On Windows: enumerate `System.IO.Ports.SerialPort.GetPortNames()` and
  cross-check against WMI (`Win32_PnPEntity`/`Win32_SerialPort`) for
  `VID_1A86&PID_5722` in the `DeviceID`.

### Serial parameters

| Setting | Value |
|---|---|
| Baud rate | `115200` |
| Data bits | 8, no parity, 1 stop bit |
| Flow control | **RTS/CTS required** — `SerialPort.Handshake = Handshake.RequestToSend`. Skipping this is the single most likely cause of "writes succeed but nothing happens." |
| Read timeout | ~1–2s is fine |

### Display

- 320×480, portrait, RGB565 pixel format, **little-endian** byte order.
- (0,0) is top-left.

### Wire protocol ("Rev A")

Reverse-engineered upstream by
[turing-smart-screen-python](https://github.com/mathoudebine/turing-smart-screen-python)
(`library/lcd/lcd_comm_rev_a.py`), confirmed working against this exact
panel.

**Command byte packing** — every positional command is 6 bytes: a start
point `(x,y)`, an *inclusive* end point `(ex,ey)`, and a command byte, packed
as:

```
byte[0] = (x >> 2) & 0xFF
byte[1] = (((x & 3) << 6) + (y >> 4)) & 0xFF
byte[2] = (((y & 15) << 4) + (ex >> 6)) & 0xFF
byte[3] = (((ex & 63) << 2) + (ey >> 8)) & 0xFF
byte[4] = ey & 0xFF
byte[5] = cmd
```

For commands that don't need coordinates, pass `x=y=ex=ey=0`.

**Command bytes:**

| Name | Value | Notes |
|---|---|---|
| `HELLO` | 69 | Write 6 raw bytes of `0x45` (not the packed format). Read up to 6 bytes back. `0x01×6` response = this panel, 320×480. No response = official Turing panel, still 320×480/same protocol. |
| `RESET` | 101 | Resets display, COM port may re-enumerate. |
| `CLEAR` | 102 | Clears to white. Quirk: set orientation to PORTRAIT immediately before calling. |
| `SCREEN_OFF` / `SCREEN_ON` | 108 / 109 | |
| `SET_BRIGHTNESS` | 110 | See below. |
| `SET_ORIENTATION` | 121 | See below. |
| `DISPLAY_BITMAP` | 197 | See below. |

**Set orientation** — 16-byte packet: the 6-byte packed command (all-zero
coords, cmd=121), then:
```
byte[6]    = orientation_code + 100   // PORTRAIT=0
byte[7:9]  = width  (big-endian uint16)  // 320
byte[9:11] = height (big-endian uint16)  // 480
```
Send once during init.

**Set brightness** — 6-byte packed command, `cmd=110`, `x=level_absolute`,
rest zero. **Scale is inverted**: `0`=brightest, `255`=darkest.
```
level_absolute = 255 - round((percent / 100) * 255)
```
**The panel powers on dim by default** — you MUST send a brightness command
during init or the screen looks blank/very dull despite correctly receiving
frames (this cost real debugging time in the reference implementation).
Known-good value on this hardware: **65%**.

**Display a bitmap:**
1. Send the 6-byte packed command: `cmd=197`, `(x,y)`=top-left,
   `(ex,ey)`=inclusive bottom-right = `(x+w-1, y+h-1)`.
2. Stream RGB565LE pixel data, row-major, no header/padding.
3. Chunk writes at `width_px * 8` bytes (2560 bytes for this panel), flush
   after each chunk. Not strictly required by the protocol but matches the
   proven-working reference and avoids serial buffer issues.

Can be sent for the full 320×480 frame or just a small rectangular region
(e.g. one stat's value box) — **the panel supports true partial updates**,
which the reference implementation uses constantly to avoid re-sending the
whole frame every tick. (This is different from the 9" panel in the sibling
`lcd_therma` project, which has no partial-update capability at all — don't
port assumptions from that project if you ever look at it.)

**Init sequence:**
```
1. Open serial port (115200 8N1, RTS/CTS on)
2. Send HELLO, read response (optional confirmation)
3. Send SET_ORIENTATION (portrait, 320x480)
4. Send SET_BRIGHTNESS (65%)
5. Send DISPLAY_BITMAP for the full frame (initial paint)
6. Thereafter: DISPLAY_BITMAP for just the changed regions as values update
```

**Disconnect/reconnect**: on a write/read failure (`IOException`), close and
re-open the port, then re-run the full init sequence from scratch — mirrors
the Linux service (which exits on serial disconnect and lets systemd restart
+ re-resolve the port).

### An older, unrelated panel (ignore unless specifically asked)

A different, no-name QinHeng-chip panel (no product string) was originally
used with this project before being swapped for the current one. It uses a
completely different, incompatible protocol (big-endian RGB565, no RTS/CTS,
different handshake bytes). Full details are in
`/home/craig/projects/LCD/README.md` under "Panel / Protocol" if it's ever
needed, but the current physical hardware is the Rev A panel above — don't
build against the old protocol unless Craig explicitly says he's swapped
panels again.

## What the dashboard needs to show

Port this layout and behavior from `server_lcd_stats.py` (read that file
directly for exact pixel coordinates, fonts, thresholds — the values below
are the *content*, not the pixel-perfect spec):

- **System**: CPU %, memory %, swap %, disk %, temperature, LAN throughput
  (rx/tx Mbps), WAN throughput (rx/tx Mbps)
- **Crypto**: BTC price (GBP), ETH price (GBP) — from CoinGecko's public API,
  refreshed every 10 minutes
- **BeatMyLanding** (Craig's own flight-sim-adjacent service, local API at
  `http://localhost:4001`): online agents / sim-connected count, new users
  today, landings today, total users, latest departure-or-landing event
  (pilot name, airport ICAO, status)
- **Discord**: online/total member count for a specific guild, via Discord's
  API with a bot token
- **YouTube**: subscriber count via YouTube Data API
- **TikTok**: follower counts for two accounts, via profile-page scraping
  (no official API used)

**Change-detection**: each row only redraws (partial update, see protocol
above) when its value actually changed AND clears a "changed enough" bar for
noisy metrics (e.g. CPU must move ≥1%, temp ≥1.0°C, network ≥0.3 Mbps) —
this avoids needless serial writes on every 0.5s tick. Reference the
`changed_enough()` function in `server_lcd_stats.py` for exact thresholds.

**Credentials/external dependencies** (Linux paths shown — the Windows app
will need its own equivalent config, these aren't portable paths, just so you
know what's being read):
- YouTube API key + channel ID — currently in `LCD/.env`
- TikTok usernames — currently in `LCD/.env`
- Discord bot token — currently read from a sibling project's `.env`
  (`hanger-bot`), Linux-specific location, won't apply on Windows — ask
  Craig for a Windows-appropriate way to supply this (env var, config file,
  whatever he prefers)
- BeatMyLanding admin secret — same situation, currently read from another
  sibling project's `.env` (`beatmylanding`)
- If any of these are unavailable, the reference implementation keeps running
  and just shows `--`/stale values for that row rather than crashing — match
  that fallback behavior.

## Suggested approach

- `System.IO.Ports.SerialPort` for the transport, `Handshake.RequestToSend`.
- A graphics library (`System.Drawing` or `SkiaSharp`) to render the frame,
  converted to RGB565LE, with partial-region redraws driving the actual
  serial writes.
- Background timers/tasks per data source, matching the reference
  implementation's independent refresh intervals per row (don't poll
  everything on one tick — YouTube/TikTok are hourly, Discord/BML are more
  frequent, BTC/ETH is 10 minutes, system stats are ~0.5s).

## Background context worth knowing

- The panel was swapped from an older no-name panel to this Turing/UsbMonitor
  one on 2026-08-25 — required discovering an entirely different protocol at
  the time (see the README section mentioned above).
- A separate, paused side-quest exists to dump this panel's CH552T firmware
  (to inspect/possibly remove vendor boot-splash branding) — see
  `LCD/FIRMWARE_DUMP_PLAN.md`. Unrelated to this Windows app project, just
  flagging so it isn't confused as a blocker or prerequisite — it isn't.
- A sibling project, `lcd_therma`, does the equivalent job for a *different*,
  newer 9" panel with a completely different (USB-bulk, JPEG-frame,
  no-partial-update) protocol. Don't cross-reference its protocol details
  for this one — different hardware family entirely, mentioned only so you
  don't accidentally mix the two up if you see both projects.