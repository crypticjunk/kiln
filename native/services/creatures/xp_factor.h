// SPDX-License-Identifier: MIT
// kiln.creatures' hold on a creature's XP factor (ExperienceSource.xpMod; since 0.2.0-dev.33.31). The game multiplies it
// into the experience of a kill and turns the product into a signed 32-bit number (sigdb set/CombatXp): a product of
// 2^31 or more, an infinity or NaN comes out as 0x80000000, and a negative one is added to the player's unsigned
// experience as billions. With the game's own numbers the rest of the product is at most 190 (xpSeedEnemy 50 x
// levelDifferenceXpModMax 1.9 x 2, the largest combat experience setting; a group only lowers it), so a factor up to
// 11,302,545 fits; Kiln holds it at the round number below. One kill at a tenth of it already passes the level cap.
// No Windows header: tests/xp_factor_test.cpp runs it on Linux.
#pragma once

namespace kcr {

inline constexpr double kMaxXpFactor = 10000000.0;

// 0 to kMaxXpFactor unchanged; above it (infinity too) kMaxXpFactor; a negative number or NaN 0
inline double hold_xp_factor(double factor) {
    if (!(factor >= 0.0)) return 0.0;
    return factor > kMaxXpFactor ? kMaxXpFactor : factor;
}

}  // namespace kcr
