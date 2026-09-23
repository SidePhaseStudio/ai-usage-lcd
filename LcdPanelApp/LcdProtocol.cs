using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;

namespace LcdPanelApp;

public enum PanelProtocol { Legacy, RevA }
public sealed record LcdDevice(string PortName, PanelProtocol Protocol);

public interface ILcdTransport : IDisposable
{
    void Write(byte[] bytes);
    int Read(byte[] bytes);
    void Flush();
}

internal sealed class SerialTransport : ILcdTransport
{
    private readonly SerialPort port;
    public SerialTransport(string name, PanelProtocol protocol)
    {
        port = new(name, 115200, Parity.None, 8, StopBits.One)
        {
            Handshake = FlowControl(protocol),
            ReadTimeout = 2000, WriteTimeout = 5000, DtrEnable = true
        };
        try { port.Open(); Thread.Sleep(1000); port.DiscardInBuffer(); }
        catch { port.Dispose(); throw; }
    }
    public void Write(byte[] bytes) => port.Write(bytes, 0, bytes.Length);
    public int Read(byte[] bytes) => port.Read(bytes, 0, bytes.Length);
    public void Flush() => port.BaseStream.Flush();
    public void Dispose() => port.Dispose();
    internal static Handshake FlowControl(PanelProtocol protocol) => protocol == PanelProtocol.Legacy ? Handshake.None : Handshake.RequestToSend;
}

// Owned by a single background worker. A failed packet invalidates the entire connection.
public sealed class LcdProtocol : IDisposable
{
    public const int Width = 320, Height = 480;
    private ILcdTransport? transport;
    public string HelloStatus { get; private set; } = "Not connected";
    public bool IsConnected => transport != null;
    public string? PortName { get; private set; }
    public PanelProtocol Protocol { get; private set; }
    public bool SupportsBrightness => IsConnected && Protocol == PanelProtocol.RevA;
    private bool initialFrame;

    internal static PanelProtocol? Identify(string pnpId, string name)
    {
        if (!pnpId.Contains("VID_1A86&PID_5722", StringComparison.OrdinalIgnoreCase)) return null;
        bool legacy = pnpId.EndsWith(@"\2017-2-25", StringComparison.OrdinalIgnoreCase) || name.Contains("XFZX", StringComparison.OrdinalIgnoreCase);
        bool revA = pnpId.EndsWith(@"\USB35INCHIPSV2", StringComparison.OrdinalIgnoreCase) || name.Contains("UsbMonitor", StringComparison.OrdinalIgnoreCase) || name.Contains("Turing", StringComparison.OrdinalIgnoreCase);
        // Shared VID/PID alone is NOT enough. Contradictory identities also fail closed.
        if (legacy == revA) return null;
        return legacy ? PanelProtocol.Legacy : PanelProtocol.RevA;
    }

    public static LcdDevice? FindDevice(string? requestedPort = null)
    {
        var matches = new List<LcdDevice>();
        using var query = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPClass = 'Ports'");
        using var devices = query.Get();
        foreach (ManagementObject device in devices)
        {
            using (device)
            {
                string id = device["PNPDeviceID"]?.ToString() ?? "";
                string name = device["Name"]?.ToString() ?? "";
                PanelProtocol? protocol = Identify(id, name);
                if (protocol == null) continue;
                var match = Regex.Match(name, @"\((COM\d+)\)$", RegexOptions.IgnoreCase);
                if (match.Success)
                    matches.Add(new(match.Groups[1].Value, protocol.Value));
            }
        }
        return SelectDevice(matches, requestedPort);
    }

    internal static LcdDevice? SelectDevice(IEnumerable<LcdDevice> devices, string? requestedPort)
    {
        var matches = devices.Where(d => string.IsNullOrWhiteSpace(requestedPort) || d.PortName.Equals(requestedPort, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
        if (matches.Length == 1) return matches[0];
        if (matches.Length > 1) throw new IOException("Multiple identified LCDs; choose a COM port in settings.");
        return null;
    }

    public void Connect(string? port, int brightness)
    {
        Disconnect();
        var device = FindDevice(port);
        if (device == null) throw new IOException("No identified LCD found. Expected XFZX / 2017-2-25 or UsbMonitor / USB35INCHIPSV2.");
        PortName = device.PortName;
        Initialize(new SerialTransport(device.PortName, device.Protocol), brightness, device.Protocol);
    }

    internal void Initialize(ILcdTransport connection, int brightness, PanelProtocol protocol = PanelProtocol.RevA)
    {
        Disconnect();
        transport = connection;
        Protocol = protocol;
        initialFrame = true;
        try
        {
            if (protocol == PanelProtocol.Legacy)
            {
                Write([0xCA, 0x48, 0x45, 0x4C, 0x4C, 0x4F, 0, 0, 0, 0xCA]);
                transport.Flush();
                int received = ReadReply(10).Length;
                // The reference reads/discards the reply; its content is not a documented ACK.
                HelloStatus = $"Legacy XFZX · RGB565 BE · HELLO read {received}/10 bytes";
                Thread.Sleep(50);
                Write([0xCE, 0xC8, 0, 0, 0, 0, 0, 0, 0, 0xCE]);
                transport.Flush();
                Thread.Sleep(50);
                Write([0xCB, 0, 0, 0, 0, 0, 0, 0, 0, 0xCB]);
                transport.Flush();
                Thread.Sleep(50);
                return;
            }
            Write([69, 69, 69, 69, 69, 69]);
            var reply = ReadReply(6);
            if (reply.Length != 0 && (reply.Length != 6 || reply.Any(b => b != 1)))
                throw new IOException("Unexpected LCD handshake; refusing to send pixels to an unknown panel.");
            HelloStatus = reply.Length == 6 ? "Rev A acknowledged (01 x 6)" : "No HELLO reply (identified Rev A)";
            byte[] orientation = new byte[16];
            PackCommand(0, 0, 0, 0, 121).CopyTo(orientation, 0);
            orientation[6] = 100;
            orientation[7] = 1; orientation[8] = 64;
            orientation[9] = 1; orientation[10] = 224;
            Write(orientation);
            Write(PackCommand(0, 0, 0, 0, 109));
            SetBrightness(brightness);
        }
        catch { Disconnect(); throw; }
    }

    // Public percentage is conventional: 100% is brightest. The wire value is inverted.
    public void SetBrightness(int percent)
    {
        if (Protocol == PanelProtocol.Legacy) return; // No confirmed legacy brightness command.
        Write(PackCommand(255 - (int)Math.Round(Math.Clamp(percent, 0, 100) * 2.55), 0, 0, 0, 110));
    }

    // Caller always supplies canonical RGB565LE; the legacy wire path swaps byte order.
    public void DisplayBitmap(int x, int y, int width, int height, byte[] pixels)
    {
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || width > Width || height > Height || x > Width - width || y > Height - height)
            throw new ArgumentOutOfRangeException(nameof(width), "Rectangle must fit the 320 x 480 panel.");
        if (pixels.Length != width * height * 2) throw new ArgumentException("RGB565 byte count does not match rectangle.");
        try
        {
            if (Protocol == PanelProtocol.Legacy)
            {
                Write(MakeLegacyWindow(x, y, width, height));
                transport!.Flush();
                if (initialFrame) Thread.Sleep(50);
                byte[] bigEndian = new byte[pixels.Length];
                for (int i = 0; i < pixels.Length; i += 2)
                {
                    bigEndian[i] = pixels[i + 1]; bigEndian[i + 1] = pixels[i];
                }
                // Match send_full_legacy/send_region_legacy: one contiguous pixel write.
                Write(bigEndian);
                transport!.Flush();
                initialFrame = false;
                return;
            }
            Write(PackCommand(x, y, x + width - 1, y + height - 1, 197));
            for (int offset = 0; offset < pixels.Length; offset += width * 8)
            {
                Write(pixels.AsSpan(offset, Math.Min(width * 8, pixels.Length - offset)).ToArray());
                transport!.Flush();
            }
        }
        catch { Disconnect(); throw; }
    }

    public static byte[] ConvertToRgb565Le(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length != checked(width * height * 4)) throw new ArgumentException("Invalid BGRA buffer.");
        byte[] output = new byte[width * height * 2];
        for (int i = 0; i < width * height; i++)
        {
            int s = i * 4;
            ushort rgb = (ushort)(((bgra[s + 2] & 0xF8) << 8) | ((bgra[s + 1] & 0xFC) << 3) | (bgra[s] >> 3));
            output[i * 2] = (byte)rgb; output[i * 2 + 1] = (byte)(rgb >> 8);
        }
        return output;
    }

    internal static byte[] PackCommand(int x, int y, int ex, int ey, byte cmd) =>
    [ (byte)(x >> 2), (byte)(((x & 3) << 6) + (y >> 4)), (byte)(((y & 15) << 4) + (ex >> 6)), (byte)(((ex & 63) << 2) + (ey >> 8)), (byte)ey, cmd ];

    internal static byte[] MakeLegacyWindow(int x, int y, int width, int height)
    {
        int x1 = x + width - 1, y1 = y + height - 1;
        return [0xCC, (byte)(x >> 8), (byte)x, (byte)(y >> 8), (byte)y, (byte)(x1 >> 8), (byte)x1, (byte)(y1 >> 8), (byte)y1, 0xCC];
    }

    private byte[] ReadReply(int length)
    {
        var reply = new List<byte>();
        try
        {
            while (reply.Count < length)
            {
                byte[] buffer = new byte[length - reply.Count];
                int count = transport!.Read(buffer);
                if (count <= 0) break;
                reply.AddRange(buffer.Take(count));
            }
        }
        catch (TimeoutException) { }
        return reply.ToArray();
    }

    private void Write(byte[] bytes)
    {
        if (transport == null) throw new IOException("LCD disconnected.");
        try { transport.Write(bytes); }
        catch { Disconnect(); throw; }
    }
    public void Disconnect()
    {
        var old = transport; transport = null;
        try { old?.Dispose(); } catch { }
    }
    public void Dispose() => Disconnect();
}
