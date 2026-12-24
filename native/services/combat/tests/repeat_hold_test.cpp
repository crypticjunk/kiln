// SPDX-License-Identifier: MIT
// A blow that lasts several steps, with and without a hit handler (0.2.0-dev.33.31): the game's step order (the programs,
// then the conclusion that applies their hits and records them) around kiln.combat's own hold, put-back and "already hit?"
// answer, cut out of combat.cpp by run.sh. An attack that hits each target once asks that question in each step it touches
// the target, without the record's ignoreConsecutive (docs/re/combat.md "A held hit and the programs' own filter").
#include <algorithm>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <set>
#include <unordered_map>
#include <unordered_set>
#include <vector>

#include "../damage_core.h"
#include "../damaged_capture.h"
#include "../hold_filter.h"
#include "services/kiln_combat.h"

using namespace kc;

static int g_fail = 0;
#define CHECK_EQ(got, want)                                                                                  \
    do {                                                                                                     \
        const long long g = (got), w = (want);                                                               \
        if (g != w) {                                                                                        \
            ++g_fail;                                                                                        \
            std::printf("FAIL %s:%d: %s = %lld, want %lld\n", __FILE__, __LINE__, #got, g, w);               \
        }                                                                                                    \
    } while (0)

// ---- what the code under test reads: a made-up record layout (the build's comes from sigdb) ------------------------
constexpr size_t kMaxHit = 0x200;
constexpr uint32_t kMaxImpactsPerTarget = 4;
namespace HitOffsets {
constexpr int64_t ignore_consecutive = 0x14D;
}
static const damage::HitLayout H = [] {
    damage::HitLayout h;
    h.size = 0x150, h.kind = 0x10, h.health_change = 0x90;
    h.target = 0x94, h.root_target = 0xA0, h.root_source = 0x9C, h.source = 0xA4, h.impact = 0xD4;
    return h;
}();
template <class T>
T get(const uint8_t* p, int64_t off) {
    T v;
    std::memcpy(&v, p + off, sizeof v);
    return v;
}
template <class T>
void put(uint8_t* p, int64_t off, T v) {
    std::memcpy(p + off, &v, sizeof v);
}

#include "repeat_hold_types.h"  // HitBuf, Held, Request, ReqState

// ---- kiln.combat's globals ------------------------------------------------------------------------------------------
std::mutex g_mu;
std::vector<Held> g_held_new, g_release;
std::vector<Request> g_requests;
std::unordered_map<uint64_t, ReqState> g_req_state;
std::vector<uint64_t> g_injected;
damaged::ActiveLandings g_active_landings;
HoldFilter g_hold_filter;
std::atomic<bool> g_holding{false};
std::atomic<uint64_t> g_step{0}, c_unheld{0}, c_repeats{0}, c_held{0}, c_released{0}, c_deferred{0};
uint64_t g_next_id = 1;
std::unordered_set<uint32_t> g_god, g_god_off;
std::atomic<uint32_t> g_god_count{0}, g_god_off_count{0};
thread_local size_t t_conclusion_depth = 0;

namespace gf::combat::alreadyHit {
struct AfterEvent {
    uint32_t impactId, target;
    bool value;
    bool unwinding() const { return false; }
    bool result() const { return value; }
    void set_result(bool v) { value = v; }
};
}  // namespace gf::combat::alreadyHit
void on_already_hit_after(gf::combat::alreadyHit::AfterEvent& ev);

// ---- the game -------------------------------------------------------------------------------------------------------
struct Game {
    std::vector<uint8_t> pending;                    // the step's hit candidates
    std::set<std::pair<uint32_t, uint32_t>> hit;     // (impact, entity): the impacts' hit sets
    std::unordered_map<uint32_t, int32_t> taken;     // entity -> damage it took
    std::unordered_map<uint32_t, int> applied;       // entity -> hits applied
    size_t count() const { return pending.size() / H.size; }
} game;
static bool kiln_answers = true;  // false: the game alone answers (kiln.combat before 0.2.0-dev.33.31)

// The game's alreadyHit, as every caller gets it: the game's set, then kiln.combat's answer.
bool already_hit(void*, uint32_t impact, uint32_t entity) {
    gf::combat::alreadyHit::AfterEvent ev{impact, entity, game.hit.count({impact, entity}) != 0};
    if (kiln_answers) on_already_hit_after(ev);
    return ev.value;
}
bool read_list(const void*, uint8_t** data, uint64_t* count) {
    *data = game.pending.data(), *count = game.count();
    return true;
}
bool write_count(void*, uint64_t count) {
    game.pending.resize(count * H.size);
    return true;
}
bool read_u8(const void* p, uint8_t* out) {
    std::memcpy(out, p, 1);
    return true;
}
bool read_u32(const void* p, uint32_t* out) {
    std::memcpy(out, p, 4);
    return true;
}
bool copy_bytes(void* dst, const void* src, size_t n) {
    std::memcpy(dst, src, n);
    return true;
}
bool move_bytes(void* dst, const void* src, size_t n) {
    std::memmove(dst, src, n);
    return true;
}
bool inject(void*, const HitBuf& r) {
    game.pending.insert(game.pending.end(), r.b, r.b + H.size);
    return true;
}
void finalize_kill(HitBuf&) {}

#include "repeat_hold_under_test.h"  // god_listed; pending_impacts, before_conclusion; hit_waiting, on_already_hit_after

// ---- the step, in the game's order ----------------------------------------------------------------------------------
struct Attack {
    uint32_t impact, target, root;
    int32_t damage;
    bool once;                  // the program asks "already hit?" before each hit
    bool ignore_consecutive;    // the record's flag: the conclusion asks too
    int clear_every = 0;        // clearConsecutiveHits' timer, in steps (0: never)
    int from = 0, steps = 3;    // the steps it touches the target
};
struct Handler {
    bool listening = false;
    bool cancel = false;
    int32_t amount = -1;  // >= 0: what it sets
    int events = 0;
};

static void conclusion() {
    ++t_conclusion_depth;
    before_conclusion(nullptr, {});
    // one hit per (root target, impact), the largest; a repeat with ignoreConsecutive is skipped; god mode drops damage
    std::vector<const uint8_t*> kept;
    for (size_t i = 0; i < game.count(); ++i) {
        const uint8_t* r = game.pending.data() + i * H.size;
        auto same = std::find_if(kept.begin(), kept.end(), [&](const uint8_t* k) { return hit_group(k, H) == hit_group(r, H); });
        if (same == kept.end()) kept.push_back(r);
        else if (std::abs(get<int32_t>(r, H.health_change)) > std::abs(get<int32_t>(*same, H.health_change))) *same = r;
    }
    for (const uint8_t* r : kept) {
        const uint32_t t = get<uint32_t>(r, H.target), rt = get<uint32_t>(r, H.root_target), imp = get<uint32_t>(r, H.impact);
        if (r[HitOffsets::ignore_consecutive] && (already_hit(nullptr, imp, t) || (rt && already_hit(nullptr, imp, rt)))) continue;
        const int32_t hc = get<int32_t>(r, H.health_change);
        if (hc < 0 && g_god.count(t)) continue;
        game.hit.insert({imp, t});
        if (rt) game.hit.insert({imp, rt});  // the ImpactHierarchy parents record it too
        game.taken[t] += -hc;
        ++game.applied[t];
    }
    game.pending.clear();
    after_conclusion();
    --t_conclusion_depth;
}

// Kiln's Pre: the held hits go to the handler and, unless canceled, to the put-back list (combat.cpp on_pre_impl).
static void pre(Handler& h) {
    std::vector<Held> held;
    {
        std::lock_guard lock(g_mu);
        held.swap(g_held_new);
    }
    for (Held& x : held) {
        ++h.events;
        if (h.cancel) continue;
        if (h.amount >= 0) put<int32_t>(x.rec.b, H.health_change, -h.amount);
        std::lock_guard lock(g_mu);
        g_release.push_back(x);
    }
    g_holding = h.listening;
}

static void run(std::vector<Attack> attacks, Handler& h, int steps = 12) {
    game = Game{};
    g_held_new.clear(), g_release.clear();
    g_holding = h.listening;
    for (int step = 0; step < steps; ++step) {
        g_step = step;
        pre(h);
        for (const Attack& a : attacks) {  // impact_simulation
            if (step < a.from || step >= a.from + a.steps) continue;
            if (a.clear_every && (step - a.from) % a.clear_every == 0)
                for (auto it = game.hit.begin(); it != game.hit.end();) it = it->first == a.impact ? game.hit.erase(it) : std::next(it);
            if (a.once && already_hit(nullptr, a.impact, a.target)) continue;
            HitBuf r{};
            put<uint32_t>(r.b, H.target, a.target);
            put<uint32_t>(r.b, H.root_target, a.root);
            put<uint32_t>(r.b, H.impact, a.impact);
            put<int32_t>(r.b, H.health_change, -a.damage);
            r.b[HitOffsets::ignore_consecutive] = a.ignore_consecutive;
            inject(nullptr, r);
        }
        conclusion();
    }
}

constexpr uint32_t kDoll = 17887, kOther = 17888, kWeakSpot = 17889;

int main() {
    const Attack once{0x501, kDoll, kDoll, 10, true, false};
    Handler none;
    run({once}, none);
    CHECK_EQ(game.applied[kDoll], 1);  // the game alone: one blow, one hit

    // the stand-in shows the defect: held, the hit is not recorded yet when the program asks again, and lands twice
    Handler quiet{true};
    kiln_answers = false;
    run({once}, quiet);
    CHECK_EQ(game.applied[kDoll], 2);
    CHECK_EQ(quiet.events, 2);
    kiln_answers = true;

    Handler watch{true};
    run({once}, watch);
    CHECK_EQ(game.applied[kDoll], 1);
    CHECK_EQ(game.taken[kDoll], 10);
    CHECK_EQ(watch.events, 1);

    Handler change{true, false, 25};  // a changed amount lands once
    run({once}, change);
    CHECK_EQ(game.applied[kDoll], 1);
    CHECK_EQ(game.taken[kDoll], 25);
    CHECK_EQ(change.events, 1);

    Handler zero{true, false, 0};  // Amount = 0 ends the blow
    run({once}, zero);
    CHECK_EQ(game.taken[kDoll], 0);
    CHECK_EQ(zero.events, 1);

    Handler cancel{true, true};  // canceled: offered again in each step the blow stays on the target
    run({once}, cancel);
    CHECK_EQ(game.applied[kDoll], 0);
    CHECK_EQ(cancel.events, 3);

    g_god.insert(kDoll), g_god_count = 1;  // god mode: never recorded, offered in each step, no damage
    Handler god{true};
    run({once}, god);
    CHECK_EQ(game.applied[kDoll], 0);
    CHECK_EQ(god.events, 3);
    g_god.clear(), g_god_count = 0;

    // A real second blow is never swallowed: a zone that clears its own list ticks as often as in the game alone,
    Attack zone = once;
    zone.steps = 36, zone.clear_every = 12;
    run({zone}, none, 40);
    CHECK_EQ(game.applied[kDoll], 3);
    run({zone}, watch = Handler{true}, 40);
    CHECK_EQ(game.applied[kDoll], 3);
    CHECK_EQ(watch.events, 3);
    zone.clear_every = 2;  // the shortest timer a held hit does not reach: each tick still lands
    run({zone}, none, 40);
    const int alone = game.applied[kDoll];
    run({zone}, watch = Handler{true}, 40);
    CHECK_EQ(game.applied[kDoll], alone);

    // an attack without the filter (damage over time) keeps every hit,
    Attack burn = once;
    burn.once = false, burn.steps = 6;
    run({burn}, none);
    CHECK_EQ(game.applied[kDoll], 6);
    run({burn}, watch = Handler{true});
    CHECK_EQ(game.applied[kDoll], 6);

    // another target of the same impact, another impact on the same target and a later blow are hits of their own,
    Attack other = once, second = once, later = once;
    other.target = other.root = kOther, other.from = 1;
    second.impact = 0x502, second.from = 1;
    later.impact = 0x503, later.from = 6;
    run({once, other, second, later}, watch = Handler{true});
    CHECK_EQ(game.applied[kOther], 1);
    CHECK_EQ(game.applied[kDoll], 3);

    // a creature's weak spot counts for the creature, as the game records it,
    Attack spot = once, body = once;
    spot.target = kWeakSpot, spot.steps = 1;
    body.from = 1;
    run({spot, body}, watch = Handler{true});
    CHECK_EQ(game.applied[kWeakSpot], 1);
    CHECK_EQ(game.applied[kDoll], 0);

    // and attacks with the record's flag (the ordinary swing) stay one hit.
    Attack swing = once;
    swing.ignore_consecutive = true;
    run({swing}, watch = Handler{true});
    CHECK_EQ(game.applied[kDoll], 1);
    CHECK_EQ(watch.events, 1);

    if (g_fail) return std::printf("repeat hold: %d failed\n", g_fail), 1;
    std::printf("repeat hold: ok\n");
    return 0;
}
