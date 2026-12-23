// SPDX-License-Identifier: GPL-3.0-or-later

// Measures the USB link to the client app: throughput per message size in both directions, and how
// long a small message takes on an idle link and behind large ones. Quit the Mac app first.
// Usage: dotnet run -c Release --project tools/Drawbold.UsbBench [-- <device serial>]

using System.Diagnostics;
using Drawbold.Core.Protocol;
using Drawbold.Core.Session.Sessions;
using Drawbold.Core.Transport;
using Drawbold.Core.Transport.Usb;

const long BytesPerRun = 400_000_000;
int[] sizes = [4096, 16384, 65536, 262144, 1048576];

var wanted = args.FirstOrDefault();
var transport = new AoaTransport(new LibUsbBus(), id => id == wanted, TimeProvider.System);
if (WaitForDevice() is not { } device)
{
    return 1;
}

using var stream = transport.Open(device);
stream.ReadTimeout = 5000;
var messages = new MessageStream(stream);
messages.Write(default(Sync));
messages.Write(new Hello(ProtocolVersion.Current, "bench"));
messages.ReadSync();
if (messages.Read(out _) != MessageType.HelloAck)
{
    Console.Error.WriteLine("The tablet refused the connection; is the app up to date?");
    return 1;
}

Console.WriteLine(FormattableString.Invariant($"{device.Name} at {device.MegabitsPerSecond} Mb/s"));
RoundTrip(); // warm up
Console.WriteLine("Round trip, idle:               " + Collect(1000, RoundTrip));
Console.WriteLine();
Console.WriteLine("Message size   Mac -> tablet   tablet -> Mac   Mac -> tablet round trip behind 1 MB");
foreach (var size in sizes)
{
    var count = (int)(BytesPerRun / size);
    var up = Send(size, count);
    var down = Receive(size, count);
    var behind = Collect(50, () => RoundTripBehind(size, (1 << 20) / size));
    Console.WriteLine(FormattableString.Invariant($"{size / 1024,7} KB   {up,8:0} MB/s   {down,8:0} MB/s   {behind}"));
}

messages.Write(default(Bye));
return 0;

DeviceInfo? WaitForDevice()
{
    for (var i = 0; i < 15; i++)
    {
        var found = transport.FindDevice();
        if (found is { State: DeviceState.Ready })
        {
            return found;
        }

        if (found is { State: DeviceState.NeedsApproval })
        {
            Console.Error.WriteLine($"Pass the serial number to use this device: {found.Id} ({found.Name})");
            return null;
        }

        Thread.Sleep(1000);
    }

    Console.Error.WriteLine("No tablet found.");
    return null;
}

double Send(int size, int count)
{
    var message = BenchMessage(size);
    var start = Stopwatch.GetTimestamp();
    for (var i = 0; i < count; i++)
    {
        stream.Write(message);
    }

    WaitForPong(SendPing()); // answered only after everything before it was read
    return Rate(size, count, start);
}

double Receive(int size, int count)
{
    var start = Stopwatch.GetTimestamp();
    messages.Write(new BenchRequest(size, count));
    for (var received = 0; received < count;)
    {
        received += messages.Read(out _) == MessageType.BenchData ? 1 : 0;
    }

    return Rate(size, count, start);
}

long RoundTrip() => WaitForPong(SendPing());

long RoundTripBehind(int size, int count)
{
    var message = BenchMessage(size);
    var start = Stopwatch.GetTimestamp();
    for (var i = 0; i < count; i++)
    {
        stream.Write(message);
    }

    SendPing();
    WaitForPong(start);
    return Elapsed(start);
}

long SendPing()
{
    var start = Stopwatch.GetTimestamp();
    messages.Write(new Ping(start));
    return start;
}

long WaitForPong(long start)
{
    while (messages.Read(out _) != MessageType.Pong)
    {
    }

    return Elapsed(start);
}

static string Collect(int count, Func<long> measure)
{
    var stats = new LatencyStats();
    for (var i = 0; i < count; i++)
    {
        stats.Add(measure());
    }

    return stats.ToString();
}

static byte[] BenchMessage(int size)
{
    var message = new byte[MessageHeader.Size + size];
    new MessageHeader(MessageType.BenchData, size).Encode(message);
    return message;
}

static double Rate(int size, int count, long start) => (double)size * count / Elapsed(start) * 1000;

static long Elapsed(long start) => Stopwatch.GetElapsedTime(start).Ticks * 100;
