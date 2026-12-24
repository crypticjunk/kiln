// SPDX-License-Identifier: MIT
// Near memory for host tests that write into what they are given: the real allocator (../nearmem.cpp) over real memory
// mapped at chosen places. Its address space is made up: nothing is free in it but the pieces the test hands it, as
// Kiln's pieces in a running game can lie 3.5 GB apart with nothing free between them.
#pragma once
#include <sys/mman.h>

#include <cstdio>
#include <utility>
#include <vector>

#include "../nearmem.cpp"

namespace fake {

// The layout of a Windows start that failed (33.30, lab 67), from the game's data: a piece of Kiln's above it and one
// below it, 3.5 GB apart, both in 32-bit reach of the data and neither of the other. The lower one is the nearer.
constexpr uintptr_t kGameData = 0x200000000000;  // any place the host leaves free (clear of the sanitizers' own)
constexpr uintptr_t kAbove = 0x75A40000;         // kGameData + kAbove
constexpr uintptr_t kBelow = 0x6A5C0000;         // kGameData - kBelow

struct NoSpace final : kc::nearmem::Space {
    kc::nearmem::Limits limits() override { return {}; }
    bool query(uintptr_t, kc::nearmem::Region*) override { return false; }
    uintptr_t reserve(uintptr_t, uintptr_t) override { return 0; }
    bool commit(uintptr_t, uintptr_t) override { return false; }
    uintptr_t front(uintptr_t) override { return 0; }
    uint64_t now_us() override { return 0; }
};

class RealNear {
public:
    RealNear() = default;
    RealNear(const RealNear&) = delete;
    RealNear& operator=(const RealNear&) = delete;
    ~RealNear() {
        for (const auto& [at, n] : mapped_) munmap(reinterpret_cast<void*>(at), n);
    }
    // Real read-write memory (zeroed) at `at`, 64 KB aligned. False when the host has something there already: the case cannot
    // run on this host, which is no fault of the code. The line says so, the case returns.
    bool map(uintptr_t at, size_t n) {
        void* p = mmap(reinterpret_cast<void*>(at), n, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE, -1, 0);
        if (p != reinterpret_cast<void*>(at)) {
            if (p != MAP_FAILED) munmap(p, n);
            std::printf("SKIPPED, not tested here: a case about where near memory lands needs %zu bytes at %p, which this host does not give\n", n,
                        reinterpret_cast<void*>(at));
            return false;
        }
        mapped_.emplace_back(at, n);
        return true;
    }
    // Mapped memory that is the allocator's to hand out: a piece of Kiln's with room.
    void piece(uintptr_t at, size_t n) { memory_.add(at, n); }
    bool map_piece(uintptr_t at, size_t n) {
        if (!map(at, n)) return false;
        piece(at, n);
        return true;
    }
    void* alloc(uintptr_t target, size_t n) { return reinterpret_cast<void*>(memory_.alloc(target, n)); }
    void* between(uintptr_t target, uintptr_t lo, uintptr_t hi, size_t n) {
        return reinterpret_cast<void*>(memory_.alloc_between(target, lo, hi, n));
    }

private:
    NoSpace space_;
    kc::nearmem::NearMemory memory_{space_, {}, {}};
    std::vector<std::pair<uintptr_t, size_t>> mapped_;
};

// Whether a signed 32-bit offset at `field` can hold the way to `target`.
inline bool rel32_holds(uintptr_t field, uintptr_t target) {
    const int64_t d = static_cast<int64_t>(target) - static_cast<int64_t>(field);
    return d >= INT32_MIN && d <= INT32_MAX;
}

}  // namespace fake
