// SPDX-License-Identifier: GPL-3.0-or-later

#pragma once

#include <android/native_window.h>
#include <media/NdkMediaCodec.h>

#include <array>
#include <atomic>
#include <cstdint>
#include <functional>
#include <mutex>
#include <vector>

/// A frame that the panel has shown. Times are on the clock of System.nanoTime().
struct ShownFrame {
    uint32_t number;
    int64_t received;
    int64_t shown;
};

/// Decodes HEVC straight to a surface, always showing the newest frame as soon as it is ready.
class VideoDecoder {
public:
    /// Takes over the window reference. Check ok() afterwards.
    /// Only a direct window, one that goes straight to the panel, can tell when it has shown a frame.
    /// For others a frame counts as shown when it is handed over.
    VideoDecoder(ANativeWindow* window, int width, int height, int refreshRate, bool isDirect);
    ~VideoDecoder();

    VideoDecoder(const VideoDecoder&) = delete;
    VideoDecoder& operator=(const VideoDecoder&) = delete;

    bool ok() const { return !failed_; }

    /// Continues on another window and takes over its reference, also on failure. After a failure
    /// the decoder still uses the old window.
    bool setWindow(ANativeWindow* window, bool isDirect);

    /// Adds a part of a frame. Blocks while the decoder is busy, which holds back the host.
    /// Returns false if the decoder failed; it must be replaced then.
    bool feed(const uint8_t* data, size_t length, uint32_t frame, bool last);

    /// Shows decoded frames on the calling thread until stop() or a failure.
    void run(const std::function<void(const ShownFrame&)>& onShown);
    void stop() { stop_ = true; }

private:
    void addShown(int64_t mediaTime, int64_t systemTime);
    static void onRendered(AMediaCodec* codec, void* self, int64_t mediaTime, int64_t systemTime);

    AMediaCodec* codec_ = nullptr;
    ANativeWindow* window_;
    std::atomic<bool> isDirect_;
    std::atomic<bool> failed_{true};
    std::atomic<bool> stop_{false};

    // The frame being received.
    ssize_t input_ = -1;
    uint8_t* inputData_ = nullptr;
    size_t inputCapacity_ = 0;
    size_t inputLength_ = 0;

    std::mutex mutex_;
    std::array<std::pair<uint32_t, int64_t>, 256> received_{};
    std::vector<ShownFrame> shown_;
};
