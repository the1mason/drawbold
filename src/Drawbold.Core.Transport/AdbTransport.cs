// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Drawbold.Core.Transport;

/// <summary>Reaches the client through the adb server (D8). Needs USB debugging on the tablet.</summary>
/// <remarks>Speaks the adb server's protocol directly, so nothing is spawned while waiting for a tablet.</remarks>
public sealed class AdbTransport : ITransport
{
    public const int DefaultPort = 5037;

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);

    private readonly int _port;
    private readonly Func<bool> _startServer;

    public AdbTransport()
        : this(DefaultPort, StartServer)
    {
    }

    internal AdbTransport(int port, Func<bool> startServer) => (_port, _startServer) = (port, startServer);

    public DeviceInfo? FindDevice()
    {
        using var server = Connect();
        Request(server, "host:devices");
        var devices = ReadText(server)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length == 2)
            .Select(parts => new DeviceInfo(parts[0], Problem(parts[1])))
            .ToList();
        return devices.Find(device => device.Problem is null) ?? devices.FirstOrDefault();
    }

    public Stream OpenInput(DeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var stream = Connect();
        try
        {
            Request(stream, "host:transport:" + device.Id);
            Request(stream, "localabstract:drawbold.input");
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static string? Problem(string state) => state switch
    {
        "device" => null,
        "unauthorized" => "Allow USB debugging on the tablet",
        _ => $"The tablet is not ready ({state})",
    };

    private NetworkStream Connect()
    {
        try
        {
            return ConnectOnce();
        }
        catch (SocketException)
        {
            if (!_startServer())
            {
                throw new IOException("adb was not found; install android-platform-tools");
            }
        }

        try
        {
            return ConnectOnce();
        }
        catch (SocketException e)
        {
            throw new IOException("The adb server does not start", e);
        }
    }

    private NetworkStream ConnectOnce()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            socket.Connect(IPAddress.Loopback, _port);
            return new NetworkStream(socket, ownsSocket: true) { ReadTimeout = 5000, WriteTimeout = 5000 };
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static void Request(NetworkStream server, string service)
    {
        server.Write(Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetByteCount(service).ToString("x4", CultureInfo.InvariantCulture) + service));
        Span<byte> status = stackalloc byte[4];
        server.ReadExactly(status);
        if (!status.SequenceEqual("OKAY"u8))
        {
            throw new IOException(status.SequenceEqual("FAIL"u8) ? ReadText(server) : "Unexpected answer from adb");
        }
    }

    private static string ReadText(NetworkStream server)
    {
        Span<byte> digits = stackalloc byte[4];
        server.ReadExactly(digits);
        if (!int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
        {
            throw new IOException("Unexpected answer from adb");
        }

        var text = new byte[length];
        server.ReadExactly(text);
        return Encoding.UTF8.GetString(text);
    }

    private static bool StartServer()
    {
        // An app started from Finder does not get the shell's PATH, so look in the usual places too.
        string[] candidates =
        [
            "adb",
            "/opt/homebrew/bin/adb",
            "/usr/local/bin/adb",
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Android/sdk/platform-tools/adb"),
        ];
        foreach (var candidate in candidates)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(candidate, "start-server") { UseShellExecute = false });
                return process is not null && process.WaitForExit(StartTimeout) && process.ExitCode == 0;
            }
            catch (Win32Exception)
            {
                // Not there; try the next one.
            }
        }

        return false;
    }
}
