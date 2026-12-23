// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Drawbold.Core.Transport.Tests;

/// <summary>Runs the transport against a scripted adb server.</summary>
public sealed class AdbTransportTests : IDisposable
{
    private readonly TcpListener _server = new(IPAddress.Loopback, 0);
    private readonly AdbTransport _transport;

    public AdbTransportTests()
    {
        _server.Start();
        _transport = new AdbTransport(((IPEndPoint)_server.LocalEndpoint).Port, () => false);
    }

    public void Dispose() => _server.Dispose();

    [Theory]
    [InlineData("0000", null, null)]
    [InlineData("0011R52\tunauthorized\n", "R52", "Allow USB debugging on the tablet")]
    [InlineData("001dBAD\toffline\nGOOD12345\tdevice\n", "GOOD12345", null)]
    public async Task Finds_the_usable_device(string answer, string? id, string? problem)
    {
        var server = Serve(("host:devices", "OKAY" + answer));

        var device = _transport.FindDevice();

        await server;
        Assert.Equal(id, device?.Id);
        Assert.Equal(problem, device?.Problem);
    }

    [Fact]
    public async Task Opens_the_input_socket()
    {
        var server = Serve(("host:transport:R52", "OKAY"), ("localabstract:drawbold.input", "OKAYhi"));

        using var stream = _transport.OpenInput(new DeviceInfo("R52"));
        var data = new byte[2];
        stream.ReadExactly(data);

        await server;
        Assert.Equal("hi"u8, data);
    }

    [Fact]
    public async Task Reports_that_the_app_is_not_listening()
    {
        var server = Serve(("host:transport:R52", "OKAY"), ("localabstract:drawbold.input", "FAIL0006closed"));

        var error = Assert.Throws<IOException>(() => _transport.OpenInput(new DeviceInfo("R52")));

        await server;
        Assert.Equal("closed", error.Message);
    }

    [Fact]
    public void Reports_a_missing_adb()
    {
        _server.Stop();

        Assert.Throws<IOException>(() => _transport.FindDevice());
    }

    private Task Serve(params (string Request, string Answer)[] script) => Task.Run(() =>
    {
        using var stream = new NetworkStream(_server.AcceptSocket(), ownsSocket: true);
        foreach (var (request, answer) in script)
        {
            var expected = $"{request.Length:x4}{request}";
            var received = new byte[expected.Length];
            stream.ReadExactly(received);
            Assert.Equal(expected, Encoding.UTF8.GetString(received));
            stream.Write(Encoding.UTF8.GetBytes(answer));
        }
    });
}
