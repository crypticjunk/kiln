// SPDX-License-Identifier: MIT
// gate: binder creatureState (joint-attached creature hit shapes: reads skeleton joint transforms via kiln::gate::functions anim/ExportJoints and drives child collider entities in kiln.world ECS program kiln_hit_shapes)
// Joint-attached creature hit shapes (v1-hit-shapes, 1.0):
//  - Reads arbitrary skeleton joint model-space transforms on the server via anim/ExportJoints After hook
//    without consuming any of the 36 AttachmentSlots.
//  - Drives child hit-shape collider entities via ECS program `kiln_hit_shapes` (CurrentTransform, LastTransform,
//    ServerToggleState) so hit shapes follow animation, creature scale (initial and runtime scale changes via
//    1-tick ServerToggleState rebuild pulse), and runtime on/off toggles by name.
//  - Publishes `kiln.internal.hit_shapes` for `kiln.combat` to apply per-shape DamageFactor and report
//    HitShapeName + HitShapeDamageFactor on EntityHurtEvent, EntityKnockbackEvent, and EntityDamagedEvent.
#include "hit_shapes.h"

#include <atomic>
#include <cstdint>
#include <cstring>
#include <mutex>
#include <shared_mutex>
#include <unordered_map>
#include <vector>

#include "game_functions/creatures.g.h"
#include "hit_shapes_math.h"
#include "internal.h"
#include "services/kiln_hit_shapes_internal.h"
#include "services/kiln_world.h"

namespace kcr {

namespace {

namespace gf = kiln::gate::functions;
namespace hs = kcr::hit_shapes;

struct ExportDesc {
    float* out_mats;          // +0x00: count * 16 floats (column-major 4x4)
    uint64_t out_count;       // +0x08
    const uint16_t* indices;  // +0x10
    uint64_t index_count;     // +0x18
    uint8_t uniform_scale;    // +0x20
    uint8_t pad[7];
};
static_assert(sizeof(ExportDesc) == 40 && offsetof(ExportDesc, uniform_scale) == 0x20);  // kiln-game-value: sigdb @anim/GraphEval.exportSlots validates this 40-byte ExportDesc layout across all pinned builds

struct SigLayout {
    bool resolved = false;
    int64_t instance_slots = -1;
    int64_t instance_pose = -1;
    int64_t sys_generations = -1;
    int64_t sys_instances = -1;
    int64_t instance_stride = -1;
};

SigLayout g_sig;
const KilnWorldApi* g_world = nullptr;
KilnHandle g_prog = 0;
bool g_prog_registered = false;
uintptr_t g_last_world = 0;

int32_t g_slot_cur_tf = -1;
int32_t g_slot_last_tf = -1;
int32_t g_slot_toggle = -1;
uint32_t g_hash_cur_tf = 0;
uint32_t g_hash_anim_graph = 0;

hs::Registry g_reg;
std::atomic<uint32_t> g_tracked_count{0};
std::atomic<uint64_t> g_exports{0};
std::atomic<bool> g_hook_installed{false};

gf::Subscription g_export_sub;

struct PoseTarget {
    KilnEntity parent = 0;
    std::vector<uint16_t> joints;
};
std::shared_mutex g_pose_mu;
std::unordered_map<uintptr_t, PoseTarget> g_pose_map;  // AnimationGraphInstance + pose_offset -> target

thread_local bool t_in_custom_export = false;

bool cst(const char* name, int64_t* out) {
    return g_api && g_api->constant && g_api->constant(KilnStr{name, std::strlen(name)}, out) == KILN_OK;
}

bool feat(const char* name) {
    return g_api && g_api->feature && g_api->feature(KilnStr{name, std::strlen(name)});
}

// SEH-safe resolution of ServerAnimationGraphComponent2.animationGraphHandle -> AnimationGraphInstance + pose_offset.
uintptr_t resolve_pose_ptr(uintptr_t anim_sys, uint32_t handle) {
    if (!g_sig.resolved || !anim_sys || !handle) return 0;
    const uint32_t idx = handle & 0xffffffu;
    const uint32_t expected_gen = (handle >> 24) - 1u;
    uintptr_t gens = 0;
    uintptr_t instances = 0;
    if (!seh_read(reinterpret_cast<const void*>(anim_sys + g_sig.sys_generations), &gens, 8) || !gens) return 0;
    uint8_t raw_gen = 0;
    if (!seh_read(reinterpret_cast<const void*>(gens + idx), &raw_gen, 1)) return 0;
    if (static_cast<uint32_t>(raw_gen % 255u) != expected_gen) return 0;
    if (!seh_read(reinterpret_cast<const void*>(anim_sys + g_sig.sys_instances), &instances, 8) || !instances) return 0;
    const uintptr_t instance = instances + static_cast<uintptr_t>(idx) * static_cast<uintptr_t>(g_sig.instance_stride);
    return instance + static_cast<uintptr_t>(g_sig.instance_pose);
}

void on_export_joints_after(gf::creatures::exportJoints::AfterEvent& ev) {
    if (t_in_custom_export || g_tracked_count.load(std::memory_order_relaxed) == 0) return;
    if (!ev.pose || !ev.desc || ev.unwinding()) return;

    const uintptr_t pose_addr = reinterpret_cast<uintptr_t>(ev.pose);
    KilnEntity parent = 0;
    uint16_t joints[hs::kMaxUniqueJointsPerCreature];
    size_t joint_count = 0;
    {
        std::shared_lock lock(g_pose_mu);
        auto it = g_pose_map.find(pose_addr);
        if (it == g_pose_map.end()) return;
        parent = it->second.parent;
        joint_count = std::min(it->second.joints.size(), std::size(joints));
        if (joint_count > 0) std::memcpy(joints, it->second.joints.data(), joint_count * sizeof(uint16_t));
    }
    if (!parent || joint_count == 0) return;

    alignas(16) float mats[hs::kMaxUniqueJointsPerCreature * 16];
    ExportDesc custom{};
    custom.out_mats = mats;
    custom.out_count = joint_count;
    custom.indices = joints;
    custom.index_count = joint_count;
    custom.uniform_scale = 1;

    t_in_custom_export = true;
    const auto res = gf::creatures::exportJoints::call_unhooked(g_owner, ev.pose, &custom);
    t_in_custom_export = false;
    if (!res.ok()) return;

    if (g_reg.update_pose_mats(parent, mats, joint_count, g_step)) {
        g_exports.fetch_add(1, std::memory_order_relaxed);
    }
}

void ensure_export_hook() {
    if (g_hook_installed.load(std::memory_order_acquire)) return;
    if (!g_sig.resolved || !gf::creatures::exportJoints::is_resolved()) return;
    auto sub = gf::creatures::exportJoints::after<&on_export_joints_after>(g_owner, 0, 0, "creatures.hit_shapes/exportJoints");
    if (sub) {
        g_export_sub = std::move(sub);
        g_hook_installed.store(true, std::memory_order_release);
        KC_I("hit_shapes: anim/ExportJoints hook installed");
    } else {
        KC_W("hit_shapes: failed to install anim/ExportJoints hook (status %d)", sub.status());
    }
}

void refresh_program_slots() {
    if (!g_world || !g_prog) return;
    g_slot_cur_tf = g_world->program_slot(g_prog, KILN_SLOT_OTHER_WRITE, kstr("CurrentTransform"));
    g_slot_last_tf = g_world->program_slot(g_prog, KILN_SLOT_OTHER_WRITE, kstr("LastTransform"));
    g_slot_toggle = g_world->program_slot(g_prog, KILN_SLOT_OTHER_WRITE, kstr("ServerToggleState"));
}

void KILN_CALL hit_shapes_program_each(KilnProgramCtx* ctx, uint64_t* iter, KilnEntity, void*) {
    if (!g_world || !ctx || !iter) return;
    if (g_tracked_count.load(std::memory_order_relaxed) == 0) return;
    if (g_slot_cur_tf < 0 || g_slot_last_tf < 0 || g_slot_toggle < 0) return;
    const uintptr_t w = world();
    if (!w || !g_hash_cur_tf) return;

    g_reg.for_each_mut([&](hs::TrackedCreature& c) -> bool {
        void* parent_tf_ptr = nullptr;
        uint32_t parent_tf_sz = 0;
        uint8_t parent_tf_buf[56]{};
        hs::WorldTransformRaw parent_tf{};
        if (!seh_component(w, g_hash_cur_tf, c.parent, &parent_tf_ptr, &parent_tf_sz) || !parent_tf_ptr ||
            parent_tf_sz < 52 || !seh_read(parent_tf_ptr, parent_tf_buf, 52) ||
            !hs::read_world_transform_bytes(parent_tf_buf, 52, &parent_tf)) {
            return true;  // parent may be gone; Pre cleanup handles authoritative despawn removal
        }

        const float live_scale = parent_tf.scale[0];
        for (auto& part : c.parts) {
            const hs::JointPose& jp = (c.has_live_pose && part.unique_slot < c.live_poses.size())
                                          ? c.live_poses[part.unique_slot]
                                          : part.rest;

            hs::WorldTransformRaw child_tf{};
            hs::compose_child_transform(parent_tf, jp.pos, jp.rot, &child_tf);

            uint32_t cur_sz = 0;
            if (auto* cur_dst = static_cast<uint8_t*>(g_world->write_other(ctx, iter[g_slot_cur_tf], part.entity, &cur_sz))) {
                hs::write_world_transform_bytes(cur_dst, cur_sz, child_tf);
            } else {
                part.active = false;
                continue;  // child entity gone or not yet spawned
            }

            if (part.snap_last) {
                uint32_t last_sz = 0;
                if (auto* last_dst = static_cast<uint8_t*>(g_world->write_other(ctx, iter[g_slot_last_tf], part.entity, &last_sz))) {
                    hs::write_world_transform_bytes(last_dst, last_sz, child_tf);
                }
                part.snap_last = false;
            }

            const bool first_sync = (part.built_scale == 0.0f);
            const bool want_active = hs::next_toggle_state(part.enabled, part.active, live_scale, &part.built_scale);
            if (first_sync || want_active != part.active) {
                uint32_t tog_sz = 0;
                if (auto* tog = static_cast<uint8_t*>(g_world->write_other(ctx, iter[g_slot_toggle], part.entity, &tog_sz));
                    tog && tog_sz >= 1) {
                    tog[0] = want_active ? 1u : 0u;
                    if (!part.active && want_active) part.snap_last = true;
                    part.active = want_active;
                }
            }
        }
        return true;
    });
}

uint8_t KILN_CALL internal_lookup_part(KilnEntity part_entity, KilnHitShapeHitInfo* out) {
    if (g_tracked_count.load(std::memory_order_relaxed) == 0) {
        if (out && out->size >= sizeof(KilnHitShapeHitInfo)) out->found = 0;
        return 0;
    }
    return g_reg.lookup_part(part_entity, out) ? 1u : 0u;
}

const KilnHitShapesInternalApi kInternalTable = {
    {sizeof(KilnHitShapesInternalApi), KILN_HIT_SHAPES_INTERNAL_VERSION},
    &internal_lookup_part,
};

bool runtime_available() {
    if (!g_prog_registered || !g_world || !g_prog) return false;
    KilnWorldProgramInfo info{};
    info.size = sizeof info;
    if (g_world->program_info(g_prog, &info) != KILN_OK || info.state != KILN_PROGRAM_ACTIVE) return false;
    return g_sig.resolved && gf::creatures::exportJoints::is_resolved() &&
           g_slot_cur_tf >= 0 && g_slot_last_tf >= 0 && g_slot_toggle >= 0;
}

}  // namespace

void hit_shapes_resolve() {
    g_sig = {};
    if (feat("creatures.hit_shapes") && gf::creatures::exportJoints::is_resolved() &&
        cst("anim/instance.slots", &g_sig.instance_slots) &&
        cst("anim/instance.pose", &g_sig.instance_pose) &&
        cst("anim/sys.generations", &g_sig.sys_generations) &&
        cst("anim/sys.instances", &g_sig.sys_instances) &&
        cst("anim/instance.stride", &g_sig.instance_stride) &&
        g_sig.instance_stride > 0 && g_sig.instance_pose >= 0 && g_sig.instance_slots >= 0) {
        g_sig.resolved = true;
    }
}

void hit_shapes_publish_internal(const KilnApi* api, KilnOwner owner) {
    if (!api || !api->register_service) return;
    (void)api->register_service(owner, kstr(KILN_HIT_SHAPES_INTERNAL_SERVICE), &kInternalTable);
}

void hit_shapes_init(const void* world_api) {
    g_world = static_cast<const KilnWorldApi*>(world_api);
    if (!g_world || g_world->header.size < offsetof(KilnWorldApi, capabilities) + sizeof(g_world->capabilities) ||
        !g_world->capabilities || !(g_world->capabilities() & KILN_WORLD_CAP_WRITE_OTHER) ||
        !g_world->register_program || !g_world->program_slot || !g_world->program_info ||
        !g_world->write_other || !g_world->component || !g_world->component_hash) {
        g_world = nullptr;
        return;
    }
    g_hash_cur_tf = g_world->component_hash(kstr("CurrentTransform"));
    g_hash_anim_graph = g_world->component_hash(kstr("ServerAnimationGraphComponent2"));

    static const KilnStr kWrites[] = {
        {"CurrentTransform", 16},
        {"LastTransform", 13},
        {"ServerToggleState", 17},
    };
    KilnProgramDesc d{};
    d.size = sizeof d;
    const bool world_slots = (g_world->capabilities() & KILN_WORLD_CAP_WORLD_SLOTS) != 0;
    d.flags = KILN_PROGRAM_SYSTEM | KILN_PROGRAM_HOST_ONLY | (world_slots ? KILN_PROGRAM_WORLD_SLOTS : 0u);
    d.name = kstr("kiln_hit_shapes");
    d.each = &hit_shapes_program_each;
    d.other_write = KilnNames{kWrites, 3, 0};

    if (g_world->register_program(g_owner, &d, &g_prog) != KILN_OK || !g_prog) {
        KC_W("hit_shapes: kiln.world refused program kiln_hit_shapes");
        g_prog = 0;
        return;
    }
    g_prog_registered = true;
    refresh_program_slots();
    KC_I("hit_shapes: program kiln_hit_shapes registered (sigdb %s)", g_sig.resolved ? "on" : "off");
}

void hit_shapes_pre() {
    const uintptr_t w = world();
    if (w != g_last_world) {
        g_last_world = w;
        g_reg.clear();
        g_tracked_count.store(0, std::memory_order_release);
        {
            std::unique_lock lock(g_pose_mu);
            g_pose_map.clear();
        }
        if (w) refresh_program_slots();
    }
    if (!w || g_tracked_count.load(std::memory_order_relaxed) == 0) return;
    if (g_slot_cur_tf < 0 || g_slot_last_tf < 0 || g_slot_toggle < 0) refresh_program_slots();

    // Prune despawned or template-recycled parent creatures.
    g_reg.for_each_mut([&](hs::TrackedCreature& c) -> bool {
        uintptr_t ti = 0;
        if (!seh_record_template(w, c.parent, &ti) || !ti || (c.template_info && ti != c.template_info)) return false;
        return true;
    });
    const uint32_t alive = static_cast<uint32_t>(g_reg.creature_count());
    g_tracked_count.store(alive, std::memory_order_release);

    // Rebuild AnimationGraphInstance pose_ptr -> parent lookup for tracked creatures only.
    std::unordered_map<uintptr_t, PoseTarget> next_map;
    if (alive > 0 && g_sig.resolved && g_hash_anim_graph) {
        const uintptr_t anim_sys = g_api->singleton(w, kstr("AnimationGraphSystem"));
        if (anim_sys) {
            const auto reqs = g_reg.snapshot_requests();
            next_map.reserve(reqs.size());
            for (const auto& r : reqs) {
                uint32_t comp_sz = 0;
                const void* comp = component(r.parent, g_hash_anim_graph, &comp_sz);
                uint32_t handle = 0;
                if (!comp || comp_sz < 4 || !seh_read(comp, &handle, 4) || !handle) continue;
                const uintptr_t pose = resolve_pose_ptr(anim_sys, handle);
                if (pose) next_map.emplace(pose, PoseTarget{r.parent, r.joints});
            }
        }
    }
    std::unique_lock lock(g_pose_mu);
    g_pose_map.swap(next_map);
}

void hit_shapes_unload() {
    g_export_sub.reset();
    g_hook_installed.store(false, std::memory_order_release);
    g_reg.clear();
    g_tracked_count.store(0, std::memory_order_release);
    std::unique_lock lock(g_pose_mu);
    g_pose_map.clear();
}

KilnResult KILN_CALL hit_shapes_bind_api(KilnOwner owner, KilnEntity parent, const KilnHitShapePartDesc* parts, uint32_t count) {
    if (!on_tick()) return KILN_ERR_WRONG_THREAD;
    const uintptr_t w = world();
    if (!w) return KILN_ERR_UNAVAILABLE;
    if (!parent || !parts || count == 0) return KILN_ERR_INVALID_ARGUMENT;
    uintptr_t ti = 0;
    if (!seh_record_template(w, parent, &ti) || !ti) return KILN_ERR_NOT_FOUND;
    if (!g_prog_registered || !g_world) return KILN_ERR_UNAVAILABLE;
    refresh_program_slots();
    ensure_export_hook();
    if (!g_reg.bind(owner, parent, ti, parts, count)) return KILN_ERR_INVALID_ARGUMENT;
    g_tracked_count.store(static_cast<uint32_t>(g_reg.creature_count()), std::memory_order_release);
    return KILN_OK;
}

KilnResult KILN_CALL hit_shapes_unbind_api(KilnEntity parent) {
    if (!on_tick()) return KILN_ERR_WRONG_THREAD;
    if (!world()) return KILN_ERR_UNAVAILABLE;
    if (!parent) return KILN_ERR_INVALID_ARGUMENT;
    const bool removed = g_reg.unbind(parent);
    g_tracked_count.store(static_cast<uint32_t>(g_reg.creature_count()), std::memory_order_release);
    return removed ? KILN_OK : KILN_ERR_NOT_FOUND;
}

KilnResult KILN_CALL hit_shapes_set_enabled_api(KilnEntity parent, KilnStr name, uint8_t enabled, uint32_t* out_matched) {
    if (!on_tick()) return KILN_ERR_WRONG_THREAD;
    if (!world()) return KILN_ERR_UNAVAILABLE;
    if (!parent || !name.ptr || !name.len) return KILN_ERR_INVALID_ARGUMENT;
    return g_reg.set_enabled(parent, sv(name), enabled != 0, out_matched) ? KILN_OK : KILN_ERR_NOT_FOUND;
}

KilnResult KILN_CALL hit_shapes_get_api(KilnEntity parent, KilnHitShapePartState* out, uint32_t capacity, uint32_t* out_count) {
    if (!on_tick()) return KILN_ERR_WRONG_THREAD;
    if (!world()) return KILN_ERR_UNAVAILABLE;
    if (!parent || !out_count || (capacity > 0 && !out)) return KILN_ERR_INVALID_ARGUMENT;
    return g_reg.get(parent, out, capacity, out_count) ? KILN_OK : KILN_ERR_NOT_FOUND;
}

KilnResult KILN_CALL hit_shapes_status_api(KilnHitShapesStatus* out) {
    if (!out || out->size < sizeof(KilnHitShapesStatus)) return KILN_ERR_INVALID_ARGUMENT;
    KilnHitShapesStatus s{};
    s.size = sizeof s;
    s.available = runtime_available() ? 1 : 0;
    s.hook_installed = g_hook_installed.load(std::memory_order_acquire) ? 1 : 0;
    g_reg.stats(&s.creatures, &s.parts);
    s.exports = g_exports.load(std::memory_order_relaxed);
    const uint32_t keep = out->size;
    std::memcpy(out, &s, std::min<size_t>(keep, sizeof s));
    out->size = keep;
    return KILN_OK;
}

}  // namespace kcr
