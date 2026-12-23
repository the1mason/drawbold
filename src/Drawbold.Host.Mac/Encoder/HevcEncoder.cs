// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using CoreMedia;
using CoreVideo;
using Drawbold.Core.Session.Display;
using Drawbold.Host.Mac.Capture;
using VideoToolbox;

namespace Drawbold.Host.Mac.Encoder;

/// <summary>Encodes whole frames as HEVC with VideoToolbox.</summary>
/// <remarks>
/// Does not use the encoder's low-latency rate control: for HEVC at 120 frames per second it took
/// 48 ms per frame, the normal real-time mode about 10 ms (docs/measurements.md).
/// </remarks>
internal sealed partial class HevcEncoder : IEncoder
{
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    private readonly VTCompressionSession _session;
    private readonly Action<EncodedFrame> _onEncoded;
    private readonly NSDictionary _forceKeyframe =
        new VTEncodeFrameOptions { ForceKeyFrame = true }.Dictionary;

    private long _frame;

    public HevcEncoder(Panel panel, int bitsPerSecond, Action<EncodedFrame> onEncoded)
    {
        _onEncoded = onEncoded;
        _session = VTCompressionSession.Create(
            panel.Width, panel.Height, CMVideoCodecType.Hevc, OnOutput, null, (NSDictionary?)null)
            ?? throw new DisplayException("No picture: this Mac has no HEVC encoder");
        Set(VTCompressionPropertyKey.RealTime, NSNumber.FromBoolean(true));
        Set(VTCompressionPropertyKey.AllowFrameReordering, NSNumber.FromBoolean(false));
        Set(VTCompressionPropertyKey.ExpectedFrameRate, NSNumber.FromInt32(panel.RefreshRate));
        Set(VTCompressionPropertyKey.AverageBitRate, NSNumber.FromInt32(bitsPerSecond));

        // Key frames are large, and nothing gets lost on USB, so they are sent only on request.
        Set(VTCompressionPropertyKey.MaxKeyFrameInterval, NSNumber.FromInt32(int.MaxValue));
        Set(VTCompressionPropertyKey.ColorPrimaries, CVImageBuffer.ColorPrimaries_ITU_R_709_2);
        Set(VTCompressionPropertyKey.TransferFunction, CVImageBuffer.TransferFunction_ITU_R_709_2);
        Set(VTCompressionPropertyKey.YCbCrMatrix, CVImageBuffer.YCbCrMatrix_ITU_R_709_2);
        _session.PrepareToEncodeFrames();
    }

    public void Encode(ICapturedFrame frame, bool keyframe)
    {
        // Only the order matters: the client shows each frame as soon as it can.
        var time = new CMTime(_frame++, 120);
        var status = _session.EncodeFrame(
            ((CapturedFrame)frame).Image, time, CMTime.Invalid, keyframe ? _forceKeyframe : null, 0, out _);
        if (status != VTStatus.Ok)
        {
            _onEncoded(EncodedFrame.Empty);
        }
    }

    public void Dispose()
    {
        _session.CompleteFrames(CMTime.Invalid);
        _session.Dispose();
    }

    private void Set(NSString key, NSObject value)
    {
        var status = _session.SetProperty(key, value);
        if (status != VTStatus.Ok)
        {
            throw new DisplayException($"No picture: the HEVC encoder refused {key} ({status})");
        }
    }

    private void OnOutput(nint sourceFrame, VTStatus status, VTEncodeInfoFlags flags, CMSampleBuffer? buffer)
    {
        if (status != VTStatus.Ok || buffer is null)
        {
            _onEncoded(EncodedFrame.Empty);
            return;
        }

        var isKeyframe = buffer.GetSampleAttachments(false) is not [{ NotSync: true }, ..];
        _onEncoded(ToAnnexB(buffer, isKeyframe));
    }

    /// <summary>Android wants start codes instead of lengths, and the parameter sets in front of every key frame.</summary>
    private static unsafe EncodedFrame ToAnnexB(CMSampleBuffer sample, bool isKeyframe)
    {
        using var block = sample.GetDataBuffer()!;
        using var format = sample.GetVideoFormatDescription()!;
        var length = (int)block.DataLength;
        var output = ArrayPool<byte>.Shared.Rent(length + 1024);
        var position = 0;
        if (isKeyframe)
        {
            nuint count = 1;
            for (nuint i = 0; i < count; i++)
            {
                if (CMVideoFormatDescriptionGetHEVCParameterSetAtIndex(
                    format.Handle, i, out var set, out var size, out count, out _) != 0)
                {
                    break;
                }

                StartCode.CopyTo(output, position);
                new ReadOnlySpan<byte>(set, (int)size).CopyTo(output.AsSpan(position + StartCode.Length));
                position += StartCode.Length + (int)size;
            }
        }

        fixed (byte* destination = &output[position])
        {
            if (CMBlockBufferCopyDataBytes(block.Handle, 0, (nuint)length, destination) != 0)
            {
                ArrayPool<byte>.Shared.Return(output);
                return EncodedFrame.Empty;
            }
        }

        // A length has four bytes, like a start code.
        var end = position + length;
        while (position < end)
        {
            var unit = BinaryPrimitives.ReadInt32BigEndian(output.AsSpan(position));
            StartCode.CopyTo(output, position);
            position += StartCode.Length + unit;
        }

        return new EncodedFrame(output, end, isKeyframe);
    }

    private const string CoreMediaLibrary = "/System/Library/Frameworks/CoreMedia.framework/CoreMedia";

    [LibraryImport(CoreMediaLibrary)]
    private static unsafe partial int CMVideoFormatDescriptionGetHEVCParameterSetAtIndex(
        nint format, nuint index, out byte* set, out nuint size, out nuint count, out int lengthSize);

    [LibraryImport(CoreMediaLibrary)]
    private static unsafe partial int CMBlockBufferCopyDataBytes(nint buffer, nuint offset, nuint length, byte* destination);
}
