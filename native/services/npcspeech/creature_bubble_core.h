// SPDX-License-Identifier: MIT
// Game-free core for Kiln's creature speech bubbles (1.0, kiln#426):
//   - Localized text catalog fed from kiln.npcspeech::text(tag, json, len)
//   - Active creature Say tracking, native-NPC exclusion, client world position cache, NPC-matching distance & fade
//   - Speech bubble word-wrapping and rounded-box + bottom-pointer geometry
#pragma once

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <functional>
#include <mutex>
#include <string>
#include <string_view>
#include <unordered_map>
#include <unordered_set>
#include <vector>

#include "nlohmann/json.hpp"

namespace npcspeech::creature_bubble {

// Kiln overlay bubble metrics matching NPC bubble distance & fade behaviour (kiln#426).
inline constexpr float kMaxDistanceMeters = 10.0f;
inline constexpr float kFadeStartMeters = 8.0f;
inline constexpr float kFadeSpeedPerSec = 10.0f;
inline constexpr float kDefaultHeadHeightMeters = 2.15f;
inline constexpr float kMinHeadHeightMeters = 1.2f;
inline constexpr float kMaxHeadHeightMeters = 4.5f;
inline constexpr float kBaseMaxBubbleWidth = 500.0f;
inline constexpr float kBasePadX = 24.0f;
inline constexpr float kBasePadY = 14.0f;
inline constexpr float kBaseMaxCornerRadius = 24.0f;
inline constexpr float kBaseFontSize = 20.0f;
inline constexpr float kBaseLineSpacing = 4.0f;
inline constexpr float kBaseTailWidth = 14.0f;
inline constexpr float kBaseTailHeight = 9.0f;
inline constexpr float kBaseAnchorLift = 12.0f;
inline constexpr float kBaseViewportMargin = 12.0f;

// Kiln overlay colours (0xRRGGBBAA with full alpha; scaled by bubble alpha at draw time).
// kiln-game-value: not a game value: Kiln's own overlay palette for creature speech bubbles
inline constexpr uint32_t kColorShadowRgb = 0x080706u;
// kiln-game-value: not a game value: Kiln's own overlay palette for creature speech bubbles
inline constexpr uint32_t kColorBgRgb = 0x161412u;
// kiln-game-value: not a game value: Kiln's own overlay palette for creature speech bubbles
inline constexpr uint32_t kColorBorderRgb = 0xb09872u;
// kiln-game-value: not a game value: Kiln's own overlay palette for creature speech bubbles
inline constexpr uint32_t kColorTextRgb = 0xf4eee0u;

inline uint32_t rgba_with_alpha(uint32_t rgb, float alpha) {
    const float clamped = std::clamp(alpha, 0.0f, 1.0f);
    const uint32_t a = static_cast<uint32_t>(std::lround(clamped * 255.0f)) & 0xffu;
    return (rgb << 8) | a;
}

inline float head_height_for_scale(float scale_y) {
    if (!std::isfinite(scale_y) || scale_y <= 0.0f) return kDefaultHeadHeightMeters;
    return std::clamp(kDefaultHeadHeightMeters * scale_y, kMinHeadHeightMeters, kMaxHeadHeightMeters);
}

inline float distance_alpha(float dist_meters) {
    if (!std::isfinite(dist_meters) || dist_meters < 0.0f || dist_meters >= kMaxDistanceMeters) return 0.0f;
    if (dist_meters <= kFadeStartMeters) return 1.0f;
    return (kMaxDistanceMeters - dist_meters) / (kMaxDistanceMeters - kFadeStartMeters);
}

// Lowercases ASCII language keys (e.g. "DE_DE" -> "de-de").
inline std::string normalize_lang(std::string_view key) {
    std::string out;
    out.reserve(key.size());
    for (char c : key) {
        if (c == '_') c = '-';
        if (c >= 'A' && c <= 'Z') c = static_cast<char>(c - 'A' + 'a');
        if (c != ' ' && c != '\t') out.push_back(c);
    }
    return out;
}

// Stores tag -> language map parsed from kiln.npcspeech::text() JSON payloads.
class TextCatalog {
public:
    bool set(uint32_t tag, std::string_view json) {
        if (!tag || json.empty()) return false;
        std::unordered_map<std::string, std::string> langs;
        try {
            const auto doc = nlohmann::json::parse(json.begin(), json.end());
            if (doc.is_string()) {
                langs["*"] = doc.get<std::string>();
            } else if (doc.is_object()) {
                for (auto it = doc.begin(); it != doc.end(); ++it) {
                    if (it.value().is_string()) {
                        langs[normalize_lang(it.key())] = it.value().get<std::string>();
                    }
                }
            } else {
                return false;
            }
        } catch (...) {
            return false;
        }
        if (langs.empty()) return false;
        std::lock_guard lk(mu_);
        entries_[tag] = std::move(langs);
        return true;
    }

    // Resolves localized text matching UiText.For(): exact key ("de-de"), 2-letter prefix ("de"), "en", "*", first.
    std::string resolve(uint32_t tag, std::string_view language_key) const {
        std::lock_guard lk(mu_);
        const auto it = entries_.find(tag);
        if (it == entries_.end() || it->second.empty()) return {};
        const auto& map = it->second;
        const std::string norm = normalize_lang(language_key);
        if (!norm.empty()) {
            if (const auto exact = map.find(norm); exact != map.end()) return exact->second;
            const size_t dash = norm.find('-');
            if (dash != std::string::npos) {
                const std::string base = norm.substr(0, dash);
                if (const auto p = map.find(base); p != map.end()) return p->second;
            }
            // Match "en" against "en-us" if caller asked "en" or vice versa
            for (const auto& [k, v] : map) {
                if (k.size() > norm.size() && k.compare(0, norm.size(), norm) == 0 && k[norm.size()] == '-') return v;
            }
        }
        if (const auto en = map.find("en"); en != map.end()) return en->second;
        if (const auto en_us = map.find("en-us"); en_us != map.end()) return en_us->second;
        if (const auto star = map.find("*"); star != map.end()) return star->second;
        return map.begin()->second;
    }

    void clear() {
        std::lock_guard lk(mu_);
        entries_.clear();
    }

private:
    mutable std::mutex mu_;
    std::unordered_map<uint32_t, std::unordered_map<std::string, std::string>> entries_;
};

// Word-wraps UTF-8 text into lines fitting within max_width pixels according to measure_width(line).
inline std::vector<std::string> wrap_lines(std::string_view text, float max_width,
                                           const std::function<float(std::string_view)>& measure_width) {
    std::vector<std::string> lines;
    if (text.empty()) return lines;
    const float limit = std::max(max_width, 32.0f);

    size_t pos = 0;
    while (pos <= text.size()) {
        size_t nl = text.find('\n', pos);
        const std::string_view para =
            nl == std::string_view::npos ? text.substr(pos) : text.substr(pos, nl - pos);
        if (para.empty()) {
            if (nl != std::string_view::npos) lines.emplace_back();
        } else {
            std::string current;
            size_t i = 0;
            while (i < para.size()) {
                while (i < para.size() && (para[i] == ' ' || para[i] == '\r' || para[i] == '\t')) ++i;
                if (i >= para.size()) break;
                size_t j = i;
                while (j < para.size() && para[j] != ' ' && para[j] != '\r' && para[j] != '\t') ++j;
                const std::string_view word = para.substr(i, j - i);
                if (current.empty()) {
                    current.assign(word);
                } else {
                    std::string cand = current;
                    cand.push_back(' ');
                    cand.append(word);
                    if (measure_width(cand) <= limit) {
                        current = std::move(cand);
                    } else {
                        lines.push_back(std::move(current));
                        current.assign(word);
                    }
                }
                i = j;
            }
            if (!current.empty()) lines.push_back(std::move(current));
        }
        if (nl == std::string_view::npos) break;
        pos = nl + 1;
    }
    return lines;
}

struct BubbleGeometry {
    float x0 = 0, y0 = 0, x1 = 0, y1 = 0;
    float radius = 0;
    float tail_left_x = 0, tail_right_x = 0, tail_base_y = 0;
    float tail_tip_x = 0, tail_tip_y = 0;
    float font_size = 0;
    float line_height = 0;
    float line_step = 0;
    float text_x = 0;
    float text_y0 = 0;
    std::vector<std::string> lines;
};

// Computes rounded speech bubble box + bottom pointer geometry anchored above (anchor_x, anchor_y).
inline BubbleGeometry layout_bubble(std::string_view text, float anchor_x, float anchor_y, float vp_w, float vp_h,
                                    const std::function<void(std::string_view, float, float&, float&)>& measure) {
    BubbleGeometry g{};
    if (text.empty() || vp_w <= 0.0f || vp_h <= 0.0f) return g;
    const float ui_scale = std::clamp(std::min(vp_w / 1920.0f, vp_h / 1080.0f), 0.65f, 2.0f);
    g.font_size = kBaseFontSize * ui_scale;
    const float pad_x = kBasePadX * ui_scale;
    const float pad_y = kBasePadY * ui_scale;
    const float max_box_w = std::min(kBaseMaxBubbleWidth * ui_scale, std::max(120.0f, vp_w - 2.0f * kBaseViewportMargin));
    const float max_inner_w = std::max(60.0f, max_box_w - 2.0f * pad_x);

    auto measure_w = [&](std::string_view s) {
        float w = 0.0f, h = 0.0f;
        measure(s, g.font_size, w, h);
        return w;
    };
    g.lines = wrap_lines(text, max_inner_w, measure_w);
    if (g.lines.empty()) return g;

    float max_line_w = 0.0f;
    float sample_h = g.font_size;
    for (const auto& line : g.lines) {
        float w = 0.0f, h = 0.0f;
        measure(line.empty() ? std::string_view(" ") : std::string_view(line), g.font_size, w, h);
        if (w > max_line_w) max_line_w = w;
        if (h > sample_h) sample_h = h;
    }
    g.line_height = sample_h;
    g.line_step = sample_h + kBaseLineSpacing * ui_scale;

    const float box_w = std::min(max_box_w, max_line_w + 2.0f * pad_x);
    const float text_block_h = g.lines.size() == 1 ? g.line_height
                                                   : (g.line_height + static_cast<float>(g.lines.size() - 1) * g.line_step);
    const float box_h = text_block_h + 2.0f * pad_y;
    const float tail_w = kBaseTailWidth * ui_scale;
    const float tail_h = kBaseTailHeight * ui_scale;
    const float lift = kBaseAnchorLift * ui_scale;
    const float margin = kBaseViewportMargin * ui_scale;

    g.radius = std::min(std::min(box_w, box_h) * 0.30f, kBaseMaxCornerRadius * ui_scale);
    g.x0 = std::clamp(anchor_x - box_w * 0.5f, margin, std::max(margin, vp_w - margin - box_w));
    g.x1 = g.x0 + box_w;
    g.y1 = std::clamp(anchor_y - lift - tail_h, margin + box_h, std::max(margin + box_h, vp_h - margin - tail_h));
    g.y0 = g.y1 - box_h;

    const float tip_min = g.x0 + g.radius + tail_w * 0.5f;
    const float tip_max = g.x1 - g.radius - tail_w * 0.5f;
    g.tail_tip_x = tip_min <= tip_max ? std::clamp(anchor_x, tip_min, tip_max) : (g.x0 + g.x1) * 0.5f;
    g.tail_left_x = g.tail_tip_x - tail_w * 0.5f;
    g.tail_right_x = g.tail_tip_x + tail_w * 0.5f;
    g.tail_base_y = g.y1 - 1.0f;
    g.tail_tip_y = g.y1 + tail_h;

    g.text_x = (g.x0 + g.x1) * 0.5f;
    g.text_y0 = g.y0 + pad_y;
    return g;
}

struct DrawableBubble {
    uint32_t entity = 0;
    uint32_t tag = 0;
    double world_pos[3] = {};
    float alpha = 0.0f;
};

class CreatureBubbleStore {
public:
    bool has_work() const { return has_work_.load(std::memory_order_acquire); }

    void say(uint32_t entity, uint32_t tag, uint32_t ms, uint64_t now_ms) {
        if (!entity) return;
        std::lock_guard lk(mu_);
        if (native_npcs_.count(entity)) return;
        if (!tag || !ms) {
            if (const auto it = entries_.find(entity); it != entries_.end()) {
                it->second.stopping = true;
                it->second.until_ms = now_ms;
            }
            publish_locked();
            return;
        }
        auto& e = entries_[entity];
        e.entity = entity;
        e.tag = tag;
        e.until_ms = now_ms + ms;
        e.stopping = false;
        publish_locked();
    }

    // Marks an entity as a friendly NPC handled by the game's own NpcBubble/BubbleDraw.
    void mark_native_npc(uint32_t entity) {
        if (!entity) return;
        std::lock_guard lk(mu_);
        native_npcs_.insert(entity);
        entries_.erase(entity);
        publish_locked();
    }

    void clear_all() {
        std::lock_guard lk(mu_);
        entries_.clear();
        native_npcs_.clear();
        publish_locked();
    }

    // Returns entities that need a client-world transform/component read on client Post.
    std::vector<uint32_t> entities_to_track(uint64_t now_ms) {
        std::lock_guard lk(mu_);
        std::vector<uint32_t> out;
        out.reserve(entries_.size());
        for (const auto& [id, e] : entries_) {
            if (native_npcs_.count(id)) continue;
            if (!e.stopping && now_ms < e.until_ms) {
                out.push_back(id);
            } else if (e.alpha > 0.001f && e.has_pos) {
                out.push_back(id);
            }
        }
        return out;
    }

    void update_entity(uint32_t entity, bool is_native_npc, bool has_pos, const double pos[3], float head_height) {
        std::lock_guard lk(mu_);
        if (is_native_npc) {
            native_npcs_.insert(entity);
            entries_.erase(entity);
            publish_locked();
            return;
        }
        const auto it = entries_.find(entity);
        if (it == entries_.end()) return;
        auto& e = it->second;
        e.has_pos = has_pos;
        if (has_pos) {
            e.world_pos[0] = pos[0];
            e.world_pos[1] = pos[1] + head_height;
            e.world_pos[2] = pos[2];
        } else {
            // Entity despawned or lost transform: fade out immediately.
            e.stopping = true;
        }
        publish_locked();
    }

    // Steps fade animation and returns bubbles visible within kMaxDistanceMeters of viewer_pos.
    std::vector<DrawableBubble> collect_draws(uint64_t now_ms, float dt_sec, const double viewer_pos[3]) {
        std::lock_guard lk(mu_);
        const float dt = std::clamp(std::isfinite(dt_sec) ? dt_sec : 0.016f, 0.0f, 0.25f);
        std::vector<DrawableBubble> out;
        for (auto it = entries_.begin(); it != entries_.end();) {
            auto& e = it->second;
            const bool alive = !e.stopping && now_ms < e.until_ms && e.has_pos;
            const float target = alive ? 1.0f : 0.0f;
            if (e.alpha < target) e.alpha = std::min(target, e.alpha + kFadeSpeedPerSec * dt);
            else if (e.alpha > target) e.alpha = std::max(target, e.alpha - kFadeSpeedPerSec * dt);

            if (!alive && e.alpha <= 0.001f) {
                it = entries_.erase(it);
                continue;
            }
            if (e.has_pos && e.alpha > 0.001f) {
                const double dx = e.world_pos[0] - viewer_pos[0];
                const double dy = e.world_pos[1] - viewer_pos[1];
                const double dz = e.world_pos[2] - viewer_pos[2];
                const float dist = static_cast<float>(std::sqrt(dx * dx + dy * dy + dz * dz));
                const float da = distance_alpha(dist);
                const float final_alpha = e.alpha * da;
                if (final_alpha > 0.005f) {
                    out.push_back(DrawableBubble{
                        e.entity,
                        e.tag,
                        {e.world_pos[0], e.world_pos[1], e.world_pos[2]},
                        final_alpha,
                    });
                }
            }
            ++it;
        }
        publish_locked();
        return out;
    }

    size_t count() const {
        std::lock_guard lk(mu_);
        return entries_.size();
    }

private:
    struct Entry {
        uint32_t entity = 0;
        uint32_t tag = 0;
        uint64_t until_ms = 0;
        bool stopping = false;
        bool has_pos = false;
        double world_pos[3] = {};
        float alpha = 0.0f;
    };

    void publish_locked() { has_work_.store(!entries_.empty(), std::memory_order_release); }

    mutable std::mutex mu_;
    std::unordered_map<uint32_t, Entry> entries_;
    std::unordered_set<uint32_t> native_npcs_;
    std::atomic<bool> has_work_{false};
};

}  // namespace npcspeech::creature_bubble
