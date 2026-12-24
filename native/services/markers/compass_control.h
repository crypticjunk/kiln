// SPDX-License-Identifier: MIT
// Compass strip size and limit holds (since 1.0, kiln#427): applies to Kiln's own drawn compass strip only, never the
// game's own compass. Pure, header-only, shared by markers.cpp, surfaces.cpp and host tests (surfaces_test.cpp).
// Newest-set hold wins across owners; dropping or retiring an owner falls back to the previous owner's hold, then
// defaults (scale 1.0, no limit). Scale and holder reads on the render frame are single atomic loads.
#ifndef KILN_MARKERS_COMPASS_CONTROL_H
#define KILN_MARKERS_COMPASS_CONTROL_H
#include <atomic>
#include <cmath>
#include <cstdint>
#include <limits>
#include <mutex>
#include <unordered_set>
#include <utility>
#include <vector>

#include "services/kiln_markers.h"

namespace kmk {

constexpr uint32_t kCompassLimitFlags =
    KILN_MARKER_COMPASS_MAX_COUNT | KILN_MARKER_COMPASS_MAX_DISTANCE | KILN_MARKER_COMPASS_KEEP_PRIORITY;

struct CompassLimitState {
    bool active = false;
    uint32_t flags = 0;
    uint32_t max_count = 0;
    float max_distance = 0;
    int32_t keep_priority_at_least = 1;
    KilnOwner holder = 0;
};

class CompassControl {
public:
    // scale == 0 drops the owner's hold; > 0 finite fitting in float sets or replaces it as newest.
    KilnResult set_scale(KilnOwner owner, double scale) {
        if (!owner || !std::isfinite(scale) || scale < 0.0) return KILN_ERR_INVALID_ARGUMENT;
        if (scale > 0.0) {
            if (scale > static_cast<double>(std::numeric_limits<float>::max())) return KILN_ERR_INVALID_ARGUMENT;
            const float f = static_cast<float>(scale);
            if (!(f > 0.0f)) return KILN_ERR_INVALID_ARGUMENT;
        }
        std::lock_guard lk(mu_);
        if (retired_.count(owner)) return KILN_ERR_REVOKED;
        erase_owner(scales_, owner);
        if (scale > 0.0) scales_.emplace_back(owner, scale);
        publish_scale_locked();
        return KILN_OK;
    }

    double scale() const { return scale_.load(std::memory_order_relaxed); }
    KilnOwner scale_holder() const { return scale_holder_.load(std::memory_order_relaxed); }

    // limit == nullptr drops the owner's hold; non-null sets or replaces it as newest.
    KilnResult set_limit(KilnOwner owner, const KilnMarkerCompassLimit* limit) {
        if (!owner) return KILN_ERR_INVALID_ARGUMENT;
        CompassLimitState next{};
        if (limit) {
            if (limit->size < sizeof(KilnMarkerCompassLimit)) return KILN_ERR_INVALID_ARGUMENT;
            if ((limit->flags & ~kCompassLimitFlags) != 0 || limit->reserved != 0) return KILN_ERR_INVALID_ARGUMENT;
            if (limit->flags & KILN_MARKER_COMPASS_MAX_DISTANCE) {
                if (!std::isfinite(limit->max_distance) || !(limit->max_distance > 0.0f)) return KILN_ERR_INVALID_ARGUMENT;
                next.max_distance = limit->max_distance + 0.0f;
            }
            if (limit->flags & KILN_MARKER_COMPASS_MAX_COUNT) next.max_count = limit->max_count;
            if (limit->flags & KILN_MARKER_COMPASS_KEEP_PRIORITY) {
                if (limit->keep_priority_at_least < -32768 || limit->keep_priority_at_least > 32767) return KILN_ERR_INVALID_ARGUMENT;
                next.keep_priority_at_least = limit->keep_priority_at_least;
            }
            next.active = true;
            next.flags = limit->flags;
            next.holder = owner;
        }
        std::lock_guard lk(mu_);
        if (retired_.count(owner)) return KILN_ERR_REVOKED;
        erase_owner(limits_, owner);
        if (limit) limits_.emplace_back(owner, next);
        if (limits_.empty()) hidden_.store(0, std::memory_order_relaxed);
        return KILN_OK;
    }

    CompassLimitState limit() const {
        std::lock_guard lk(mu_);
        return limits_.empty() ? CompassLimitState{} : limits_.back().second;
    }

    KilnResult get_limit(KilnMarkerCompassLimit* out, KilnOwner* holder, uint32_t* hidden_count) const {
        if (out && out->size < sizeof(KilnMarkerCompassLimit)) return KILN_ERR_INVALID_ARGUMENT;
        CompassLimitState st = limit();
        if (out) {
            const uint32_t sz = out->size;
            *out = KilnMarkerCompassLimit{};
            out->size = sz;
            if (st.active) {
                out->flags = st.flags;
                out->max_count = st.max_count;
                out->max_distance = st.max_distance;
                out->keep_priority_at_least = st.keep_priority_at_least;
            }
        }
        if (holder) *holder = st.active ? st.holder : 0;
        if (hidden_count) *hidden_count = st.active ? hidden_.load(std::memory_order_relaxed) : 0;
        return KILN_OK;
    }

    void set_hidden(uint32_t count) { hidden_.store(count, std::memory_order_relaxed); }
    uint32_t hidden() const { return hidden_.load(std::memory_order_relaxed); }

    void drop_owner(KilnOwner owner, bool retiring) {
        if (!owner) return;
        std::lock_guard lk(mu_);
        if (retiring) retired_.insert(owner);
        erase_owner(scales_, owner);
        erase_owner(limits_, owner);
        publish_scale_locked();
        if (limits_.empty()) hidden_.store(0, std::memory_order_relaxed);
    }

    void reset_for_tests() {
        std::lock_guard lk(mu_);
        scales_.clear();
        limits_.clear();
        retired_.clear();
        publish_scale_locked();
        hidden_.store(0, std::memory_order_relaxed);
    }

private:
    template <class T>
    static void erase_owner(std::vector<std::pair<KilnOwner, T>>& v, KilnOwner owner) {
        for (auto it = v.begin(); it != v.end(); ++it) {
            if (it->first == owner) {
                v.erase(it);
                return;
            }
        }
    }

    void publish_scale_locked() {
        scale_.store(scales_.empty() ? 1.0 : scales_.back().second, std::memory_order_relaxed);
        scale_holder_.store(scales_.empty() ? 0 : scales_.back().first, std::memory_order_relaxed);
    }

    mutable std::mutex mu_;
    std::vector<std::pair<KilnOwner, double>> scales_;
    std::vector<std::pair<KilnOwner, CompassLimitState>> limits_;
    std::unordered_set<KilnOwner> retired_;
    std::atomic<double> scale_{1.0};
    std::atomic<KilnOwner> scale_holder_{0};
    std::atomic<uint32_t> hidden_{0};
};

inline CompassControl& compass_control() {
    static CompassControl* c = new CompassControl;
    return *c;
}

}  // namespace kmk
#endif
