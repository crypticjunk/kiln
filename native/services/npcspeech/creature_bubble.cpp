// SPDX-License-Identifier: MIT
// gate: binder creatureState (client-side creature speech bubbles: reads client RenderTransform and DynamicNpcDialog via kiln.gate.functions; draws via kiln.render)
// Client-side speech bubbles for non-NPC creatures (1.0, kiln#426):
//   - Friendly NPCs (DynamicNpcDialog) continue through the game's own NpcBubble/BubbleDraw.
//   - Non-NPC creatures (hostile or calm) receiving Npcs.Say are tracked on the client world via RenderTransform
//     (reflected by name from kiln.types, read via kiln.gate.functions world::getComponent under SEH) and rendered
//     in the game's speech-bubble style via kiln.render when in-game and within NPC bubble range (10 m).
//   - Idle cost is zero: client Post exits on one atomic check and overlay frames are acquired only while at least
//     one creature bubble is active or fading out.
#include <windows.h>

#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <string>
#include <string_view>
#include <vector>

#include "creature_bubble_core.h"
#include "game_functions/world.g.h"
#include "kiln_api.h"
#include "services/kiln_content.h"
#include "services/kiln_render.h"
#include "services/kiln_types.h"
#include "services/kiln_ui.h"

namespace npcspeech {

namespace {

namespace gf = kiln::gate::functions;
namespace cb = npcspeech::creature_bubble;

const KilnApi* g_api = nullptr;
KilnOwner g_owner = 0;

const KilnUiApi* g_ui = nullptr;
const KilnRenderApi* g_render = nullptr;
const KilnContentApi* g_content = nullptr;

KilnHandle g_h_post = 0;
KilnHandle g_h_world = 0;
KilnHandle g_h_frame = 0;
KilnHandle g_h_frame_hold = 0;
std::mutex g_hold_mu;

cb::TextCatalog g_texts;
cb::CreatureBubbleStore g_store;

struct ReflectedTransformLayout {
    uint32_t render_transform_hash = 0;
    uint32_t render_transform_size = 0;
    uint32_t pos_x_offset = 0;
    uint32_t pos_y_offset = 0;
    uint32_t pos_z_offset = 0;
    uint32_t scale_offset = 0;
    uint32_t dynamic_npc_dialog_hash = 0;
    bool ok = false;
} g_tlay;

std::atomic<bool> g_ready{false};
std::atomic<bool> g_faulted{false};

KilnStr S(const char* s) { return KilnStr{s, std::strlen(s)}; }

struct ComponentSlice {
    const void* data;
    uint64_t size;
};

// Reflects RenderTransform (hash, size, transform.position.{x,y,z} s64, transform.scale 3x f32) and DynamicNpcDialog
// hash by name from kiln.types (zero hardcoded offsets, sizes, or hashes).
bool reflect_transform_layout(const KilnTypesApi* T, ReflectedTransformLayout& out) {
    out = {};
    if (!T || !T->type_by_name || !T->type_info || !T->type_field) return false;

    auto get_info = [&](const KilnType* ty, KilnTypeInfo& ti) -> bool {
        ti = {};
        ti.size = sizeof ti;
        return ty && T->type_info(ty, &ti) == KILN_OK;
    };
    auto unwrap = [&](const KilnType* ty) -> const KilnType* {
        for (int i = 0; ty && i < 8; ++i) {
            KilnTypeInfo ti{};
            if (!get_info(ty, ti) || ti.kind != KILN_TYPE_TYPEDEF || !ti.inner) return ty;
            ty = ti.inner;
        }
        return ty;
    };
    auto find_field = [&](const KilnType* ty, std::string_view name, const KilnType*& ftype, uint64_t& foff) -> bool {
        for (int depth = 0; ty && depth < 16; ++depth) {
            ty = unwrap(ty);
            KilnTypeInfo ti{};
            if (!get_info(ty, ti)) return false;
            for (uint32_t i = 0; i < ti.field_count; ++i) {
                KilnTypeField f{};
                if (T->type_field(ty, i, &f) == KILN_OK && f.name.ptr &&
                    std::string_view(f.name.ptr, f.name.len) == name) {
                    ftype = f.type;
                    foff = f.offset;
                    return true;
                }
            }
            if (ti.kind != KILN_TYPE_STRUCT) return false;
            ty = ti.inner;
        }
        return false;
    };

    const KilnType* rt = T->type_by_name(S("keen::ecs::RenderTransform"));
    KilnTypeInfo rti{};
    if (!get_info(rt, rti) || !rti.hash || rti.type_size < 56 || rti.type_size > 1024) return false;

    const KilnType* wt = nullptr;
    uint64_t wt_off = 0;
    if (!find_field(rt, "transform", wt, wt_off)) return false;

    const KilnType* pos_ty = nullptr;
    uint64_t pos_off = 0;
    if (!find_field(wt, "position", pos_ty, pos_off)) return false;
    const KilnType* x_ty = nullptr;
    const KilnType* y_ty = nullptr;
    const KilnType* z_ty = nullptr;
    uint64_t x_off = 0, y_off = 0, z_off = 0;
    if (!find_field(pos_ty, "x", x_ty, x_off) || !find_field(pos_ty, "y", y_ty, y_off) ||
        !find_field(pos_ty, "z", z_ty, z_off))
        return false;
    KilnTypeInfo xi{}, yi{}, zi{};
    if (!get_info(unwrap(x_ty), xi) || xi.kind != KILN_TYPE_S64 || xi.type_size != sizeof(int64_t)) return false;
    if (!get_info(unwrap(y_ty), yi) || yi.kind != KILN_TYPE_S64 || yi.type_size != sizeof(int64_t)) return false;
    if (!get_info(unwrap(z_ty), zi) || zi.kind != KILN_TYPE_S64 || zi.type_size != sizeof(int64_t)) return false;

    const KilnType* scale_ty = nullptr;
    uint64_t scale_off = 0;
    if (!find_field(wt, "scale", scale_ty, scale_off)) return false;
    KilnTypeInfo si{};
    if (!get_info(unwrap(scale_ty), si) || si.type_size < 3 * sizeof(float)) return false;

    const uint64_t abs_x = wt_off + pos_off + x_off;
    const uint64_t abs_y = wt_off + pos_off + y_off;
    const uint64_t abs_z = wt_off + pos_off + z_off;
    const uint64_t abs_scale = wt_off + scale_off;
    if (abs_x + sizeof(int64_t) > rti.type_size || abs_y + sizeof(int64_t) > rti.type_size ||
        abs_z + sizeof(int64_t) > rti.type_size || abs_scale + 3 * sizeof(float) > rti.type_size)
        return false;

    const KilnType* dlg = T->type_by_name(S("keen::ecs::DynamicNpcDialog"));
    KilnTypeInfo dti{};
    if (!get_info(dlg, dti) || !dti.hash) return false;

    out.render_transform_hash = rti.hash;
    out.render_transform_size = rti.type_size;
    out.pos_x_offset = static_cast<uint32_t>(abs_x);
    out.pos_y_offset = static_cast<uint32_t>(abs_y);
    out.pos_z_offset = static_cast<uint32_t>(abs_z);
    out.scale_offset = static_cast<uint32_t>(abs_scale);
    out.dynamic_npc_dialog_hash = dti.hash;
    out.ok = true;
    return true;
}

// SEH-guarded component probe & transform read (no objects with destructors inside __try).
int seh_has_component(uintptr_t world, uint32_t hash, uint32_t entity) {
    __try {
        ComponentSlice s{nullptr, 0};
        if (!gf::world::getComponent::call(g_owner, &s, reinterpret_cast<void*>(world), hash, entity).ok()) return -1;
        return s.data ? 1 : 0;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -1;
    }
}

int seh_read_transform(uintptr_t world, uint32_t entity, int64_t out_fixed[3], float out_scale[3]) {
    __try {
        ComponentSlice s{nullptr, 0};
        if (!gf::world::getComponent::call(g_owner, &s, reinterpret_cast<void*>(world), g_tlay.render_transform_hash,
                                           entity)
                 .ok())
            return -1;
        if (!s.data) return 0;
        if (s.size != g_tlay.render_transform_size) return -1;
        const auto* bytes = static_cast<const uint8_t*>(s.data);
        std::memcpy(&out_fixed[0], bytes + g_tlay.pos_x_offset, sizeof(int64_t));
        std::memcpy(&out_fixed[1], bytes + g_tlay.pos_y_offset, sizeof(int64_t));
        std::memcpy(&out_fixed[2], bytes + g_tlay.pos_z_offset, sizeof(int64_t));
        std::memcpy(out_scale, bytes + g_tlay.scale_offset, 3 * sizeof(float));
        return 1;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return -1;
    }
}

void sync_frame_hold(bool want) {
    if (!g_render || !g_render->acquire_frames || !g_render->release) return;
    std::lock_guard lk(g_hold_mu);
    if (want && !g_h_frame_hold) {
        KilnHandle h = 0;
        if (g_render->acquire_frames(g_owner, &h) == KILN_OK) g_h_frame_hold = h;
    } else if (!want && g_h_frame_hold) {
        g_render->release(g_h_frame_hold);
        g_h_frame_hold = 0;
    }
}

void KILN_CALL on_client_post(const KilnTickInfo*, void*) {
    if (!g_ready.load(std::memory_order_acquire) || g_faulted.load(std::memory_order_acquire)) return;
    if (!g_store.has_work()) {
        sync_frame_hold(false);
        return;
    }
    const uintptr_t world = g_api->world ? g_api->world(KILN_WORLD_CLIENT) : 0;
    if (!world) {
        sync_frame_hold(false);
        return;
    }
    const uint64_t now = GetTickCount64();
    const auto entities = g_store.entities_to_track(now);
    bool any_live = false;
    for (uint32_t entity : entities) {
        const int is_npc = seh_has_component(world, g_tlay.dynamic_npc_dialog_hash, entity);
        if (is_npc < 0) {
            g_faulted.store(true, std::memory_order_release);
            sync_frame_hold(false);
            return;
        }
        if (is_npc > 0) {
            g_store.update_entity(entity, true, false, nullptr, 0.0f);
            continue;
        }
        int64_t fixed[3] = {};
        float scale[3] = {};
        const int tr = seh_read_transform(world, entity, fixed, scale);
        if (tr < 0) {
            g_faulted.store(true, std::memory_order_release);
            sync_frame_hold(false);
            return;
        }
        if (tr == 0) {
            g_store.update_entity(entity, false, false, nullptr, 0.0f);
            continue;
        }
        constexpr double kInvFixed = 1.0 / 4294967296.0;
        const double pos[3] = {
            static_cast<double>(fixed[0]) * kInvFixed,
            static_cast<double>(fixed[1]) * kInvFixed,
            static_cast<double>(fixed[2]) * kInvFixed,
        };
        if (!std::isfinite(pos[0]) || !std::isfinite(pos[1]) || !std::isfinite(pos[2])) {
            g_store.update_entity(entity, false, false, nullptr, 0.0f);
            continue;
        }
        g_store.update_entity(entity, false, true, pos, cb::head_height_for_scale(scale[1]));
        any_live = true;
    }
    sync_frame_hold(any_live || g_store.has_work());
}

void KILN_CALL on_world(const KilnWorldEvent* e, void*) {
    if (!e || e->size < offsetof(KilnWorldEvent, event) + sizeof(e->event) || e->kind != KILN_WORLD_CLIENT) return;
    if (e->event == KILN_WORLD_STARTED || e->event == KILN_WORLD_STOPPING) {
        g_store.clear_all();
        sync_frame_hold(false);
    }
}

std::string current_language() {
    if (g_content && g_content->header.size >= offsetof(KilnContentApi, text_language) + sizeof(g_content->text_language) &&
        g_content->text_language) {
        KilnContentTextLanguage lang{};
        lang.size = sizeof lang;
        if (g_content->text_language(&lang) == KILN_OK && lang.effective_key[0] != '\0') return std::string(lang.effective_key);
    }
    return "en";
}

// Camera pivot (character focus point) from KilnRenderCamera: position + forward(rotation) * distance.
void camera_pivot(const KilnRenderCamera& cam, double out[3]) {
    const float qx = cam.rotation[0], qy = cam.rotation[1], qz = cam.rotation[2], qw = cam.rotation[3];
    // Rotate (0, 0, 1) by quaternion (qx, qy, qz, qw)
    const double fx = 2.0 * (static_cast<double>(qx) * qz + static_cast<double>(qw) * qy);
    const double fy = 2.0 * (static_cast<double>(qy) * qz - static_cast<double>(qw) * qx);
    const double fz = 1.0 - 2.0 * (static_cast<double>(qx) * qx + static_cast<double>(qy) * qy);
    const double d = std::isfinite(cam.distance) && cam.distance >= 0.0f && cam.distance <= 32.0f ? cam.distance : 0.0;
    out[0] = cam.position[0] + fx * d;
    out[1] = cam.position[1] + fy * d;
    out[2] = cam.position[2] + fz * d;
}

void KILN_CALL on_frame(const KilnUiFrame* frame, void*) {
    if (!frame || !g_ready.load(std::memory_order_acquire) || g_faulted.load(std::memory_order_acquire)) return;
    if (!g_store.has_work()) return;
    if (!g_ui || !g_render || !g_render->camera || !g_render->world_to_screen || !g_render->rect ||
        !g_render->triangle || !g_render->text || !g_render->text_size)
        return;

    // Show only while playing (hide in main menu, pause menu, map, journal, dialogue screens).
    if (g_ui->screen) {
        KilnUiScreen sc{};
        sc.size = sizeof sc;
        if (g_ui->screen(&sc) == KILN_OK && sc.available) {
            if (sc.ui_state != KILN_UI_STATE_PLAY ||
                (sc.hud_screen != KILN_UI_HUD_INGAME && sc.hud_screen != KILN_UI_HUD_TEXT_CHAT))
                return;
        }
    }

    KilnRenderCamera cam{};
    cam.size = sizeof cam;
    if (g_render->camera(&cam) != KILN_OK || !cam.valid) return;

    double viewer[3] = {};
    camera_pivot(cam, viewer);

    const auto draws = g_store.collect_draws(GetTickCount64(), frame->delta_seconds, viewer);
    if (draws.empty()) {
        if (!g_store.has_work()) sync_frame_hold(false);
        return;
    }

    const std::string lang = current_language();
    auto measure = [&](std::string_view s, float size, float& w, float& h) {
        g_render->text_size(KilnStr{s.data(), s.size()}, size, &w, &h);
    };

    for (const auto& d : draws) {
        float projected[3] = {};
        if (!g_render->world_to_screen(d.world_pos, frame->width, frame->height, projected)) continue;
        if (projected[0] < -200.0f || projected[0] > frame->width + 200.0f || projected[1] < -200.0f ||
            projected[1] > frame->height + 200.0f)
            continue;

        const std::string text = g_texts.resolve(d.tag, lang);
        if (text.empty()) continue;

        const auto g = cb::layout_bubble(text, projected[0], projected[1], frame->width, frame->height, measure);
        if (g.lines.empty()) continue;

        const float a = d.alpha;
        const uint32_t shadow_col = cb::rgba_with_alpha(cb::kColorShadowRgb, 0.35f * a);
        const uint32_t bg_col = cb::rgba_with_alpha(cb::kColorBgRgb, 0.86f * a);
        const uint32_t border_col = cb::rgba_with_alpha(cb::kColorBorderRgb, 0.50f * a);
        const uint32_t text_col = cb::rgba_with_alpha(cb::kColorTextRgb, 0.98f * a);

        // Soft drop shadow
        g_render->rect(g.x0 + 2.0f, g.y0 + 3.0f, g.x1 + 2.0f, g.y1 + 3.0f, shadow_col, g.radius, 0.0f, 1);
        // Rounded dark warm charcoal bubble
        g_render->rect(g.x0, g.y0, g.x1, g.y1, bg_col, g.radius, 0.0f, 1);
        // Subtle warm stone border
        g_render->rect(g.x0, g.y0, g.x1, g.y1, border_col, g.radius, 1.25f, 0);
        // Centered downward pointer triangle
        g_render->triangle(g.tail_left_x, g.tail_base_y, g.tail_right_x, g.tail_base_y, g.tail_tip_x, g.tail_tip_y,
                           bg_col, 0.0f, 1);
        if (g_render->line) {
            g_render->line(g.tail_left_x, g.tail_base_y + 1.0f, g.tail_tip_x, g.tail_tip_y, border_col, 1.25f);
            g_render->line(g.tail_right_x, g.tail_base_y + 1.0f, g.tail_tip_x, g.tail_tip_y, border_col, 1.25f);
        }

        // Cream wrapped text lines, horizontally centered
        for (size_t i = 0; i < g.lines.size(); ++i) {
            const std::string& line = g.lines[i];
            if (line.empty()) continue;
            const float y = g.text_y0 + static_cast<float>(i) * g.line_step;
            g_render->text(g.text_x, y, text_col, g.font_size, KILN_RENDER_TEXT_CENTER_X | KILN_RENDER_TEXT_SHADOW,
                           KilnStr{line.data(), line.size()});
        }
    }
}

}  // namespace

void creature_bubble_init(const KilnApi* api, KilnOwner owner) {
    g_api = api;
    g_owner = owner;
}

void creature_bubble_ready() {
    if (!g_api || !g_api->side || g_api->side() != KILN_SIDE_CLIENT) return;
    if (!gf::world::getComponent::is_resolved()) return;

    const auto* types = static_cast<const KilnTypesApi*>(g_api->service(S(KILN_TYPES_SERVICE), KILN_TYPES_VERSION));
    if (!reflect_transform_layout(types, g_tlay)) return;

    const auto* ui = static_cast<const KilnUiApi*>(g_api->service(S(KILN_UI_SERVICE), 1));
    const auto* render = static_cast<const KilnRenderApi*>(g_api->service(S(KILN_RENDER_SERVICE), 1));
    if (!ui || !ui->subscribe_frame || !render || !render->acquire_frames || !render->release || !render->camera ||
        !render->world_to_screen)
        return;

    g_ui = ui;
    g_render = render;
    g_content = static_cast<const KilnContentApi*>(g_api->service(S(KILN_CONTENT_SERVICE), 1));

    if (!g_api->subscribe_world_tick ||
        g_api->subscribe_world_tick(g_owner, KILN_WORLD_CLIENT, KILN_TICK_POST, &on_client_post, nullptr, &g_h_post) !=
            KILN_OK)
        return;
    if (g_api->subscribe_world) g_api->subscribe_world(g_owner, &on_world, nullptr, &g_h_world);
    if (g_ui->subscribe_frame(g_owner, &on_frame, nullptr, &g_h_frame) != KILN_OK) {
        if (g_h_post && g_api->unsubscribe) g_api->unsubscribe(g_h_post);
        if (g_h_world && g_api->unsubscribe) g_api->unsubscribe(g_h_world);
        g_h_post = g_h_world = 0;
        return;
    }
    g_ready.store(true, std::memory_order_release);
}

void creature_bubble_text(uint32_t tag, const char* json, size_t len) {
    if (tag && json && len) g_texts.set(tag, std::string_view(json, len));
}

void creature_bubble_say(KilnEntity entity, uint32_t tag, uint32_t ms, uint64_t now_ms) {
    if (!entity) return;
    g_store.say(entity, tag, ms, now_ms);
    if (tag && ms && g_ready.load(std::memory_order_acquire) && !g_faulted.load(std::memory_order_acquire))
        sync_frame_hold(true);
}

void creature_bubble_mark_native(KilnEntity entity) { g_store.mark_native_npc(entity); }

void creature_bubble_clear() {
    g_store.clear_all();
    sync_frame_hold(false);
}

void creature_bubble_unload() {
    g_ready.store(false, std::memory_order_release);
    if (g_ui && g_h_frame && g_ui->unsubscribe) g_ui->unsubscribe(g_h_frame);
    g_h_frame = 0;
    sync_frame_hold(false);
    if (g_api && g_api->unsubscribe) {
        if (g_h_post) g_api->unsubscribe(g_h_post);
        if (g_h_world) g_api->unsubscribe(g_h_world);
    }
    g_h_post = g_h_world = 0;
    g_store.clear_all();
    g_texts.clear();
}

}  // namespace npcspeech
