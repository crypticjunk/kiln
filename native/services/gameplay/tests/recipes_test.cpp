// SPDX-License-Identifier: MIT
// kiln.gameplay's workshop recipe list (recipes.cpp) over a made-up recipe registry, on the host: the game's own lists
// and, since 0.2.0-dev.33.31, a mod's longer ones, whose numbers are read out of RecipeFinishLoading's code.
#include "../internal.h"
#include "game_functions/content.g.h"

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <vector>

namespace {
KilnApi g_fake{};
uint8_t g_code[768];        // content/RecipeFinishLoading
uint8_t g_registry[0x200];  // g38_items::RecipeRegistry: the workshop map at +0xF8
uint8_t g_recipes[1024][0x40];
int failures = 0;

void check(bool ok, const char* what) {
    if (!ok) {
        ++failures;
        std::fprintf(stderr, "FAIL: %s\n", what);  // unbuffered: out before anything else can go wrong
    }
}
}  // namespace

namespace kg {
const KilnApi* g_api = &g_fake;
KilnOwner g_owner = 1;
uintptr_t world() { return 1; }
bool seh_call(WalkFn f, void* ctx, unsigned long*) {
    f(ctx);
    return true;
}
}  // namespace kg

namespace {
// The loader's two size instructions where the game's code has them (client build 27410447), with these numbers.
void loader(uint32_t stride, uint32_t count, uint32_t max) {
    std::memset(g_code, 0xCC, sizeof g_code);
    const uint8_t a[] = {0x49, 0x69, 0xD0, 0, 0, 0, 0, 0x41, 0x83, 0xE2, 0x3F};
    const uint8_t b[] = {0x0F, 0xB7, 0x82, 0, 0, 0, 0, 0xB9, 0, 0, 0, 0, 0x66, 0x3B, 0xC1};
    std::memcpy(g_code + 0x1b7, a, sizeof a);
    std::memcpy(g_code + 0x1ba, &stride, 4);
    std::memcpy(g_code + 0x208, b, sizeof b);
    std::memcpy(g_code + 0x20b, &count, 4);
    std::memcpy(g_code + 0x210, &max, 4);
}

// The workshop map: 8 slots, the lists `stride` bytes apart, each with its u16 count at `count`.
struct Workshops {
    size_t stride, count;
    uint64_t bits[1]{};
    uint32_t keys[8]{};
    std::vector<uint8_t> lists;
    uint32_t next = 0;

    Workshops(size_t list_stride, size_t count_at) : stride(list_stride), count(count_at), lists(8 * list_stride, 0) {
        const uint64_t* b = bits;
        const uint32_t* k = keys;
        const uint8_t* v = lists.data();
        const uint64_t cap = 8;
        std::memcpy(g_registry + 0xF8 + 0x08, &b, 8);
        std::memcpy(g_registry + 0xF8 + 0x10, &cap, 8);
        std::memcpy(g_registry + 0xF8 + 0x28, &k, 8);
        std::memcpy(g_registry + 0xF8 + 0x40, &v, 8);
    }
    void add(uint32_t workshop, uint16_t n) {
        const size_t slot = workshop & 7;
        bits[0] |= 1ull << slot;
        keys[slot] = workshop;
        for (uint16_t i = 0; i < n; ++i, ++next) {
            uint8_t* r = g_recipes[next];
            const uint32_t id = 0x1000 + next;
            std::memcpy(r + 0x10, &id, 4);
            std::memcpy(r + 0x24, &workshop, 4);
            std::memcpy(lists.data() + slot * stride + i * 8, &r, 8);
        }
        std::memcpy(lists.data() + slot * stride + count, &n, 2);
    }
};

// `n` ids from 0x1000 + `from` on, as workshop_recipes must give them.
bool in_order(const std::vector<uint32_t>& ids, uint32_t from, size_t n) {
    if (ids.size() != n) return false;
    for (size_t i = 0; i < n; ++i)
        if (ids[i] != 0x1000 + from + i) return false;
    return true;
}

std::vector<uint32_t> read(uint32_t workshop, KilnResult* rc) {
    std::vector<uint32_t> out(2048);
    uint32_t n = 0;
    *rc = kg::workshop_recipes(workshop, out.data(), static_cast<uint32_t>(out.size()), &n);
    out.resize(std::min<size_t>(n, out.size()));
    return out;
}

constexpr uint32_t kBig = 0x100, kSmall = 0x201, kNone = 0x305;  // map slots 0, 1 and an empty one
}  // namespace

int main() {
    static KilnGateFunctionsApi gfa{};
    gfa.header.size = sizeof gfa;
    gfa.header.version = KILN_GATE_FUNCTIONS_VERSION;
    gfa.state = [](uint32_t) -> uint32_t { return KILN_GF_STATE_RESOLVED; };
    kiln::gate::functions::bind(&gfa);
    g_fake.size = sizeof g_fake;
    g_fake.feature = [](KilnStr) -> bool { return true; };
    g_fake.constant = [](KilnStr name, int64_t* out) -> KilnResult {
        const std::string_view n(name.ptr, name.len);
        *out = n == "content/recipes.ws_stride"   ? 0x1008
               : n == "content/recipes.ws_count"  ? 0x1000
               : n == "content/recipes.ws_max"    ? 0x200
               : n == "gameplay/recipes.workshops" ? 0xF8
                                                   : 0;
        return *out ? KILN_OK : KILN_ERR_NOT_FOUND;
    };
    g_fake.symbol = [](KilnStr name, uintptr_t* out) -> KilnResult {
        if (std::string_view(name.ptr, name.len) != "content/RecipeFinishLoading") return KILN_ERR_NOT_FOUND;
        *out = reinterpret_cast<uintptr_t>(g_code);
        return KILN_OK;
    };
    g_fake.singleton = [](uintptr_t, KilnStr) -> uintptr_t { return reinterpret_cast<uintptr_t>(g_registry); };
    loader(0x1008, 0x1000, 0x200);  // at boot the code is still the game's
    kg::recipes_init();

    KilnResult rc = KILN_OK;
    {
        Workshops game(0x1008, 0x1000);
        game.add(kBig, 512);
        game.add(kSmall, 3);
        check(in_order(read(kBig, &rc), 0, 512) && rc == KILN_OK, "the game's lists: a full one");
        check(in_order(read(kSmall, &rc), 512, 3) && rc == KILN_OK, "the game's lists: the next one");
        read(kNone, &rc);
        check(rc == KILN_ERR_NOT_FOUND, "a workshop without a list");
    }
    {
        loader(0x2008, 0x2000, 0x400);  // a mod rewrites the code after boot
        Workshops longer(0x2008, 0x2000);
        longer.add(kBig, 700);
        longer.add(kSmall, 3);
        check(in_order(read(kBig, &rc), 0, 700) && rc == KILN_OK, "a longer list: all 700 recipes");
        check(in_order(read(kSmall, &rc), 700, 3) && rc == KILN_OK, "a longer list: the next workshop's");
        uint32_t ids[512], n = 0;
        check(kg::workshop_recipes(kBig, ids, 512, &n) == KILN_ERR_BUFFER_TOO_SMALL && n == 700 && ids[511] == 0x1000 + 511,
              "a buffer of 512: too small, and how many there are");
    }
    std::printf(failures ? "recipes-test: %d FAILED\n" : "recipes-test: all passed\n", failures);
    return failures ? 1 : 0;
}
