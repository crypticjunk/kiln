// SPDX-License-Identifier: MIT
// Host unit tests for kiln.npcspeech's creature speech bubbles (creature_bubble_core.h, 1.0, kiln#426).
#include <cassert>
#include <cmath>
#include <cstdio>

#include "creature_bubble_core.h"

namespace cb = npcspeech::creature_bubble;

namespace {

void test_text_catalog_localization() {
    cb::TextCatalog cat;
    assert(cat.set(10u, R"({"en":"Charge!","de":"Angriff!","*":"Fallback"})"));
    assert(cat.resolve(10u, "de-de") == "Angriff!");
    assert(cat.resolve(10u, "DE_DE") == "Angriff!");
    assert(cat.resolve(10u, "de") == "Angriff!");
    assert(cat.resolve(10u, "en-us") == "Charge!");
    assert(cat.resolve(10u, "fr-fr") == "Charge!");  // falls back to en before *

    assert(cat.set(11u, R"({"fr":"Salut","*":"Default"})"));
    assert(cat.resolve(11u, "fr-fr") == "Salut");
    assert(cat.resolve(11u, "es-es") == "Default");  // no en -> falls back to *

    assert(cat.set(12u, R"("Plain string")"));
    assert(cat.resolve(12u, "en-us") == "Plain string");

    assert(!cat.set(13u, "not-json"));
    assert(cat.resolve(99u, "en-us").empty());
}

void test_distance_and_head_height() {
    assert(std::fabs(cb::distance_alpha(0.0f) - 1.0f) < 1e-4f);
    assert(std::fabs(cb::distance_alpha(8.0f) - 1.0f) < 1e-4f);
    assert(std::fabs(cb::distance_alpha(9.0f) - 0.5f) < 1e-4f);
    assert(cb::distance_alpha(10.0f) == 0.0f);
    assert(cb::distance_alpha(15.0f) == 0.0f);

    assert(std::fabs(cb::head_height_for_scale(1.0f) - cb::kDefaultHeadHeightMeters) < 1e-4f);
    assert(cb::head_height_for_scale(0.1f) == cb::kMinHeadHeightMeters);
    assert(cb::head_height_for_scale(10.0f) == cb::kMaxHeadHeightMeters);
}

void test_layout_and_wrapping() {
    auto measure = [](std::string_view s, float size, float& w, float& h) {
        w = static_cast<float>(s.size()) * (size * 0.55f);
        h = size;
    };
    const auto g = cb::layout_bubble(
        "The Vukah chieftain roars across the valley and calls for reinforcements!", 960.0f, 500.0f, 1920.0f, 1080.0f,
        measure);
    assert(g.lines.size() >= 2);
    assert(g.x0 >= 0.0f && g.x1 <= 1920.0f);
    assert(g.y0 >= 0.0f && g.y1 < 500.0f);
    assert(g.tail_tip_y > g.y1);
    assert(g.tail_tip_x >= g.x0 && g.tail_tip_x <= g.x1);

    // Clamping near left viewport edge keeps bubble inside viewport
    const auto edge = cb::layout_bubble("Short", 5.0f, 300.0f, 1920.0f, 1080.0f, measure);
    assert(edge.x0 >= cb::kBaseViewportMargin - 1e-3f);
    assert(edge.tail_tip_x >= edge.x0);
}

void test_store_lifecycle_fade_and_native_exclusion() {
    cb::CreatureBubbleStore store;
    assert(!store.has_work());

    // Hostile creature 501 says a line for 4000 ms
    store.say(501u, 10u, 4000u, 1000u);
    assert(store.has_work());
    auto to_track = store.entities_to_track(1000u);
    assert(to_track.size() == 1 && to_track[0] == 501u);

    const double pos[3] = {10.0, 20.0, 30.0};
    store.update_entity(501u, false, true, pos, 2.15f);

    // Viewer 5 m away -> visible and fades in smoothly
    const double viewer_near[3] = {15.0, 22.15, 30.0};
    auto draws = store.collect_draws(1050u, 0.05f, viewer_near);
    assert(draws.size() == 1);
    assert(draws[0].entity == 501u && draws[0].tag == 10u);
    assert(std::fabs(draws[0].alpha - 0.5f) < 1e-3f);
    assert(std::fabs(draws[0].world_pos[1] - 22.15) < 1e-6);

    draws = store.collect_draws(1150u, 0.1f, viewer_near);
    assert(draws.size() == 1 && std::fabs(draws[0].alpha - 1.0f) < 1e-3f);

    // Viewer 12 m away -> out of NPC bubble range (10 m)
    const double viewer_far[3] = {22.0, 22.15, 30.0};
    draws = store.collect_draws(1200u, 0.05f, viewer_far);
    assert(draws.empty());

    // Expire past 5000 ms -> fades out smoothly and prunes
    draws = store.collect_draws(5050u, 0.05f, viewer_near);
    assert(draws.size() == 1 && draws[0].alpha < 0.6f);
    draws = store.collect_draws(5200u, 0.1f, viewer_near);
    assert(draws.empty());
    assert(!store.has_work());

    // Friendly NPC marked native -> never draws overlay bubble
    store.say(77u, 10u, 4000u, 6000u);
    store.mark_native_npc(77u);
    assert(!store.has_work());
    store.say(77u, 10u, 4000u, 6100u);
    assert(!store.has_work());

    // StopSaying fades out cleanly
    store.say(502u, 10u, 5000u, 7000u);
    store.update_entity(502u, false, true, pos, 2.0f);
    draws = store.collect_draws(7100u, 0.2f, viewer_near);
    assert(draws.size() == 1);
    store.say(502u, 0u, 0u, 7150u);
    draws = store.collect_draws(7300u, 0.2f, viewer_near);
    assert(draws.empty() && !store.has_work());
}

}  // namespace

int main() {
    test_text_catalog_localization();
    test_distance_and_head_height();
    test_layout_and_wrapping();
    test_store_lifecycle_fade_and_native_exclusion();
    std::printf("creature_bubble_test: PASS\n");
    return 0;
}
