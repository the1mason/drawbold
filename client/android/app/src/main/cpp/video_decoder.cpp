// SPDX-License-Identifier: GPL-3.0-or-later

#include "video_decoder.h"

#include <android/log.h>
#include <media/NdkMediaFormat.h>

#include <chrono>
#include <cstring>

namespace {

constexpr int64_t kInputTimeout = 500'000;  // microseconds
constexpr int64_t kOutputTimeout = 10'000;

// Frames are numbered; decoders want times. Any fixed step works.
constexpr int64_t kFrameTime = 8'333;

// COLOR_STANDARD_BT709, COLOR_RANGE_LIMITED and COLOR_TRANSFER_SDR_VIDEO of android.media.MediaFormat.
constexpr int kBt709 = 1;
constexpr int kLimitedRange = 2;
constexpr int kSdrVideo = 3;

int64_t now() {
    return std::chrono::steady_clock::now().time_since_epoch().count();
}

void logError(const char* step, long code) {
    __android_log_print(ANDROID_LOG_ERROR, "Drawbold", "Decoder: %s failed (%ld)", step, code);
}

}  // namespace

VideoDecoder::VideoDecoder(ANativeWindow* window, int width, int height, int refreshRate, bool isDirect)
    : window_(window), isDirect_(isDirect) {
    codec_ = AMediaCodec_createDecoderByType("video/hevc");
    if (codec_ == nullptr) {
        logError("create", 0);
        return;
    }
    AMediaFormat* format = AMediaFormat_new();
    AMediaFormat_setString(format, AMEDIAFORMAT_KEY_MIME, "video/hevc");
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_WIDTH, width);
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_HEIGHT, height);
    // A key frame of a detailed picture takes megabytes.
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_MAX_INPUT_SIZE, width * height);
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_COLOR_STANDARD, kBt709);
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_COLOR_RANGE, kLimitedRange);
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_COLOR_TRANSFER, kSdrVideo);
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_PRIORITY, 0);  // real time
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_OPERATING_RATE, refreshRate);
    AMediaFormat_setInt32(format, AMEDIAFORMAT_KEY_LOW_LATENCY, 1);
    // MediaTek's own switch, as used by Moonlight; other decoders ignore it.
    AMediaFormat_setInt32(format, "vdec-lowlatency", 1);

    media_status_t status = AMediaCodec_configure(codec_, format, window_, nullptr, 0);
    AMediaFormat_delete(format);
    if (status == AMEDIA_OK) status = AMediaCodec_setOnFrameRenderedCallback(codec_, onRendered, this);
    if (status == AMEDIA_OK) status = AMediaCodec_start(codec_);
    if (status != AMEDIA_OK) {
        logError("start", status);
        return;
    }
    failed_ = false;
}

VideoDecoder::~VideoDecoder() {
    if (codec_ != nullptr) {
        AMediaCodec_stop(codec_);
        AMediaCodec_delete(codec_);
    }
    ANativeWindow_release(window_);
}

bool VideoDecoder::setWindow(ANativeWindow* window, bool isDirect) {
    media_status_t status = failed_ ? AMEDIA_ERROR_INVALID_OPERATION : AMediaCodec_setOutputSurface(codec_, window);
    if (status != AMEDIA_OK) {
        logError("change of surface", status);
        ANativeWindow_release(window);
        return false;
    }
    ANativeWindow_release(window_);
    window_ = window;
    isDirect_ = isDirect;
    return true;
}

bool VideoDecoder::feed(const uint8_t* data, size_t length, uint32_t frame, bool last) {
    if (failed_) return false;
    if (input_ < 0) {
        input_ = AMediaCodec_dequeueInputBuffer(codec_, kInputTimeout);
        if (input_ < 0) {
            logError("input", input_);
            failed_ = true;
            return false;
        }
        inputData_ = AMediaCodec_getInputBuffer(codec_, input_, &inputCapacity_);
        inputLength_ = 0;
    }
    if (inputData_ == nullptr || inputLength_ + length > inputCapacity_) {
        logError("frame size", static_cast<long>(inputLength_ + length));
        failed_ = true;
        return false;
    }
    std::memcpy(inputData_ + inputLength_, data, length);
    inputLength_ += length;
    if (!last) return true;

    {
        std::lock_guard lock(mutex_);
        received_[frame % received_.size()] = {frame, now()};
    }
    media_status_t status = AMediaCodec_queueInputBuffer(codec_, input_, 0, inputLength_, frame * kFrameTime, 0);
    input_ = -1;
    if (status != AMEDIA_OK) {
        logError("queue", status);
        failed_ = true;
    }
    return !failed_;
}

void VideoDecoder::run(const std::function<void(const ShownFrame&)>& onShown) {
    std::vector<ShownFrame> shown;
    while (!stop_ && !failed_) {
        AMediaCodecBufferInfo info{};
        ssize_t newest = AMediaCodec_dequeueOutputBuffer(codec_, &info, kOutputTimeout);
        int64_t mediaTime = info.presentationTimeUs;
        while (newest >= 0) {
            ssize_t next = AMediaCodec_dequeueOutputBuffer(codec_, &info, 0);
            if (next < 0) break;
            AMediaCodec_releaseOutputBuffer(codec_, newest, false);
            newest = next;
            mediaTime = info.presentationTimeUs;
        }
        if (newest >= 0) {
            AMediaCodec_releaseOutputBuffer(codec_, newest, true);
            if (!isDirect_) addShown(mediaTime, now());
        } else if (newest != AMEDIACODEC_INFO_TRY_AGAIN_LATER && newest != AMEDIACODEC_INFO_OUTPUT_FORMAT_CHANGED &&
                   newest != AMEDIACODEC_INFO_OUTPUT_BUFFERS_CHANGED) {
            logError("output", newest);
            failed_ = true;
        }
        {
            std::lock_guard lock(mutex_);
            shown.swap(shown_);
        }
        for (const ShownFrame& frame : shown) onShown(frame);
        shown.clear();
    }
}

void VideoDecoder::onRendered(AMediaCodec*, void* self, int64_t mediaTime, int64_t systemTime) {
    auto* decoder = static_cast<VideoDecoder*>(self);
    if (decoder->isDirect_) decoder->addShown(mediaTime, systemTime);
}

void VideoDecoder::addShown(int64_t mediaTime, int64_t systemTime) {
    auto number = static_cast<uint32_t>((mediaTime + kFrameTime / 2) / kFrameTime);
    std::lock_guard lock(mutex_);
    auto [frame, received] = received_[number % received_.size()];
    if (frame == number) shown_.push_back({number, received, systemTime});
}
