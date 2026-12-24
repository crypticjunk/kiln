// SPDX-License-Identifier: MIT
// Host unit tests for custom hit-shape damage scaling and KilnCombatEvent metadata (hit_shape_damage.h).
#include <cmath>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <limits>

#include "../hit_shape_damage.h"

namespace {

int g_checks = 0;

void check(bool cond, const char* msg) {
    ++g_checks;
    if (!cond) {
        std::fprintf(stderr, "FAIL: %s\n", msg);
        std::abort();
    }
}

void test_abi_layout() {
    static_assert(sizeof(KilnCombatEvent) == 224, "KilnCombatEvent must be 224 bytes");
    static_assert(offsetof(KilnCombatEvent, hit_shape_damage_factor) == 152);
    static_assert(offsetof(KilnCombatEvent, hit_shape_present) == 156);
    static_assert(offsetof(KilnCombatEvent, hit_shape_name) == 160);
    static_assert(sizeof(KilnHitShapeHitInfo) == 80);
    check(sizeof(KilnCombatEvent) == 224, "KilnCombatEvent 224B");
}

void test_apply_factor() {
    bool zh = false;
    // Default 1.0 passes damage unchanged
    check(kc::hitshape::apply_factor(-100, 1.0f, &zh) == -100 && !zh, "1.0x unchanged");
    // Weakspot 2.0x and custom 10.0x (no artificial balance cap)
    check(kc::hitshape::apply_factor(-100, 2.0f, &zh) == -200 && !zh, "2.0x doubles damage");
    check(kc::hitshape::apply_factor(-100, 10.0f, &zh) == -1000 && !zh, "10.0x uncapped");
    // Armored shell 0.25x
    check(kc::hitshape::apply_factor(-100, 0.25f, &zh) == -25 && !zh, "0.25x quarters damage");
    // Rounding: half-away-from-zero (std::llround) matching engine's Sum
    check(kc::hitshape::apply_factor(-1, 0.5f, &zh) == -1 && !zh, "-1 * 0.5 rounds to -1");
    check(kc::hitshape::apply_factor(-3, 0.5f, &zh) == -2 && !zh, "-3 * 0.5 rounds to -2");
    check(kc::hitshape::apply_factor(-1, 0.49f, &zh) == 0 && zh, "-1 * 0.49 rounds to 0 and flags zeroed_hurt");
    // Rounding tiny damage with 0.25x rounds to 0 and flags zeroed_hurt
    check(kc::hitshape::apply_factor(-1, 0.25f, &zh) == 0 && zh, "-1 * 0.25 rounds to 0 and flags zeroed_hurt");
    // Zero damage factor sets health_change to 0 AND sets zeroed_hurt so EntityHurtEvent still fires
    check(kc::hitshape::apply_factor(-100, 0.0f, &zh) == 0 && zh, "0.0x zeroes damage and flags zeroed_hurt");
    // Heals (positive health_change) and zero hits pass through unaffected
    check(kc::hitshape::apply_factor(50, 2.0f, &zh) == 50 && !zh, "heal unaffected by 2.0x");
    check(kc::hitshape::apply_factor(50, 0.0f, &zh) == 50 && !zh, "heal unaffected by 0.0x");
    check(kc::hitshape::apply_factor(0, 2.0f, &zh) == 0 && !zh, "zero hit unaffected");
    // Negative / NaN / Inf factors treated safely as no-op
    check(kc::hitshape::apply_factor(-100, -2.0f, &zh) == -100 && !zh, "negative factor ignored");
    check(kc::hitshape::apply_factor(-100, std::numeric_limits<float>::quiet_NaN(), &zh) == -100 && !zh, "NaN ignored");
    check(kc::hitshape::apply_factor(-100, std::numeric_limits<float>::infinity(), &zh) == -100 && !zh, "Inf ignored");
    // Huge multiplier clamps safely without UB/overflow
    const int32_t clamped = kc::hitshape::apply_factor(-1000000, 1e9f, &zh);
    check(clamped == std::numeric_limits<int32_t>::min() + 1 && !zh, "overflow clamps cleanly");
}

void test_populate_event() {
    KilnCombatEvent ev{};
    kc::hitshape::populate_event(ev, nullptr);
    check(ev.hit_shape_present == 0 && ev.hit_shape_damage_factor == 1.0f && ev.hit_shape_name[0] == '\0',
          "null info clears fields and defaults factor to 1");

    KilnHitShapeHitInfo info{};
    info.size = sizeof info;
    info.found = 1;
    info.damage_factor = 0.25f;
    std::strcpy(info.name, "carapace_shell");
    kc::hitshape::populate_event(ev, &info);
    check(ev.hit_shape_present == 1 && ev.hit_shape_damage_factor == 0.25f &&
              std::strcmp(ev.hit_shape_name, "carapace_shell") == 0,
          "named hit shape populated");

    // Unnamed hit shape with custom factor
    info.name[0] = '\0';
    info.damage_factor = 3.5f;
    kc::hitshape::populate_event(ev, &info);
    check(ev.hit_shape_present == 1 && ev.hit_shape_damage_factor == 3.5f && ev.hit_shape_name[0] == '\0',
          "unnamed hit shape keeps factor and empty name");

    // 0.0 factor preserved
    info.damage_factor = 0.0f;
    std::strcpy(info.name, "shield_claw");
    kc::hitshape::populate_event(ev, &info);
    check(ev.hit_shape_present == 1 && ev.hit_shape_damage_factor == 0.0f &&
              std::strcmp(ev.hit_shape_name, "shield_claw") == 0,
          "0.0 factor preserved");
}

void test_active_propagated_lookup() {
    kc::hitshape::ActiveShapes active;
    KilnHitShapeHitInfo shell{};
    shell.size = sizeof shell;
    shell.found = 1;
    shell.damage_factor = 0.25f;
    std::strcpy(shell.name, "shell");

    KilnHitShapeHitInfo head{};
    head.size = sizeof head;
    head.found = 1;
    head.damage_factor = 2.0f;
    std::strcpy(head.name, "head");

    const uint64_t group = (uint64_t{400} << 32) | 99u;
    kc::hitshape::stage_active(active, group, -25, shell);
    kc::hitshape::stage_active(active, group, -200, head);
    // Smaller later hit on same impact group must not overwrite the larger winning hit
    kc::hitshape::stage_active(active, group, -10, shell);

    // Propagated applyHit on root creature (target overwritten to root -> populate_event(nullptr) left hit_shape_present == 0)
    KilnCombatEvent dev{};
    kc::hitshape::populate_event(dev, nullptr);
    kc::hitshape::attach_active(active, group, dev);
    check(dev.hit_shape_present == 1 && dev.hit_shape_damage_factor == 2.0f &&
              std::strcmp(dev.hit_shape_name, "head") == 0,
          "propagated DAMAGED event recovers winning hit shape by group");

    // Equal-damage tie (e.g. after EntityHurtEvent hook equalized a multi-part group and leader was released first):
    // FIRST staged record MUST win (strict >, matching impact_hit_conclusion's jge keep).
    kc::hitshape::ActiveShapes tie_active;
    const uint64_t tie_group = (uint64_t{401} << 32) | 100u;
    kc::hitshape::stage_active(tie_active, tie_group, -150, head);
    kc::hitshape::stage_active(tie_active, tie_group, -150, shell);
    KilnCombatEvent tie_dev{};
    kc::hitshape::populate_event(tie_dev, nullptr);
    kc::hitshape::attach_active(tie_active, tie_group, tie_dev);
    check(tie_dev.hit_shape_present == 1 && tie_dev.hit_shape_damage_factor == 2.0f &&
              std::strcmp(tie_dev.hit_shape_name, "head") == 0,
          "equal-magnitude tie keeps first staged shape (head), matching game conclusion");
}

}  // namespace

int main() {
    test_abi_layout();
    test_apply_factor();
    test_populate_event();
    test_active_propagated_lookup();
    std::printf("hit-shape-damage-test: %d checks passed, 0 failed\n", g_checks);
    return 0;
}
