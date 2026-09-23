# Windows App Handover — Original 3.5" LCD Panel (Legacy Protocol)

This is the **original** panel used with this project, before it was swapped
on 2026-08-25 for a Turing/UsbMonitor "Rev A" panel (that one has its own
separate handover doc: `WINDOWS_APP_HANDOVER.md` in this same directory —
**do not mix the two protocols up**, they are completely different and
incompatible). This doc covers the older panel specifically.

## Status: fully proven, and now fully identified

The wire protocol below is proven — it's exactly what ran this exact panel in
production for a long time (see `send_full_legacy` / `send_region_legacy` /
`make_set_window` in `/home/craig/projects/LCD/server_lcd_stats.py`, still in
the code today).

Device identification (confirmed live via `lsusb -v` with the panel actually
connected — not inferred, not guessed):

| Field | Value |
|---|---|
| idVendor | `0x1A86` (QinHeng Electronics) |
| idProduct | `0x5722` |
| iManufacturer | `江苏沁恒` ("Jiangsu Qinheng" — the chip maker's own name, not a real product brand) |
| iProduct | `XFZX` |
| iSerial | `2017-2-25` |
| bDeviceClass | `2` (Communications / CDC ACM) — standard USB serial, Windows' built-in USB CDC ACM driver should claim it without anything extra |
| bcdDevice | `1.00` |

**Important**: this panel's VID:PID (`1A86:5722`) is **identical** to the
Turing/UsbMonitor panel documented in the other handover doc — QinHeng/WCH
reused the same PID across completely different panel firmware/products.
**VID:PID alone cannot distinguish the two panels.** If both might ever be
connected to the same Windows machine, or you want to be sure you're talking
to the right one, match on the **product string** instead:
- This panel (legacy protocol): iProduct = `XFZX`, iSerial = `2017-2-25`
- The Turing panel (Rev A protocol, see the other handover doc): iProduct =
  `UsbMonitor`, iManufacturer = `Turing`, iSerial = `USB35INCHIPSV2`

On Windows, check `Win32_PnPEntity`/`Win32_SerialPort` for the friendly
name/description string containing `XFZX` (or lack of "Turing"/"UsbMonitor")
rather than assuming PID `5722` is unambiguous — it isn't.

The original Linux implementation, for reference, never needed any of this —
it just tries `/dev/ttyACM0`, then falls back to whatever
`/dev/ttyACM*`/`/dev/ttyUSB*` exists (see `resolve_serial_port()` in
`server_lcd_stats.py`), with no VID/PID or product-string matching at all.
That works fine when only one panel is ever connected at a time; worth doing
better on Windows now that we know PID alone is ambiguous between the two
panels this project has used.

## Wire protocol ("legacy") — fully confirmed from working code

- **Byte order**: RGB565, **big-endian** (opposite of the Turing/Rev A panel
  — do not reuse that panel's little-endian pixel conversion).
- **No RTS/CTS flow control** (the Rev A panel needs it, this one doesn't —
  in .NET terms, leave `SerialPort.Handshake = Handshake.None`).
- **Baud rate**: `115200`, 8 data bits, no parity, 1 stop bit — same as the
  other panel.
- **Resolution**: 320×480 portrait (same physical size class as the Turing
  panel, just older/generic hardware).

### Handshake/init frames

Three fixed 10-byte frames, each bookended by a repeated magic byte:

```
HELLO = CA 48 45 4C 4C 4F 00 00 00 CA   // "HELLO" spelled out in the middle bytes
INIT1 = CE C8 00 00 00 00 00 00 00 CE
INIT2 = CB 00 00 00 00 00 00 00 00 CB
```

### Set-window command

10 bytes: `0xCC`, then **big-endian** `x`, `y`, `x1`, `y1` (where `x1/y1` are
*inclusive* end coordinates — `x + w - 1` / `y + h - 1`), then `0xCC` again:

```python
def make_set_window(x, y, w, h):
    x1 = x + w - 1
    y1 = y + h - 1
    return bytes([
        0xCC,
        (x >> 8) & 0xFF, x & 0xFF,
        (y >> 8) & 0xFF, y & 0xFF,
        (x1 >> 8) & 0xFF, x1 & 0xFF,
        (y1 >> 8) & 0xFF, y1 & 0xFF,
        0xCC
    ])
```

### Send sequence (full frame)

```
1. Open serial port (115200 8N1, no flow control)
2. Write HELLO, read/discard 10 bytes back
3. Write INIT1
4. Write INIT2
5. Write make_set_window(0, 0, 320, 480)
6. Write the full-frame RGB565 big-endian pixel bytes (row-major, no padding)
```

A short pause (~50ms) between each of steps 2-5 was used in the working
implementation — not confirmed as strictly required by the protocol, but
matches what's actually running, so keep it unless you have reason to test
otherwise.

### Partial/region updates

Same pattern as the full frame, but targeted at a sub-rectangle:
```
1. Write make_set_window(x, y, w, h) for just the changed region
2. Write that region's RGB565 big-endian pixel bytes
```
No HELLO/INIT re-send needed for a region update once the panel is
initialized — those are one-time init frames, not sent per-update. This
panel supports true partial updates, same as the Turing/Rev A one — the
region approach is what keeps serial traffic low on frequent stat changes.

### Things NOT confirmed for this panel (unlike the Rev A one)

The Turing panel's handover doc could state a proven brightness command,
inverted brightness scale, and orientation-setting command because that
panel's Rev A protocol has explicit `SET_BRIGHTNESS`/`SET_ORIENTATION`
commands that were tested. **This legacy protocol has no equivalent commands
implemented in the working reference code** — `server_lcd_stats.py`'s legacy
path never calls anything like that. Either this panel doesn't support
brightness/orientation control over serial at all, or it does and nobody
implemented/needed it. Don't assume either way — if brightness control turns
out to matter for the Windows app, that's new reverse-engineering work, not
something to port from existing proven code.

## Dashboard content

Same as the Turing panel's handover doc — this is the *same dashboard*, just
on different (now-original-again) hardware: system stats (CPU/mem/swap/disk/
temp/LAN/WAN), BTC/ETH prices, BeatMyLanding stats, Discord, YouTube, TikTok.
See `WINDOWS_APP_HANDOVER.md` in this same directory for the full content
breakdown, refresh cadences, and credential locations — no need to duplicate
it here, it's identical regardless of which panel is displaying it.

## Practical notes

- `System.IO.Ports.SerialPort`, `Handshake = Handshake.None`,
  `BaudRate = 115200`.
- Auto-detect the port via VID:PID once captured (see the gap noted above) —
  don't hardcode a COM port number.
- Disconnect/reconnect handling: same pattern as the other panel — on a
  write/read failure, close and re-open, re-run the full init sequence
  (HELLO/INIT1/INIT2/set-window/full-frame) from scratch.
- To switch the existing Linux service back to this panel for
  side-by-side testing/reference while building the Windows app: in
  `/home/craig/projects/LCD/.env`, set `LCD_PROTOCOL=legacy` and `LCD_PORT`
  to this panel's actual by-id path (capture that fresh per the identification
  step above — the old commented-out path in `.env` may be stale if the by-id
  string changes between USB ports/reboots).