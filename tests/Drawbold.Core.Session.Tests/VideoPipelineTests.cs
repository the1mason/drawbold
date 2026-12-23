// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using Drawbold.Core.Session.Display;

namespace Drawbold.Core.Session.Tests;

public sealed class VideoPipelineTests : IDisposable
{
    private static readonly Panel Panel = new(2800, 1752, 120);

    private readonly FakePlatform _platform = new();
    private readonly BlockingCollection<uint> _sent = [];
    private readonly VideoPipeline _pipeline;

    public VideoPipelineTests() => _pipeline = new VideoPipeline(
        _platform, _platform.CreateDisplay(Panel, default), Panel, 1, new VideoStats(), (number, _) => _sent.Add(number));

    public void Dispose() => _pipeline.Dispose();

    [Fact]
    public void While_the_encoder_is_busy_only_the_newest_picture_is_kept()
    {
        _platform.HoldEncoder = true;
        long last = 0;
        for (var i = 0; i < 10; i++)
        {
            last = _platform.Capture();
        }

        Assert.Equal([1, 2], _platform.Encoded);
        Assert.Equal(1, _platform.LiveFrames);

        _platform.FinishOne();
        RunUntilSent(1);

        Assert.Equal([1, 2, last], _platform.Encoded);
    }

    [Fact]
    public void Only_the_first_frame_is_a_key_frame()
    {
        _platform.Capture();
        _platform.Capture();

        Assert.Equal([true, false], _platform.Keyframes);
    }

    [Fact]
    public void Large_frames_hold_back_the_encoder()
    {
        _platform.EncodedData = new byte[600_000];
        for (var i = 0; i < 4; i++)
        {
            _platform.Capture();
        }

        Assert.Equal([1, 2], _platform.Encoded);
    }

    [Fact]
    public void A_frame_that_the_encoder_drops_is_replaced_by_a_key_frame()
    {
        _platform.HoldEncoder = true;
        _platform.EncodedData = [];
        _platform.Capture();
        _platform.EncodedData = [1];

        _platform.FinishOne();

        Assert.Equal([1, 1], _platform.Encoded);
        Assert.Equal([true, true], _platform.Keyframes);
    }

    [Fact]
    public async Task An_encoder_that_keeps_failing_ends_the_picture()
    {
        _platform.EncodedData = [];
        _platform.Capture();

        await Assert.ThrowsAsync<DisplayException>(() => Task.Run(_pipeline.Run)).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Disposing_releases_the_last_picture()
    {
        _platform.Capture();

        _pipeline.Dispose();

        Assert.Equal(0, _platform.LiveFrames);
    }

    private void RunUntilSent(int count)
    {
        _ = Task.Run(_pipeline.Run);
        for (var i = 0; i < count; i++)
        {
            Assert.True(_sent.TryTake(out _, TimeSpan.FromSeconds(5)), "Nothing was sent");
        }

        Assert.True(SpinWait.SpinUntil(() => _platform.Encoded.Count > count, TimeSpan.FromSeconds(5)));
    }
}
