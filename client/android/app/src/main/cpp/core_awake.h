// SPDX-License-Identifier: GPL-3.0-or-later

#pragma once

#include <atomic>
#include <condition_variable>
#include <mutex>
#include <thread>

/// Keeps the processor core of the receiving thread from going to sleep between USB reads, which
/// otherwise takes most of the time of a large transfer (docs/measurements.md). An idle-priority
/// thread on the same core does the waiting, so it never takes time from the receiving thread.
class CoreAwake {
public:
    /// Moves the calling thread to the fastest core. Without permission to do so, nothing changes.
    CoreAwake();
    ~CoreAwake();

    CoreAwake(const CoreAwake&) = delete;
    CoreAwake& operator=(const CoreAwake&) = delete;

    /// Keeps the core awake for a moment longer. Call it whenever more data is about to come.
    void extend();

private:
    void run(int core);

    std::mutex mutex_;
    std::condition_variable wake_;
    std::atomic<int64_t> until_{0};
    std::atomic<bool> stop_{false};
    std::thread thread_;
};
