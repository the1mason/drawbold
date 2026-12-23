// SPDX-License-Identifier: GPL-3.0-or-later

#include "core_awake.h"

#include <sched.h>
#include <unistd.h>

#include <chrono>
#include <fstream>
#include <string>

namespace {

// Longer than the gap between two reads of one frame, short enough not to matter when a frame ends.
constexpr int64_t kExtension = 3'000'000;

int64_t now() {
    return std::chrono::steady_clock::now().time_since_epoch().count();
}

int fastestCore() {
    int fastest = -1;
    long highest = 0;
    for (int core = 0; core < sysconf(_SC_NPROCESSORS_CONF); core++) {
        std::ifstream file("/sys/devices/system/cpu/cpu" + std::to_string(core) + "/cpufreq/cpuinfo_max_freq");
        long frequency = 0;
        if (file >> frequency && frequency > highest) {
            highest = frequency;
            fastest = core;
        }
    }
    return fastest;
}

bool pinTo(int core) {
    cpu_set_t set;
    CPU_ZERO(&set);
    CPU_SET(core, &set);
    return sched_setaffinity(0, sizeof(set), &set) == 0;
}

}  // namespace

CoreAwake::CoreAwake() {
    int core = fastestCore();
    if (core >= 0 && pinTo(core)) thread_ = std::thread(&CoreAwake::run, this, core);
}

CoreAwake::~CoreAwake() {
    {
        std::lock_guard lock(mutex_);
        stop_ = true;
    }
    wake_.notify_one();
    if (thread_.joinable()) thread_.join();
}

void CoreAwake::extend() {
    int64_t time = now();
    if (until_.exchange(time + kExtension) < time) {
        // The other thread may be asleep; the lock makes sure that it does not miss this.
        { std::lock_guard lock(mutex_); }
        wake_.notify_one();
    }
}

void CoreAwake::run(int core) {
    sched_param parameters{};
    // Without idle priority it would compete with the receiving thread, so rather do nothing.
    if (!pinTo(core) || sched_setscheduler(0, SCHED_IDLE, &parameters) != 0) return;
    while (!stop_) {
        while (!stop_ && now() < until_) {
        }
        std::unique_lock lock(mutex_);
        wake_.wait(lock, [this] { return stop_ || now() < until_; });
    }
}
