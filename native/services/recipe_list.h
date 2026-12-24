// SPDX-License-Identifier: MIT
// gate: binder definitions (guarded reads of the recipe loader's size operands; the checked writes to a workshop's list)
// gate: raw-function content/RecipeFinishLoading is read for its size operands, never called or patched
// The game keeps each workshop's recipes in a list of fixed size in the recipe registry's workshop map: `max` recipe
// pointers, a u16 count at `count`, `stride` bytes from one workshop's list to the next. A mod may make the lists longer
// by rewriting those numbers in the game's code before the game loads its recipes, so kiln.content and kiln.gameplay take
// them from the running code, and kiln.content writes into a list only when it checks out.
#pragma once
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <string>

#include "../core/src/sigdb_pattern.h"
#include "kiln_api.h"

namespace kiln::recipe_list {

struct Sizes {
    int64_t stride = 0;  // content/recipes.ws_stride
    int64_t count = 0;   // content/recipes.ws_count
    int64_t max = 0;     // content/recipes.ws_max
    // The running loader is the game's own: the record's numbers, and nobody's jump at its start (live() alone sets it).
    // Kiln then uses the lists as it did before 0.2.0-dev.33.31, whatever they hold: the checks below are for a game that
    // a mod has changed, and must not be able to refuse anything on one that none has.
    bool untouched = false;
    friend bool operator==(const Sizes& a, const Sizes& b) {
        return a.stride == b.stride && a.count == b.count && a.max == b.max;
    }
};

// kiln-game-value: sigdb content/recipes.ws_stride (the scope size of @content/RecipeFinishLoading.workshops)
inline constexpr size_t kCodeBytes = 768;
// kiln-game-value: not a game value: Kiln's bound, more than a list of 65,535 pointers needs
inline constexpr int64_t kLongestList = 1 << 20;
// kiln-game-value: not a game value: Kiln's bound on the slots it walks
inline constexpr uint64_t kMostSlots = 1 << 16;

inline constexpr const char* kUnreadable =
    "another mod changed how the game stores a workshop's recipes, and Kiln can't read the list";

// The three numbers describe one list: the pointers end before the count, the count before the next list.
inline bool fits(const Sizes& s) {
    return s.max > 0 && s.max <= 0xffff && s.count >= s.max * 8 && s.stride >= s.count + 2 && s.stride % 8 == 0 &&
           s.stride <= kLongestList;
}

inline kiln::sigdb::Pattern parse(const char* text) {
    kiln::sigdb::Pattern p;
    std::string error;
    kiln::sigdb::parse_pattern(text, p, error);
    return p;
}

// `code` begins with the game's own first instructions of content/RecipeFinishLoading.
inline bool own_start(const uint8_t* code, size_t n) {
    // kiln-game-value: sigdb content/RecipeFinishLoading (sigdb's own pattern, matched again in the live bytes)
    static const kiln::sigdb::Pattern start = parse("40 57 48 83 EC 70 48 83 79 {resource:d8} 00 48 8B F9 0F 85");
    return n >= start.bytes.size() && !kiln::sigdb::scan(start, code, code + start.bytes.size(), 1).empty();
}

// The numbers in `code`: the two patterns of @content/RecipeFinishLoading.workshops, each found exactly once.
inline bool find(const uint8_t* code, size_t n, Sizes* out) {
    // kiln-game-value: sigdb content/recipes.ws_stride (sigdb's own pattern, matched again in the live bytes)
    static const kiln::sigdb::Pattern stride = parse("49 69 D0 {stride:d32} 41 83 E2 3F");
    // kiln-game-value: sigdb content/recipes.ws_count (sigdb's own pattern, matched again in the live bytes)
    static const kiln::sigdb::Pattern counts = parse("0F B7 82 {count:d32} B9 {max:d32} 66 3B C1");
    const auto a = kiln::sigdb::scan(stride, code, code + n, 2);
    const auto b = kiln::sigdb::scan(counts, code, code + n, 2);
    Sizes s;
    if (a.size() != 1 || b.size() != 1 || !kiln::sigdb::hole_value(stride, a[0], "stride", &s.stride) ||
        !kiln::sigdb::hole_value(counts, b[0], "count", &s.count) ||
        !kiln::sigdb::hole_value(counts, b[0], "max", &s.max))
        return false;
    *out = s;
    return true;
}

// content/RecipeFinishLoading, 0 when this build does not name it. A hook at its start changes nothing for find().
inline uintptr_t loader(const KilnApi* api) {
    static constexpr char kName[] = "content/RecipeFinishLoading";
    uintptr_t at = 0;
    return api && api->symbol && api->symbol(KilnStr{kName, sizeof kName - 1}, &at) == KILN_OK ? at : 0;
}

// The running code's numbers when all three are found and fit together, else `record`. One copy of the code is read and
// all three come from it. `read(address, out, n)`: a guarded copy out of game memory.
template <class Read>
Sizes live(uintptr_t function, const Sizes& record, Read&& read) {
    uint8_t code[kCodeBytes];
    Sizes s;
    if (!function || !read(function, static_cast<void*>(code), sizeof code) || !find(code, sizeof code, &s) || !fits(s))
        return record;
    s.untouched = s == record && own_start(code, sizeof code);
    return s;
}

// The kiln.log line for a world whose numbers differ from the build record's.
inline std::string changed_line(const Sizes& now, const Sizes& record) {
    char b[240];
    if (now.max != record.max)
        std::snprintf(b, sizeof b, "the recipe list per workshop holds %lld here instead of %lld (another mod changed it); "
                      "Kiln follows", static_cast<long long>(now.max), static_cast<long long>(record.max));
    else
        std::snprintf(b, sizeof b, "the recipe list per workshop takes %lld bytes here instead of %lld (another mod changed "
                      "it); Kiln follows", static_cast<long long>(now.stride), static_cast<long long>(record.stride));
    return b;
}

// The recipe registry's workshop map as the caller read it: `cap` slots; a taken slot has its bit in `bits`, its workshop
// id in keys[slot] and its list at values + slot * stride.
struct Map {
    uintptr_t bits = 0, keys = 0, values = 0;
    uint64_t cap = 0;
};

// One workshop's list, as Kiln is about to change it.
struct List {
    uintptr_t at = 0;
    uint32_t workshop = 0;
    uint32_t recipe_workshop = 0;  // where a RecipeInfo names its workshop (workshopId)
    Sizes sizes;
    Map map;
};

// Below, `io` reads and writes game memory, guarded: read(address, out, n), put64(address, value), put16(address, value).
namespace detail {
template <class T, class Io>
bool get(Io& io, uintptr_t at, T* out) {
    return io.read(at, static_cast<void*>(out), sizeof *out);
}
// Entry `i` of the list at `at` is a recipe of `workshop`.
template <class Io>
bool own(Io& io, const List& l, uintptr_t at, uint64_t i, uint32_t workshop) {
    uint64_t recipe = 0;
    uint32_t named = 0;
    return get(io, at + i * 8, &recipe) && recipe && get(io, static_cast<uintptr_t>(recipe) + l.recipe_workshop, &named) &&
           named == workshop;
}
// The `n` entries of the list at `at` begin or end with a recipe of `workshop`: the game puts only a workshop's own
// recipes into its list, a mod may put others before or behind them.
template <class Io>
bool named_by_ends(Io& io, const List& l, uintptr_t at, uint16_t n, uint32_t workshop) {
    return n && (own(io, l, at, 0, workshop) || own(io, l, at, n - 1u, workshop));
}
}  // namespace detail

// Whether these numbers read this map right: of its lists that hold something, at least two begin or end with a recipe of
// their own workshop, and more do than don't. With wrong numbers only the map's first list is at its place; every later
// one is read inside another workshop's. (The game has dozens of lists.) Always so where the game is untouched.
template <class Io>
bool layout_holds(Io& io, const List& l) {
    if (l.sizes.untouched) return true;
    const Map& m = l.map;
    if (!fits(l.sizes) || !m.bits || !m.keys || !m.values || !m.cap || m.cap > kMostSlots) return false;
    uint64_t good = 0, bad = 0, word = 0;
    for (uint64_t slot = 0; slot < m.cap; ++slot) {
        if (!(slot & 63) && !detail::get(io, m.bits + slot / 64 * 8, &word)) return false;
        if (!((word >> (slot & 63)) & 1)) continue;
        const uintptr_t at = m.values + slot * static_cast<uint64_t>(l.sizes.stride);
        uint32_t workshop = 0;
        uint16_t n = 0;
        if (!detail::get(io, m.keys + slot * 4, &workshop) || !detail::get(io, at + l.sizes.count, &n))
            ++bad;
        else if (n)
            ++(n <= l.sizes.max && detail::named_by_ends(io, l, at, n, workshop) ? good : bad);
    }
    return good > bad && good > 1;
}

// Whether Kiln may change this list. Where the game is untouched: always, as before this check. Else its count lies within
// the limit, its first or last entry is a recipe of this workshop and no further one follows the count. Anything else takes
// the whole map reading right (layout_holds): an empty list, a full one, one another mod filled with other workshops'
// recipes, and one that goes on past its count (the map's first list is at its place under any numbers, so a wrong count
// offset shows only there).
template <class Io>
bool checks_out(Io& io, const List& l) {
    if (l.sizes.untouched) return true;
    uint16_t n = 0;
    if (!l.at || !fits(l.sizes) || !detail::get(io, l.at + l.sizes.count, &n) || n > l.sizes.max) return false;
    if (n < l.sizes.max && detail::named_by_ends(io, l, l.at, n, l.workshop) && !detail::own(io, l, l.at, n, l.workshop))
        return true;
    return layout_holds(io, l);
}

// Appends `recipe`: 1 appended, 2 already there, 0 refused (*why; nothing is written).
template <class Io>
int add(Io& io, const List& l, uint64_t recipe, std::string* why) {
    uint16_t n = 0;
    if (!detail::get(io, l.at + l.sizes.count, &n)) {
        *why = "the workshop list is not readable";
        return 0;
    }
    if (!checks_out(io, l)) {
        *why = kUnreadable;
        return 0;
    }
    for (uint16_t i = 0; i < n; ++i) {
        uint64_t p = 0;
        if (detail::get(io, l.at + i * 8ull, &p) && p == recipe) return 2;
    }
    if (n >= l.sizes.max) {
        *why = "the workshop list is full (" + std::to_string(n) + ")";
        return 0;
    }
    if (!io.put64(l.at + n * 8ull, recipe)) return 0;
    if (!io.put16(l.at + l.sizes.count, static_cast<uint16_t>(n + 1))) return 0;
    return 1;
}

// Replaces `old_recipe` by `new_recipe` (0: takes it out, the rest move down). True when it was there. A list that does
// not check out: false and *why, nothing written.
template <class Io>
bool swap(Io& io, const List& l, uint64_t old_recipe, uint64_t new_recipe, std::string* why) {
    uint16_t n = 0;
    if (!detail::get(io, l.at + l.sizes.count, &n)) return false;
    if (!checks_out(io, l)) {
        *why = kUnreadable;
        return false;
    }
    for (uint16_t i = 0; i < n; ++i) {
        uint64_t p = 0;
        if (!detail::get(io, l.at + i * 8ull, &p) || p != old_recipe) continue;
        if (new_recipe) return io.put64(l.at + i * 8ull, new_recipe);
        for (uint16_t j = i; j + 1 < n; ++j) {
            uint64_t q = 0;
            detail::get(io, l.at + (j + 1) * 8ull, &q);
            io.put64(l.at + j * 8ull, q);
        }
        if (!io.put16(l.at + l.sizes.count, static_cast<uint16_t>(n - 1))) return false;
        io.put64(l.at + (n - 1) * 8ull, 0);
        return true;
    }
    return false;
}

}  // namespace kiln::recipe_list
