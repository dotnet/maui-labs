using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace Microsoft.Maui.Cli.DevFlow.Apple;

/// <summary>
/// Minimal usbmuxd client: opens a TCP stream from the Mac to a port on a USB-connected iOS device.
/// The connection lands on the device's loopback interface, so a loopback-only listener there is reachable.
/// usbmuxd only supports Mac-to-device connections.
/// </summary>
internal static class UsbMux
{
    internal const string SocketPath = "/var/run/usbmuxd";
    static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);

    public static bool IsAvailable => File.Exists(SocketPath);

    /// <summary>Returns the usbmux device ID for a USB-connected device, or null when it is not attached over USB.</summary>
    public static async Task<long?> FindUsbDeviceIdAsync(string udid, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HandshakeTimeout);
        using var socket = await OpenAsync(timeout.Token).ConfigureAwait(false);
        var response = await SendAsync(socket, Request("ListDevices"), timeout.Token).ConfigureAwait(false);
        return FindUsbDeviceId(response, udid);
    }

    public static async Task<Stream> ConnectAsync(string udid, int port, CancellationToken cancellationToken)
    {
        var deviceId = await FindUsbDeviceIdAsync(udid, cancellationToken).ConfigureAwait(false)
            ?? throw new IOException($"iOS device {udid} is not connected over USB.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HandshakeTimeout);
        var socket = await OpenAsync(timeout.Token).ConfigureAwait(false);
        try
        {
            // usbmuxd expects the port in network byte order.
            var request = Request("Connect",
                $"<key>DeviceID</key><integer>{deviceId}</integer><key>PortNumber</key><integer>{BinaryPrimitives.ReverseEndianness(checked((ushort)port))}</integer>");
            var response = await SendAsync(socket, request, timeout.Token).ConfigureAwait(false);
            var result = response.Element("dict") is { } dict ? Value(dict, "Number") : null;
            if (result != "0")
                throw new IOException($"usbmuxd could not connect to port {port} on {udid} (result {result ?? "unknown"}).");

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static long? FindUsbDeviceId(XElement plist, string udid)
    {
        var devices = plist.Element("dict") is { } root ? ValueElement(root, "DeviceList") : null;
        foreach (var device in devices?.Elements("dict") ?? [])
        {
            var properties = ValueElement(device, "Properties");
            if (properties is null ||
                Value(properties, "ConnectionType") != "USB" ||
                !string.Equals(Value(properties, "SerialNumber"), udid, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (long.TryParse(Value(device, "DeviceID"), out var id))
                return id;
        }

        return null;
    }

    static string Request(string messageType, string extra = "") =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict>" +
        $"<key>MessageType</key><string>{messageType}</string>" +
        "<key>ClientVersionString</key><string>maui-devflow</string><key>ProgName</key><string>maui</string>" +
        extra + "</dict></plist>";

    static async Task<Socket> OpenAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // Each message is a 16-byte little-endian header (length, version 1, type 8 = plist, tag) and an XML plist.
    static async Task<XElement> SendAsync(Socket socket, string plist, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(plist);
        var message = new byte[16 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(message, message.Length);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(8), 8);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(12), 1);
        body.CopyTo(message, 16);
        await socket.SendAsync(message, cancellationToken).ConfigureAwait(false);

        var header = new byte[16];
        await ReceiveExactlyAsync(socket, header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 16 || length > 1024 * 1024)
            throw new IOException($"Invalid usbmuxd response length {length}.");

        var response = new byte[length - 16];
        await ReceiveExactlyAsync(socket, response, cancellationToken).ConfigureAwait(false);
        return XElement.Parse(Encoding.UTF8.GetString(response));
    }

    static async Task ReceiveExactlyAsync(Socket socket, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        while (buffer.Length > 0)
        {
            var read = await socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                throw new IOException("usbmuxd closed the connection.");
            buffer = buffer[read..];
        }
    }

    static XElement? ValueElement(XElement dict, string key) =>
        dict.Elements("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault();

    static string? Value(XElement dict, string key) => ValueElement(dict, key)?.Value;
}
