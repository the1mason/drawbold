// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using static Drawbold.Core.Transport.Usb.LibUsb;

namespace Drawbold.Core.Transport.Usb;

/// <summary>The bulk pipes of an accessory as a stream. One thread may read while others write.</summary>
/// <remarks>
/// Reads are always queued ahead in the kernel. They are cancelled only on closing, never by a
/// timeout, because cancelling can lose data that is already on its way.
/// </remarks>
internal sealed unsafe class UsbStream : Stream
{
    // Android's accessory driver sends at most 16 KB at a time.
    private const int TransferSize = 16384;
    private const int TransferCount = 8;
    private const int SmallestPacket = 512; // USB 2.0; USB 3 uses 1024
    private const byte BulkTransfer = 2;

    private const int StatusCompleted = 0;

    private readonly nint _handle;
    private readonly byte _output;
    private readonly GCHandle _self;
    private readonly Transfer*[] _transfers = new Transfer*[TransferCount];
    private readonly BlockingCollection<nint> _completed = [];
    private readonly CountdownEvent _pending = new(1);
    private readonly Lock _submitLock = new();
    private readonly Lock _readLock = new();
    private readonly Lock _writeLock = new();

    private Transfer* _current;
    private int _position;
    private volatile bool _closing;
    private int _disposed;

    /// <summary>Takes over the handle, whose interface 0 is claimed.</summary>
    public UsbStream(nint handle, byte input, byte output)
    {
        (_handle, _output) = (handle, output);
        _self = GCHandle.Alloc(this);
        try
        {
            StartReading(input);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override bool CanTimeout => true;

    public override int ReadTimeout { get; set; } = Timeout.Infinite;

    public override int WriteTimeout { get; set; } = 3000;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        lock (_readLock)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            while (_current == null || _position == _current->ActualLength)
            {
                if (_current != null)
                {
                    var finished = _current;
                    _current = null;
                    Submit(finished);
                }

                _position = 0;
                _current = Next();
            }

            var count = Math.Min(buffer.Length, _current->ActualLength - _position);
            new ReadOnlySpan<byte>(_current->Buffer + _position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        lock (_writeLock)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            fixed (byte* data = buffer)
            {
                // After a failure part of the data may have been sent, so the session cannot go on.
                Check(
                    libusb_bulk_transfer(_handle, _output, data, buffer.Length, out var sent, (uint)WriteTimeout),
                    "Cannot send to the tablet");
                if (sent != buffer.Length)
                {
                    throw new IOException("Cannot send to the tablet");
                }

                // A read on the tablet ends with 16 KB or with a packet that is not full. If this
                // write gave it neither, end it, or the data stays there until the next write.
                if (buffer.Length % TransferSize != 0 && buffer.Length % SmallestPacket == 0)
                {
                    Check(
                        libusb_bulk_transfer(_handle, _output, data, 0, out _, (uint)WriteTimeout),
                        "Cannot send to the tablet");
                }
            }
        }
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_submitLock)
        {
            _closing = true;
            foreach (var transfer in _transfers)
            {
                if (transfer != null)
                {
                    _ = libusb_cancel_transfer(transfer); // fails harmlessly for those not in flight
                }
            }
        }

        _completed.CompleteAdding(); // wakes a waiting reader

        // libusb owns the cancelled transfers until their callbacks have run.
        _pending.Signal();
        var released = _pending.Wait(TimeSpan.FromSeconds(5));
        lock (_readLock)
        {
            lock (_writeLock)
            {
                _ = libusb_release_interface(_handle, 0);
                if (released)
                {
                    // Otherwise leak them: freeing memory that libusb still uses would crash.
                    libusb_close(_handle);
                    FreeTransfers();
                }
            }
        }

        base.Dispose(disposing);
    }

    private void StartReading(byte input)
    {
        for (var i = 0; i < TransferCount; i++)
        {
            var transfer = libusb_alloc_transfer(0);
            transfer->Device = _handle;
            transfer->Endpoint = input;
            transfer->Type = BulkTransfer;
            transfer->Buffer = (byte*)NativeMemory.Alloc(TransferSize);
            transfer->Length = TransferSize;
            transfer->Callback = &OnCompleted;
            transfer->UserData = GCHandle.ToIntPtr(_self);
            _transfers[i] = transfer;
            Submit(transfer);
        }
    }

    private void FreeTransfers()
    {
        foreach (var transfer in _transfers)
        {
            if (transfer != null)
            {
                NativeMemory.Free(transfer->Buffer);
                libusb_free_transfer(transfer);
            }
        }

        _self.Free();
    }

    [UnmanagedCallersOnly]
    private static void OnCompleted(Transfer* transfer)
    {
        var stream = (UsbStream)GCHandle.FromIntPtr(transfer->UserData).Target!;
        stream.Complete(transfer);
    }

    private void Complete(Transfer* transfer)
    {
        try
        {
            _completed.Add((nint)transfer);
        }
        catch (InvalidOperationException)
        {
            // Closing; nobody reads any more.
        }

        _pending.Signal();
    }

    private void Submit(Transfer* transfer)
    {
        lock (_submitLock)
        {
            ObjectDisposedException.ThrowIf(_closing, this);
            _pending.AddCount();
            var result = libusb_submit_transfer(transfer);
            if (result < 0)
            {
                _pending.Signal();
                throw new IOException("Cannot read from the tablet: " + Describe(result));
            }
        }
    }

    private Transfer* Next()
    {
        nint next;
        try
        {
            if (!_completed.TryTake(out next, ReadTimeout))
            {
                throw _closing ? new ObjectDisposedException(nameof(UsbStream)) : new IOException("The tablet does not answer");
            }
        }
        catch (InvalidOperationException)
        {
            throw new ObjectDisposedException(nameof(UsbStream));
        }

        var transfer = (Transfer*)next;
        return transfer->Status == StatusCompleted
            ? transfer
            : throw new IOException("The connection to the tablet was lost");
    }
}
