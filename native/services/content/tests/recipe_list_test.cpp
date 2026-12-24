// SPDX-License-Identifier: MIT
// kiln.content / kiln.gameplay, since 0.2.0-dev.33.31: a workshop's recipe list as the running game's code has it
// (recipe_list.h), on the host: the numbers read out of RecipeFinishLoading's bytes, and the checked writes over a
// made-up workshop map whose reads fail outside its own memory, as a guarded read of the game does.
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include <utility>
#include <vector>

#include "../../recipe_list.h"

namespace rl = kiln::recipe_list;

namespace {
int failures = 0;
void check(bool ok, const char* what) {
    if (!ok) {
        ++failures;
        std::printf("FAIL: %s\n", what);
    }
}

const rl::Sizes kStock{0x1008, 0x1000, 0x200}, kLonger{0x2008, 0x2000, 0x400};

// ------------------------------------------------------------------------------------------- the loader's bytes ----
// The function's first instructions, and the two size instructions, where the game's code has them (client build
// 27410447), with these numbers.
const uint8_t kStart[] = {0x40, 0x57, 0x48, 0x83, 0xEC, 0x70, 0x48, 0x83, 0x79, 0x20, 0x00, 0x48, 0x8B, 0xF9, 0x0F, 0x85};
void write_stride(uint8_t* code, uint32_t stride) {
    const uint8_t a[] = {0x49, 0x69, 0xD0, 0, 0, 0, 0, 0x41, 0x83, 0xE2, 0x3F};
    std::memcpy(code + 0x1b7, a, sizeof a);
    std::memcpy(code + 0x1ba, &stride, 4);
}
void write_counts(uint8_t* code, uint32_t count, uint32_t max) {
    const uint8_t b[] = {0x0F, 0xB7, 0x82, 0, 0, 0, 0, 0xB9, 0, 0, 0, 0, 0x66, 0x3B, 0xC1};
    std::memcpy(code + 0x208, b, sizeof b);
    std::memcpy(code + 0x20b, &count, 4);
    std::memcpy(code + 0x210, &max, 4);
}
std::vector<uint8_t> loader(uint32_t stride, uint32_t count, uint32_t max) {
    std::vector<uint8_t> code(rl::kCodeBytes, 0xCC);
    std::memcpy(code.data(), kStart, sizeof kStart);
    write_stride(code.data(), stride);
    write_counts(code.data(), count, max);
    return code;
}

rl::Sizes live(const std::vector<uint8_t>& code, bool readable = true) {
    return rl::live(reinterpret_cast<uintptr_t>(code.data()), kStock, [&](uintptr_t at, void* out, size_t n) {
        if (!readable || n > code.size()) return false;
        std::memcpy(out, reinterpret_cast<const void*>(at), n);
        return true;
    });
}

void numbers() {
    check(live(loader(0x1008, 0x1000, 0x200)) == kStock, "the unmodified game: the record's numbers");
    check(live(loader(0x2008, 0x2000, 0x400)) == kLonger, "a mod's longer lists: the running code's numbers");
    check(live(loader(0x8008, 0x8000, 0x1000)) == (rl::Sizes{0x8008, 0x8000, 0x1000}), "longer still");
    check(live(loader(0x80008, 0x80000, 0xffff)) == (rl::Sizes{0x80008, 0x80000, 0xffff}), "the longest a u16 count can say");

    // only some of the bytes changed: numbers that don't fit together are not taken
    check(live(loader(0x1008, 0x2000, 0x400)) == kStock, "the count offset and limit changed, not the stride: not taken");
    check(live(loader(0x1008, 0x1000, 0x400)) == kStock, "the limit changed alone: not taken");
    check(live(loader(0x1008, 0x2000, 0x200)) == kStock, "the count offset changed alone: not taken");
    check(live(loader(0x2000, 0x2000, 0x400)) == kStock, "no room for the count before the next list: not taken");
    check(live(loader(0x2004, 0x2000, 0x400)) == kStock, "a stride that is no multiple of 8: not taken");
    check(live(loader(0x2008, 0x2000, 0)) == kStock, "a limit of 0: not taken");
    check(live(loader(0x200008, 0x200000, 0x10000)) == kStock, "a limit past the u16 count: not taken");

    auto hooked = loader(0x2008, 0x2000, 0x400);
    const uint8_t jump[] = {0xE9, 0x11, 0x22, 0x33, 0x44};
    std::memcpy(hooked.data(), jump, sizeof jump);
    check(live(hooked) == kLonger, "a hook's jump at the function's start changes nothing");

    // only the game's own loader, numbers and start, counts as untouched
    check(live(loader(0x1008, 0x1000, 0x200)).untouched, "the unmodified game: untouched");
    check(!live(loader(0x2008, 0x2000, 0x400)).untouched && !live(loader(0x1010, 0x1000, 0x200)).untouched,
          "a mod's numbers: not untouched");
    check(!live(loader(0x1008, 0x2000, 0x400)).untouched && !live(loader(0x1008, 0x1000, 0x200), false).untouched,
          "numbers that could not be taken: not untouched");
    auto replaced = loader(0x1008, 0x1000, 0x200);
    std::memcpy(replaced.data(), jump, sizeof jump);
    check(live(replaced) == kStock && !live(replaced).untouched, "a jump at the start of the game's loader: not untouched");

    check(live(loader(0x2008, 0x2000, 0x400), false) == kStock, "unreadable code: the record's numbers");
    check(rl::live(0, kStock, [](uintptr_t, void*, size_t) { return true; }) == kStock, "no such symbol: the record's numbers");
    check(live(std::vector<uint8_t>(rl::kCodeBytes, 0xCC)) == kStock, "no instruction like these: the record's numbers");
    auto one_only = loader(0x2008, 0x2000, 0x400);
    std::memset(one_only.data() + 0x1b7, 0xCC, 11);
    check(live(one_only) == kStock, "one of the two instructions gone: the record's numbers");
    auto twice = loader(0x2008, 0x2000, 0x400);
    std::memcpy(twice.data() + 0x100, twice.data() + 0x1b7, 11);
    check(live(twice) == kStock, "an instruction found twice: the record's numbers");

    check(rl::changed_line(kLonger, kStock) ==
              "the recipe list per workshop holds 1024 here instead of 512 (another mod changed it); Kiln follows",
          "the log line");
    check(rl::changed_line(rl::Sizes{0x1010, 0x1000, 0x200}, kStock).find("takes 4112 bytes here instead of 4104") !=
              std::string::npos,
          "the log line when only the spacing differs");
}

// ------------------------------------------------------------------------------------------------ the lists ----
// Recipe records, from a 64 KiB boundary on: an address's low bits are what a wrong count offset reads.
uint8_t pool_memory[0x30000];
uint8_t* const pool = reinterpret_cast<uint8_t*>((reinterpret_cast<uintptr_t>(pool_memory) + 0xffff) & ~uintptr_t{0xffff});
constexpr size_t kPool = 0x20000;

// Recipe `i`, at an address whose low 16 bits are over any stock limit; number 512 at one that ends in 0008.
uint64_t recipe(uint32_t i, uint32_t workshop) {
    uint8_t* at = i == 512 ? pool + 0x10008 : pool + 0x1000 + i * 0x40;
    std::memcpy(at + 0x24, &workshop, 4);
    return reinterpret_cast<uint64_t>(at);
}

constexpr uint32_t kBig = 0x1000, kTwo = 0x2001, kThree = 0x3002, kFour = 0x4003;  // map slots 0..3

// A workshop map of 8 slots with lists `sizes.stride` apart, filled as the game fills it.
struct Game {
    rl::Sizes sizes;
    uint64_t bits[1]{};
    uint32_t keys[8]{};
    std::vector<uint8_t> lists;
    uint32_t next = 0;

    explicit Game(const rl::Sizes& s) : sizes(s), lists(static_cast<size_t>(s.stride) * 8, 0) {}
    uint8_t* at(uint32_t workshop) { return lists.data() + (workshop & 7) * static_cast<size_t>(sizes.stride); }
    void add_workshop(uint32_t workshop, uint32_t n) {
        bits[0] |= 1ull << (workshop & 7);
        keys[workshop & 7] = workshop;
        for (uint32_t i = 0; i < n; ++i) {
            const uint64_t r = recipe(next++, workshop);
            std::memcpy(at(workshop) + i * 8, &r, 8);
        }
        set_count(workshop, static_cast<uint16_t>(n));
    }
    void set_count(uint32_t workshop, uint16_t n) { std::memcpy(at(workshop) + sizes.count, &n, 2); }
    uint16_t count(uint32_t workshop) {
        uint16_t n = 0;
        std::memcpy(&n, at(workshop) + sizes.count, 2);
        return n;
    }
    uint64_t entry(uint32_t workshop, uint32_t i) {
        uint64_t r = 0;
        std::memcpy(&r, at(workshop) + i * 8, 8);
        return r;
    }
    // `workshop`'s list as Kiln sees it with `with` as the numbers
    rl::List list(uint32_t workshop, const rl::Sizes& with) {
        return {reinterpret_cast<uintptr_t>(lists.data()) + (workshop & 7) * static_cast<uintptr_t>(with.stride),
                workshop, 0x24, with,
                {reinterpret_cast<uintptr_t>(bits), reinterpret_cast<uintptr_t>(keys),
                 reinterpret_cast<uintptr_t>(lists.data()), 8}};
    }
    rl::List list(uint32_t workshop) { return list(workshop, sizes); }

    // guarded reads and writes: only this map's memory and the recipe records
    bool inside(uintptr_t a, size_t n) const {
        const std::pair<const void*, size_t> mine[] = {{bits, sizeof bits}, {keys, sizeof keys},
                                                       {lists.data(), lists.size()}, {pool, kPool}};
        for (const auto& [p, len] : mine) {
            const auto base = reinterpret_cast<uintptr_t>(p);
            if (a >= base && n <= len && a - base <= len - n) return true;
        }
        return false;
    }
    bool read(uintptr_t a, void* out, size_t n) const {
        if (!inside(a, n)) return false;
        std::memcpy(out, reinterpret_cast<const void*>(a), n);
        return true;
    }
    bool put64(uintptr_t a, uint64_t v) {
        if (!inside(a, 8)) return false;
        std::memcpy(reinterpret_cast<void*>(a), &v, 8);
        return true;
    }
    bool put16(uintptr_t a, uint16_t v) {
        if (!inside(a, 2)) return false;
        std::memcpy(reinterpret_cast<void*>(a), &v, 2);
        return true;
    }
};

Game filled(const rl::Sizes& sizes, uint32_t in_big) {
    Game g(sizes);
    g.add_workshop(kBig, in_big);
    g.add_workshop(kTwo, 3);
    g.add_workshop(kThree, 2);
    g.add_workshop(kFour, 1);
    return g;
}

void writes(const rl::Sizes& sizes, uint32_t in_big) {
    Game g = filled(sizes, in_big);
    std::string why;
    const uint64_t added = recipe(900, kTwo);
    const uint64_t big_last = g.entry(kBig, in_big - 1);
    check(rl::checks_out(g, g.list(kBig)) && rl::checks_out(g, g.list(kTwo)), "the game's own lists check out");
    check(rl::add(g, g.list(kTwo), added, &why) == 1 && g.count(kTwo) == 4 && g.entry(kTwo, 3) == added, "add: appended");
    check(rl::add(g, g.list(kTwo), added, &why) == 2 && g.count(kTwo) == 4, "add: already there");
    check(rl::add(g, g.list(kBig), added, &why) == 1 && g.count(kBig) == in_big + 1 && g.entry(kBig, in_big) == added &&
              g.entry(kBig, in_big - 1) == big_last,
          "add: appended past the others of a long list");
    const uint64_t second = g.entry(kBig, 1), third = g.entry(kBig, 2), another = recipe(901, kBig);
    check(rl::swap(g, g.list(kBig), second, another, &why) && g.entry(kBig, 1) == another && g.count(kBig) == in_big + 1,
          "swap: replaced in place");
    check(rl::swap(g, g.list(kBig), another, 0, &why) && g.entry(kBig, 1) == third && g.count(kBig) == in_big &&
              g.entry(kBig, in_big) == 0,
          "swap: taken out, the rest moved down");
    check(!rl::swap(g, g.list(kBig), another, 0, &why), "swap: not there any more");
    check(g.count(kThree) == 2 && g.count(kFour) == 1, "the other lists are as they were");

    g.set_count(kThree, static_cast<uint16_t>(sizes.max));
    check(rl::add(g, g.list(kThree), added, &why) == 0 &&
              why == "the workshop list is full (" + std::to_string(sizes.max) + ")",
          "a full list says so");
    g.set_count(kThree, static_cast<uint16_t>(sizes.max + 1));
    check(rl::add(g, g.list(kThree), added, &why) == 0 && why == rl::kUnreadable && !rl::checks_out(g, g.list(kThree)),
          "a count over the limit: refused");

    // an empty list (ws_create's, or one hiding emptied), and a list another mod put other workshops' recipes into
    Game e = filled(sizes, in_big);
    e.set_count(kFour, 0);
    check(rl::add(e, e.list(kFour), added, &why) == 1 && e.count(kFour) == 1, "an empty list in a map that reads right");
    Game f = filled(sizes, in_big);
    const uint64_t foreign = recipe(902, 0x7777);
    for (const uint32_t at : {0u, 2u}) {
        std::memcpy(f.at(kTwo) + at * 8, &foreign, 8);
    }
    check(rl::add(f, f.list(kTwo), added, &why) == 1 && f.count(kTwo) == 4,
          "other workshops' recipes first and last in one list: the map reads right, so it is taken");
}

// A mod that puts other workshops' recipes in front of every list: each still ends with its own.
void foreign_first() {
    Game g = filled(kLonger, 700);
    const uint64_t foreign = recipe(902, 0x7777), added = recipe(900, kTwo);
    for (const uint32_t w : {kBig, kTwo, kThree}) std::memcpy(g.at(w), &foreign, 8);
    std::string why;
    check(rl::layout_holds(g, g.list(kTwo)), "other workshops' recipes first in nearly every list: the map reads right");
    check(rl::add(g, g.list(kTwo), added, &why) == 1 && g.count(kTwo) == 4 && g.entry(kTwo, 3) == added, "and takes a recipe");
}

// The unmodified game: exactly what Kiln did before the check, whatever the lists hold. This map would not pass it: every
// list holds another workshop's recipe alone, one is empty, one has a count past the limit.
void untouched() {
    const rl::Sizes sizes = live(loader(0x1008, 0x1000, 0x200));
    Game g(kStock);
    const uint64_t foreign = recipe(902, 0x7777), added = recipe(900, kTwo);
    for (const uint32_t w : {kBig, kTwo, kThree, kFour}) {
        g.add_workshop(w, 1);
        std::memcpy(g.at(w), &foreign, 8);
    }
    g.set_count(kThree, 0);
    g.set_count(kFour, 0x201);
    std::string why;
    check(!rl::layout_holds(g, g.list(kTwo)) && !rl::checks_out(g, g.list(kTwo)), "a map the check would refuse");
    check(rl::layout_holds(g, g.list(kTwo, sizes)) && rl::checks_out(g, g.list(kTwo, sizes)), "is not checked on the unmodified game");
    check(rl::add(g, g.list(kTwo, sizes), added, &why) == 1 && g.count(kTwo) == 2 && g.entry(kTwo, 1) == added, "add: appended");
    check(rl::add(g, g.list(kTwo, sizes), added, &why) == 2, "add: already there");
    check(rl::add(g, g.list(kThree, sizes), added, &why) == 1 && g.count(kThree) == 1, "add: into the empty list");
    check(rl::swap(g, g.list(kTwo, sizes), foreign, 0, &why) && g.count(kTwo) == 1 && g.entry(kTwo, 0) == added &&
              g.entry(kTwo, 1) == 0,
          "swap: taken out");
    check(why.empty() && rl::add(g, g.list(kFour, sizes), added, &why) == 0 && why == "the workshop list is full (513)",
          "a count past the limit: the same words as before");
}

// Numbers that aren't the game's: nothing may be written, byte for byte.
void refusals() {
    Game g = filled(kLonger, 700);
    const std::vector<uint8_t> before = g.lists;
    std::string why;
    const uint64_t added = recipe(900, kTwo), there = g.entry(kBig, 5);
    // the record's numbers over the longer lists (a mod Kiln can't read the numbers of). The first list is at the right
    // place under any numbers; its "count" is half of entry 512's address, here 8, and entries 0..7 are its own.
    for (const uint32_t w : {kBig, kTwo, kThree, kFour}) {
        why.clear();
        check(!rl::checks_out(g, g.list(w, kStock)), "a list read with the wrong numbers does not check out");
        check(rl::add(g, g.list(w, kStock), added, &why) == 0 && why == rl::kUnreadable, "add refuses, and says why");
        why.clear();
        check(!rl::swap(g, g.list(w, kStock), there, 0, &why), "swap refuses");
    }
    check(!rl::layout_holds(g, g.list(kBig, kStock)), "the map does not read right");
    check(g.lists == before, "not one byte changed");

    // the first list alone reads as its own (no other list to speak against it): still refused
    Game alone(kLonger);
    alone.add_workshop(kBig, 700);
    const std::vector<uint8_t> only = alone.lists;
    check(rl::checks_out(alone, alone.list(kBig)), "the same list with the right numbers checks out");
    check(rl::add(alone, alone.list(kBig, kStock), added, &why) == 0 && alone.lists == only,
          "one list that reads right is not enough");

    // and the other way round: longer numbers over the game's own lists
    Game s = filled(kStock, 500);
    const std::vector<uint8_t> stock = s.lists;
    for (const uint32_t w : {kTwo, kThree, kFour})
        check(rl::add(s, s.list(w, kLonger), added, &why) == 0, "longer numbers over the game's own lists: refused");
    check(s.lists == stock, "not one byte changed");
}
}  // namespace

int main() {
    numbers();
    writes(kStock, 510);
    writes(kLonger, 700);
    foreign_first();
    untouched();
    refusals();
    std::printf(failures ? "recipe-list-test: %d FAILED\n" : "recipe-list-test: all passed\n", failures);
    return failures ? 1 : 0;
}
