// SPDX-License-Identifier: MIT
// kiln.creatures' hold on a creature's XP factor (xp_factor.h, since 0.2.0-dev.33.31): what a mod asks for reaches the game
// unchanged as long as one kill's experience fits the game's signed 32-bit number, and nothing past that does.
#include <cmath>
#include <cstdio>
#include <cstring>
#include <initializer_list>
#include <limits>

#include "../xp_factor.h"

namespace {
int failed = 0, passed = 0;
void check(bool ok, const char* what) {
    std::printf("%s %s\n", ok ? "PASS" : "FAIL", what);
    ok ? ++passed : ++failed;
}

bool same_bits(double a, double b) { return std::memcmp(&a, &b, sizeof a) == 0; }

// the game's formula (sigdb set/CombatXp) for one player at its own largest numbers: the base, the level factor, the
// world's combat experience setting; in float as the game does it
float largest_kill(double factor) { return 50.0f * static_cast<float>(factor) * 1.9f * 2.0f + 0.5f; }
}  // namespace

int main() {
    using kcr::hold_xp_factor;
    bool unchanged = true;
    for (double f : {0.0, 1e-30, 0.1, 0.5, 1.0, static_cast<double>(1.3f), 2.5, 100.0, 1000.0, 123456.75, 1e6, 1e7})
        unchanged = unchanged && same_bits(hold_xp_factor(f), f);
    check(unchanged, "a factor from 0 to 10,000,000 is unchanged, bit for bit");

    const double inf = std::numeric_limits<double>::infinity();
    bool held = true;
    for (double f : {10000001.0, 1e9, static_cast<double>(std::numeric_limits<float>::max()), 1e300, inf})
        held = held && hold_xp_factor(f) == 1e7;
    check(held, "a factor past it is held at 10,000,000, infinity too");

    bool zero = true;
    for (double f : {-1e-30, -1.0, -1e300, -inf, std::numeric_limits<double>::quiet_NaN()})
        zero = zero && hold_xp_factor(f) == 0.0;
    check(zero, "a negative factor or NaN is 0");

    const float limit = 2147483648.0f;  // 2^31: from here on the conversion gives 0x80000000
    check(largest_kill(hold_xp_factor(inf)) < limit, "one kill at the held factor and the game's largest numbers fits 31 bits");
    check(largest_kill(1e9) >= limit, "one kill at 1,000,000,000 would not (what the hold is for)");

    std::printf("xp-factor-test: %d passed, %d failed\n", passed, failed);
    return failed ? 1 : 0;
}
