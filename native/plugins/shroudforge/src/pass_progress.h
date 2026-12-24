// SPDX-License-Identifier: MIT
// kiln-shroudforge: live progress counter for ShroudForge's startup asset pass (mod name, n of m).
// Other code in Kiln (the startup progress window, 1.0's start view, and kiln-prepass.exe's stdout IPC) reads this
// counter while the pass runs. Pure C++20 without Windows headers so tests/test-pass-progress.sh builds and checks it
// on Linux with ASan/UBSan.
#pragma once
#include <cstdint>
#include <mutex>
#include <optional>
#include <string>
#include <string_view>

#include "nlohmann/json.hpp"

namespace ksf::pass_progress {

constexpr size_t kMaxNameBytes = 160;

// Clean a UTF-8 label for single-line progress reporting: replace control characters (ASCII, C1, line and paragraph
// separators) with spaces, drop bidi formatting characters (a mod's name must not reorder the text around it), collapse
// runs of ASCII whitespace, and cut to kMaxNameBytes on a UTF-8 character boundary.
inline std::string clean_label(std::string_view raw) {
    std::string out;
    out.reserve(raw.size() < kMaxNameBytes ? raw.size() : kMaxNameBytes);
    bool last_space = true;
    const auto space = [&] {
        if (!last_space) {
            out.push_back(' ');
            last_space = true;
        }
    };
    const auto at = [&](size_t i) { return i < raw.size() ? static_cast<unsigned char>(raw[i]) : 0u; };
    for (size_t i = 0; i < raw.size();) {
        const unsigned c = at(i), b1 = at(i + 1), b2 = at(i + 2);
        // U+061C (D8 9C), U+200E..U+200F, U+202A..U+202E (E2 80 ..), U+2066..U+2069 (E2 81 ..)
        if (c == 0xD8 && b1 == 0x9C) {
            i += 2;
        } else if (c == 0xE2 && ((b1 == 0x80 && (b2 == 0x8E || b2 == 0x8F || (b2 >= 0xAA && b2 <= 0xAE))) ||
                                 (b1 == 0x81 && b2 >= 0xA6 && b2 <= 0xA9))) {
            i += 3;
        } else if (c == 0xE2 && b1 == 0x80 && (b2 == 0xA8 || b2 == 0xA9)) {  // U+2028, U+2029
            space();
            i += 3;
        } else if (c == 0xC2 && b1 >= 0x80 && b1 <= 0x9F) {  // U+0080..U+009F
            space();
            i += 2;
        } else if (c <= 0x20 || c == 0x7f) {
            space();
            ++i;
        } else {
            out.push_back(static_cast<char>(c));
            last_space = false;
            ++i;
        }
    }
    while (!out.empty() && out.back() == ' ') out.pop_back();
    if (out.size() > kMaxNameBytes) {
        size_t cut = kMaxNameBytes;
        while (cut > 0 && (static_cast<unsigned char>(out[cut]) & 0xC0) == 0x80) --cut;
        out.resize(cut);
        while (!out.empty() && out.back() == ' ') out.pop_back();
    }
    return out;
}

struct Snapshot {
    bool active = false;
    uint64_t seq = 0;       // monotonically incremented on every begin/update/end
    std::string stage;      // "prepare", "mod", "commit", "done"
    std::string mod_id;     // current mod's manifest id (stage "mod")
    std::string mod_name;   // display name (falls back to mod_id when blank)
    uint32_t current = 0;   // n (1-based during "mod")
    uint32_t total = 0;     // m (total runnable startup mods)
};

class Counter {
    mutable std::mutex mu_;
    Snapshot state_;

public:
    void begin(std::string_view stage = "prepare") {
        std::lock_guard lock(mu_);
        state_.active = true;
        ++state_.seq;
        state_.stage = clean_label(stage.empty() ? std::string_view("prepare") : stage);
        state_.mod_id.clear();
        state_.mod_name.clear();
        state_.current = 0;
        state_.total = 0;
    }

    void update(std::string_view stage, std::string_view mod_id, std::string_view mod_name, uint32_t current,
                uint32_t total) {
        std::lock_guard lock(mu_);
        state_.active = true;
        ++state_.seq;
        state_.stage = clean_label(stage);
        state_.mod_id = clean_label(mod_id);
        state_.mod_name = clean_label(mod_name);
        if (state_.mod_name.empty()) state_.mod_name = state_.mod_id;
        state_.current = total > 0 && current > total ? total : current;
        state_.total = total;
    }

    void end() {
        std::lock_guard lock(mu_);
        state_.active = false;
        ++state_.seq;
        state_.stage = "done";
    }

    Snapshot read() const {
        std::lock_guard lock(mu_);
        return state_;
    }

    bool active() const {
        std::lock_guard lock(mu_);
        return state_.active;
    }
};

// Process-wide counter updated by kiln-shroudforge during shroudforge_prepare_startup and readable by other code.
inline Counter& current() {
    static Counter counter;
    return counter;
}

// Whether UTF-8 text holds a right-to-left letter: Hebrew and Arabic with their neighbours (U+0590..U+08FF), and their
// presentation forms (U+FB1D..U+FDFF, U+FE70..U+FEFF).
inline bool has_rtl(std::string_view s) {
    for (size_t i = 0; i + 1 < s.size(); ++i) {
        const unsigned c = static_cast<unsigned char>(s[i]);
        const unsigned b1 = static_cast<unsigned char>(s[i + 1]);
        const unsigned b2 = i + 2 < s.size() ? static_cast<unsigned char>(s[i + 2]) : 0u;
        if (c >= 0xD6 && c <= 0xDF) return true;                   // U+0580..U+07FF
        if (c == 0xE0 && b1 >= 0xA0 && b1 <= 0xA3) return true;     // U+0800..U+08FF
        if (c == 0xEF && ((b1 == 0xAC && b2 >= 0x9D) || (b1 >= 0xAD && b1 <= 0xB7))) return true;  // U+FB1D..U+FDFF
        if (c == 0xEF && (b1 == 0xB9 ? b2 >= 0xB0 : b1 == 0xBA || b1 == 0xBB)) return true;        // U+FE70..U+FEFF
    }
    return false;
}

// Human-readable single-line status for Kiln's startup progress window.
inline std::string format_line(const Snapshot& s) {
    if (s.stage == "mod" && s.total > 0) {
        const std::string label = s.mod_name.empty() ? s.mod_id : s.mod_name;
        if (!label.empty()) {
            // a left-to-right mark after a right-to-left name, so the count stays on its right
            const char* lrm = has_rtl(label) ? "\xe2\x80\x8e" : "";
            return "ShroudForge: " + label + lrm + " (" + std::to_string(s.current) + " of " + std::to_string(s.total) + ")";
        }
        return "ShroudForge: mod " + std::to_string(s.current) + " of " + std::to_string(s.total);
    }
    if (s.stage == "commit") return "ShroudForge: writing game data";
    return "ShroudForge: preparing mods";
}

// Machine-readable single-line JSON for kiln-prepass.exe stdout -> kiln-manage::prepass IPC.
inline std::string to_json_line(const Snapshot& s) {
    nlohmann::json j = {
        {"type", "progress"},
        {"stage", s.stage},
        {"modId", s.mod_id},
        {"modName", s.mod_name},
        {"current", s.current},
        {"total", s.total},
    };
    return j.dump(-1, ' ', false, nlohmann::json::error_handler_t::replace);
}

inline std::optional<Snapshot> parse_json_line(std::string_view line) {
    const auto doc = nlohmann::json::parse(line.begin(), line.end(), nullptr, false);
    if (doc.is_discarded() || !doc.is_object()) return std::nullopt;
    const auto type = doc.find("type");
    if (type == doc.end() || !type->is_string() || type->get<std::string>() != "progress") return std::nullopt;
    Snapshot s;
    s.active = true;
    if (const auto it = doc.find("stage"); it != doc.end() && it->is_string()) s.stage = clean_label(it->get<std::string>());
    if (const auto it = doc.find("modId"); it != doc.end() && it->is_string()) s.mod_id = clean_label(it->get<std::string>());
    if (const auto it = doc.find("modName"); it != doc.end() && it->is_string())
        s.mod_name = clean_label(it->get<std::string>());
    if (s.mod_name.empty()) s.mod_name = s.mod_id;
    if (const auto it = doc.find("current"); it != doc.end() && it->is_number_unsigned())
        s.current = static_cast<uint32_t>(it->get<uint64_t>());
    if (const auto it = doc.find("total"); it != doc.end() && it->is_number_unsigned())
        s.total = static_cast<uint32_t>(it->get<uint64_t>());
    if (s.total > 0 && s.current > s.total) s.current = s.total;
    return s;
}

}  // namespace ksf::pass_progress
