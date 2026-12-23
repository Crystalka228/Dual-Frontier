#ifndef DF_CAPI_H
#define DF_CAPI_H

#include <stdint.h>

#if defined(_WIN32)
    #if defined(DF_NATIVE_BUILDING_DLL)
        #define DF_API __declspec(dllexport)
    #else
        #define DF_API __declspec(dllimport)
    #endif
#else
    #define DF_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/*
 * DualFrontier.Core.Native -- flat C ABI for P/Invoke (K-L2).
 *
 * An EntityId crosses as one uint64_t: the high 32 bits are Version, the low 32
 * are Index, each a signed int reinterpreted as uint32_t.
 *
 * Component storage is type-erased: the caller picks a uint32_t type_id and a
 * byte size, and Add and Get copy that many bytes. Components must be
 * blittable; managed-class components stay on the C# side (K-L3, K-L3.1).
 *
 * Return codes:
 *   0 -- failure / not found
 *   1 -- success / present
 * Out-of-range inputs return 0 rather than crashing.
 */

/*
 * df_status, the codes of IDENTITY_AND_ABI_CONTRACT section 4 (error contract)
 * in use: 0 success, negative a contract violation, positive a runtime
 * condition. A df_status function never returns 0 to signal failure; the 1/0
 * codes above stay with the entry points that declare int32_t.
 */
typedef int32_t df_status;

#define DF_OK                   0    /* success (DF_OK) */
#define DF_ERR_INVALID_HANDLE  -1    /* negative: contract violation (bad handle) */
#define DF_COND_WORLD_BUSY      6    /* positive: live spans or batches */

/*
 * ABI version, (MAJOR << 16) | MINOR (IDENTITY_AND_ABI_CONTRACT section 3.1,
 * versioning and negotiation). The managed bootstrap reads it before any other
 * entry point and refuses a MAJOR it was not built for. A new entry point
 * raises MINOR; a removed entry point, a changed struct layout or a renumbered
 * enum raises MAJOR.
 */
#define DF_ABI_VERSION_MAJOR 1
#define DF_ABI_VERSION_MINOR 0
DF_API int32_t df_abi_version(void);

typedef void* df_world_handle;

DF_API df_world_handle df_world_create(void);
DF_API void            df_world_destroy(df_world_handle world);

/*
 * Checked world teardown. The rule is refuse, then fail fast
 * (RESOURCE_OWNERSHIP_AND_LIFETIME section 6.2; K-L20): nothing here waits, and
 * the session shutdown treats a refusal as fatal instead of retrying.
 * df_world_destroy above checks nothing and is the finalizer's path.
 *
 * df_world_active_span_count -- reads the component span counter. Returns DF_OK
 *   with *out_count set, or DF_ERR_INVALID_HANDLE.
 * df_world_destroy_checked -- destroys the world and returns DF_OK only when no
 *   component span and no write batch is outstanding; otherwise the world stays
 *   intact and it returns DF_COND_WORLD_BUSY. The two out-params receive the
 *   live counts and may be NULL.
 */
DF_API df_status       df_world_active_span_count(df_world_handle world,
                                                  int32_t* out_count);
DF_API df_status       df_world_destroy_checked(df_world_handle world,
                                                int32_t* out_active_spans,
                                                int32_t* out_active_batches);

DF_API uint64_t        df_world_create_entity(df_world_handle world);
DF_API void            df_world_destroy_entity(df_world_handle world, uint64_t entity);
DF_API int32_t         df_world_is_alive(df_world_handle world, uint64_t entity);
DF_API int32_t         df_world_entity_count(df_world_handle world);
DF_API void            df_world_flush_destroyed(df_world_handle world);

DF_API void            df_world_add_component(
                           df_world_handle world,
                           uint64_t entity,
                           uint32_t type_id,
                           const void* data,
                           int32_t size);

DF_API int32_t         df_world_has_component(
                           df_world_handle world,
                           uint64_t entity,
                           uint32_t type_id);

DF_API int32_t         df_world_get_component(
                           df_world_handle world,
                           uint64_t entity,
                           uint32_t type_id,
                           void* out_data,
                           int32_t size);

DF_API void            df_world_remove_component(
                           df_world_handle world,
                           uint64_t entity,
                           uint32_t type_id);

DF_API int32_t         df_world_component_count(
                           df_world_handle world,
                           uint32_t type_id);

/*
 * Bulk operations move many entities and components in one crossing.
 *
 * A span is a read-only view of native dense storage (K-L7):
 *   1. df_world_acquire_span returns the dense pointer, indices and count.
 *   2. The caller reads without further P/Invokes.
 *   3. df_world_release_span ends the view.
 * Any number of spans may be held. While one is, component add and remove,
 * entity destroy and flush are refused (void entry points do nothing); creating
 * an entity is not.
 */

DF_API void            df_world_add_components_bulk(
                           df_world_handle world,
                           const uint64_t* entities,
                           uint32_t type_id,
                           const void* component_data,
                           int32_t component_size,
                           int32_t count);

DF_API int32_t         df_world_get_components_bulk(
                           df_world_handle world,
                           const uint64_t* entities,
                           uint32_t type_id,
                           void* out_data,
                           int32_t component_size,
                           int32_t count);

DF_API int32_t         df_world_acquire_span(
                           df_world_handle world,
                           uint32_t type_id,
                           const void** out_dense_ptr,
                           const int32_t** out_indices_ptr,
                           int32_t* out_count);

DF_API void            df_world_release_span(
                           df_world_handle world,
                           uint32_t type_id);

/*
 * Versions view (K-L22; IDENTITY_AND_ABI_CONTRACT section 2, the version-0
 * resolution). A read-only view of the world's per-slot version table: a span
 * yields entity indices only, and this view supplies the true generation, so
 * that no caller has to invent one.
 *
 * out_versions_ptr is indexed by ENTITY INDEX, not by dense span position: read
 * versions[indices[i]]. out_count is the table size, not the entity count.
 *
 * The pointer is valid until df_world_release_versions. Views may nest; a
 * surplus release clamps at 0. While any view is held:
 *   - df_world_create_entity returns 0 if it would have to grow the table (the
 *     resize would move the buffer); a free slot or spare capacity still works;
 *   - df_world_destroy_entity and df_world_flush_destroyed are refused.
 *
 * A NEGATIVE entry is a tombstone: the entity is destroyed but its component
 * row stays until df_world_flush_destroyed, so a span may still list it.
 * df_world_is_alive rejects the slot, and the flush writes the successor
 * version just before the slot becomes reusable, so no (index, version) pair is
 * ever seen twice (IDENTITY_AND_ABI_CONTRACT section 1, note 1).
 *
 * Create, destroy, flush, acquire and release of a view share one mutex.
 * Component add, remove and bulk are not serialized and stay sim-thread-only
 * (IDENTITY_AND_ABI_CONTRACT section 3.6, thread affinity).
 */
DF_API int32_t         df_world_acquire_versions(
                           df_world_handle world,
                           const int32_t** out_versions_ptr,
                           int32_t* out_count);

DF_API void            df_world_release_versions(df_world_handle world);

/*
 * Explicit component type registration (K-L4): the caller assigns the type_id
 * and declares the size. Registering the same pair again succeeds; another size
 * for a known id fails, as do type_id 0 and a null world. The component entry
 * points also accept an unregistered id and create its store on first write.
 *
 * Returns 1 on success, 0 on failure.
 */
DF_API int32_t         df_world_register_component_type(
                           df_world_handle world,
                           uint32_t type_id,
                           int32_t component_size);

/*
 * Engine bootstrap (K-L5): runs the declarative startup graph and returns a
 * fully initialised world, which the caller releases through the destroy
 * calls above. On failure every finished task is rolled back and the result is
 * nullptr. The thread pools the graph uses are gone when the call returns, and
 * each call creates an independent world.
 */
DF_API df_world_handle df_engine_bootstrap(void);

/*
 * Write batch: mutations are recorded as commands and applied together by
 * df_batch_flush.
 *
 *   1. df_world_begin_batch returns a batch handle for one component type.
 *   2. df_batch_record_* record commands: 1 recorded, 0 refused.
 *   3. df_batch_flush applies them and returns how many applied; a command for
 *      a dead entity, or an update or remove of an absent component, does not.
 *   4. df_batch_destroy releases the handle, flushing first unless the batch
 *      was flushed or cancelled.
 *
 * While any batch is live, direct add, remove, bulk add, entity destroy and
 * flush are refused. A flush that has something to apply returns -1, applies
 * nothing and drops its commands while a span of the SAME component is held;
 * spans of other components do not matter. A batch with an add for a component
 * that has no store yet is refused while any span is held, and a batch whose
 * component size differs from the store always. A second flush, or a
 * flush after cancel, returns -1. df_batch_destroy cannot report a refusal: a
 * caller that has to know calls df_batch_flush first.
 */

typedef void* df_batch_handle;

DF_API df_batch_handle df_world_begin_batch(
                           df_world_handle world,
                           uint32_t type_id,
                           int32_t component_size);

DF_API int32_t         df_batch_record_update(
                           df_batch_handle batch,
                           uint64_t entity,
                           const void* data);

DF_API int32_t         df_batch_record_add(
                           df_batch_handle batch,
                           uint64_t entity,
                           const void* data);

DF_API int32_t         df_batch_record_remove(
                           df_batch_handle batch,
                           uint64_t entity);

DF_API int32_t         df_batch_flush(df_batch_handle batch);

DF_API void            df_batch_cancel(df_batch_handle batch);

DF_API void            df_batch_destroy(df_batch_handle batch);

/*
 * Reference primitives: an interned string pool, a keyed map sorted by key, a
 * per-entity composite (swap-with-last erase) and a sorted set. The world owns
 * them: "Caller never frees" a handle, and it dies with the world.
 *
 * begin/end_mod_scope bracket the intern() calls during which the mod is
 * recorded as a co-owner of the ids it receives. clear_mod_scope reclaims the
 * ids no other owner holds and bumps their generation, so a stale
 * {id, generation} resolves to "not found".
 *
 * The string pool calls and the df_world_get_keyed_map, _composite and _set calls
 * may run on several threads at once; begin, end and clear of a mod scope belong
 * where no system runs, or strings get a wrong owner. The calls that take a handle lock nothing:
 * no thread may change an object while another uses it
 * (CONCURRENCY_AND_MEMORY_MODEL section 3.1, world storage).
 *
 * Saves serialise string CONTENT, never ids (IDENTITY_AND_ABI_CONTRACT
 * section 1, identity registry); a reload interns again.
 *
 * Iterate calls fill caller buffers of buffer_capacity elements and return the
 * count written.
 *
 * Returns 0 on failure, not found or already present, 1 on success.
 */

/* String pool */

DF_API uint32_t        df_world_intern_string(
                           df_world_handle world,
                           const char* utf8_data,
                           int32_t utf8_length);

DF_API int32_t         df_world_resolve_string(
                           df_world_handle world,
                           uint32_t string_id,
                           uint32_t generation,
                           char* out_buffer,
                           int32_t out_buffer_size);

DF_API uint32_t        df_world_string_generation(
                           df_world_handle world,
                           uint32_t string_id);

DF_API void            df_world_begin_mod_scope(
                           df_world_handle world,
                           const char* mod_id);

DF_API void            df_world_end_mod_scope(
                           df_world_handle world,
                           const char* mod_id);

DF_API void            df_world_clear_mod_scope(
                           df_world_handle world,
                           const char* mod_id);

DF_API int32_t         df_world_string_pool_count(df_world_handle world);

DF_API uint32_t        df_world_string_pool_current_generation(df_world_handle world);

/* Keyed map */

typedef void* df_keyed_map_handle;

DF_API df_keyed_map_handle df_world_get_keyed_map(
                           df_world_handle world,
                           uint32_t map_id,
                           int32_t key_size,
                           int32_t value_size);

DF_API int32_t         df_keyed_map_set(
                           df_keyed_map_handle map,
                           const void* key,
                           const void* value);

DF_API int32_t         df_keyed_map_get(
                           df_keyed_map_handle map,
                           const void* key,
                           void* out_value);

DF_API int32_t         df_keyed_map_remove(
                           df_keyed_map_handle map,
                           const void* key);

DF_API int32_t         df_keyed_map_count(df_keyed_map_handle map);

DF_API int32_t         df_keyed_map_iterate(
                           df_keyed_map_handle map,
                           void* out_keys_buffer,
                           void* out_values_buffer,
                           int32_t buffer_capacity);

DF_API int32_t         df_keyed_map_clear(df_keyed_map_handle map);

/* Composite */

typedef void* df_composite_handle;

DF_API df_composite_handle df_world_get_composite(
                           df_world_handle world,
                           uint32_t composite_id,
                           int32_t element_size);

DF_API int32_t         df_composite_add(
                           df_composite_handle composite,
                           uint64_t parent_entity,
                           const void* element);

DF_API int32_t         df_composite_get_count(
                           df_composite_handle composite,
                           uint64_t parent_entity);

DF_API int32_t         df_composite_get_at(
                           df_composite_handle composite,
                           uint64_t parent_entity,
                           int32_t index,
                           void* out_element);

DF_API int32_t         df_composite_remove_at(
                           df_composite_handle composite,
                           uint64_t parent_entity,
                           int32_t index);

DF_API int32_t         df_composite_clear_for(
                           df_composite_handle composite,
                           uint64_t parent_entity);

DF_API int32_t         df_composite_iterate(
                           df_composite_handle composite,
                           uint64_t parent_entity,
                           void* out_elements_buffer,
                           int32_t buffer_capacity);

/* Set */

typedef void* df_set_handle;

DF_API df_set_handle   df_world_get_set(
                           df_world_handle world,
                           uint32_t set_id,
                           int32_t element_size);

DF_API int32_t         df_set_add(
                           df_set_handle set,
                           const void* element);

DF_API int32_t         df_set_contains(
                           df_set_handle set,
                           const void* element);

DF_API int32_t         df_set_remove(
                           df_set_handle set,
                           const void* element);

DF_API int32_t         df_set_count(df_set_handle set);

DF_API int32_t         df_set_iterate(
                           df_set_handle set,
                           void* out_elements_buffer,
                           int32_t buffer_capacity);

/*
 * Field storage: dense 2D grids beside the component stores, keyed by a string
 * id. The caller namespaces the id; the kernel does not check it. Which mod may
 * touch which field is decided by the loader's capabilities
 * (MOD_OS_ARCHITECTURE section 3, capability model).
 *
 * Each field holds a primary and a back buffer of width * height * cell_size
 * bytes (the back one is the target of a swap), a float conductivity map
 * (default 1.0) and storage flags (default off).
 *
 * Registering again with the same dimensions succeeds, with other dimensions
 * fails. While a span of a field is held, write_cell, set_conductivity,
 * set_storage_flag and swap_buffers of that field fail. Unregister does not
 * check for held spans: it frees the buffers under them.
 *
 * Returns 1 on success, 0 on failure.
 */

DF_API int32_t df_world_register_field(
    df_world_handle world,
    const char* field_id,
    int32_t width,
    int32_t height,
    int32_t cell_size);

DF_API int32_t df_world_field_unregister(
    df_world_handle world,
    const char* field_id);

DF_API int32_t df_world_field_read_cell(
    df_world_handle world,
    const char* field_id,
    int32_t x,
    int32_t y,
    void* out_value,
    int32_t size);

DF_API int32_t df_world_field_write_cell(
    df_world_handle world,
    const char* field_id,
    int32_t x,
    int32_t y,
    const void* value,
    int32_t size);

DF_API int32_t df_world_field_acquire_span(
    df_world_handle world,
    const char* field_id,
    const void** out_data,
    int32_t* out_width,
    int32_t* out_height);

DF_API int32_t df_world_field_release_span(
    df_world_handle world,
    const char* field_id);

DF_API int32_t df_world_field_set_conductivity(
    df_world_handle world,
    const char* field_id,
    int32_t x,
    int32_t y,
    float value);

DF_API float df_world_field_get_conductivity(
    df_world_handle world,
    const char* field_id,
    int32_t x,
    int32_t y);

DF_API int32_t df_world_field_set_storage_flag(
    df_world_handle world,
    const char* field_id,
    int32_t x,
    int32_t y,
    int32_t enabled);

DF_API int32_t df_world_field_get_storage_flag(
    df_world_handle world,
    const char* field_id,
    int32_t x,
    int32_t y);

DF_API int32_t df_world_field_swap_buffers(
    df_world_handle world,
    const char* field_id);

DF_API int32_t df_world_field_count(
    df_world_handle world);

/*
 * Compute pipelines over field storage.
 *
 * df_world_attach_vulkan lends the world the caller's Vulkan instance, devices
 * and async compute queue (K-L19); the world never destroys them.
 *
 * df_world_register_compute_pipeline builds a pipeline whose bindings are all
 * storage buffers and returns its id, from 1. It returns 0 with nothing
 * attached, for a duplicate name, for empty or misaligned SPIR-V, or when
 * Vulkan refuses. push_constant_size 0 means no push constants.
 *
 * df_world_field_dispatch_compute copies the field into device buffers, runs
 * the pipeline, waits for the fence and copies the output back, all before it
 * returns (K-L7). Returns 1 on success, 0 on failure.
 */

DF_API int32_t df_world_attach_vulkan(
    df_world_handle world,
    void* vk_instance,
    void* vk_physical_device,
    void* vk_device,
    void* vk_async_compute_queue,
    uint32_t async_compute_queue_family_index);

DF_API uint32_t df_world_register_compute_pipeline(
    df_world_handle world,
    const char* pipeline_name,
    const uint8_t* spirv_bytecode,
    int32_t spirv_size,
    uint32_t descriptor_binding_count,
    uint32_t push_constant_size);

DF_API int32_t df_world_field_dispatch_compute(
    df_world_handle world,
    const char* field_name,
    uint32_t pipeline_id,
    const uint8_t* push_constant_data,
    int32_t push_constant_size,
    uint32_t dispatch_x,
    uint32_t dispatch_y,
    uint32_t dispatch_z);

DF_API int32_t df_world_compute_pipeline_count(df_world_handle world);

/*
 * System graph (K-L12): one per process. A change of registrations drops the
 * computed phases; the caller asks for them again.
 *
 * Return codes of the compute calls:
 *    1 -- phases computed
 *    0 -- failure
 *   -1 -- two systems write the same component type
 *   -2 -- cyclic dependency
 *   -3 -- refused: another thread is inside the graph
 */

DF_API int32_t df_scheduler_register_system(
    uint32_t system_id,
    const char* system_fqn,
    const uint32_t* read_component_ids,
    uint32_t read_count,
    const uint32_t* write_component_ids,
    uint32_t write_count,
    int32_t priority_class,
    int32_t wake_type);

DF_API int32_t df_scheduler_unregister_system(uint32_t system_id);

DF_API int32_t df_scheduler_system_count(void);

DF_API void    df_scheduler_clear(void);

DF_API int32_t df_scheduler_compute_static_graph(void);

DF_API int32_t df_scheduler_static_phase_count(void);

DF_API int32_t df_scheduler_static_phase_size(int32_t phase_index);

DF_API int32_t df_scheduler_static_phase_systems(
    int32_t phase_index,
    uint32_t* out_system_ids,
    int32_t out_capacity);

DF_API int32_t df_scheduler_compute_per_tick_graph(
    const uint32_t* runnable_ids,
    uint32_t runnable_count);

DF_API int32_t df_scheduler_per_tick_phase_count(void);

DF_API int32_t df_scheduler_per_tick_phase_size(int32_t phase_index);

DF_API int32_t df_scheduler_per_tick_phase_systems(
    int32_t phase_index,
    uint32_t* out_system_ids,
    int32_t out_capacity);

/*
 * Wake registry (K-L13): one per process. A fire call adds the matching
 * subscribers to the runqueue; drain_runqueue returns the ids sorted and
 * empties it. Subscriptions last until unsubscribe or clear.
 *
 * Wake types:
 *   0 = Timer        (every ticks_per_update ticks)
 *   1 = Event        (event type id)
 *   2 = StateChange  (component type id)
 *   3 = Init         (once)
 *   4 = Explicit     (woken by another system)
 */

DF_API int32_t df_wake_registry_subscribe_timer(uint32_t system_id, uint32_t ticks_per_update);
DF_API int32_t df_wake_registry_subscribe_event(uint32_t system_id, uint32_t event_type_id);
DF_API int32_t df_wake_registry_subscribe_state(uint32_t system_id, uint32_t component_type_id);
DF_API int32_t df_wake_registry_subscribe_init(uint32_t system_id);
DF_API int32_t df_wake_registry_subscribe_explicit(uint32_t system_id, uint32_t wake_id);

DF_API int32_t df_wake_registry_unsubscribe(uint32_t system_id, int32_t wake_type);

DF_API int32_t df_wake_registry_fire_timer(uint64_t current_tick);
DF_API int32_t df_wake_registry_fire_event(uint32_t event_type_id);
DF_API int32_t df_wake_registry_fire_state_change(uint32_t component_type_id, uint32_t entity_id);
DF_API int32_t df_wake_registry_fire_init(void);
DF_API int32_t df_wake_registry_fire_explicit(uint32_t target_system_id, uint32_t wake_id);

DF_API int32_t df_wake_registry_runqueue_size(void);
DF_API int32_t df_wake_registry_drain_runqueue(uint32_t* out_system_ids, int32_t out_capacity);

DF_API int32_t df_wake_registry_subscription_count(int32_t wake_type);
DF_API void    df_wake_registry_clear(void);

/*
 * Wake registry diagnostics: reads that leave the runqueue as it is.
 */

// Peek the runqueue without draining it. Copies sorted ids into out_buffer;
// returns count written. The runqueue is unaffected.
DF_API int32_t df_scheduler_query_runnable(uint32_t* out_system_ids, int32_t out_capacity);

// Bitmask of wake types subscribed by the given system id. Bit positions match
// WakeType values: bit 0 = Timer, 1 = Event, 2 = StateChange, 3 = Init, 4 = Explicit.
// Returns 0 if the system has no wake subscriptions at all.
DF_API int32_t df_scheduler_query_wake_subscriptions(uint32_t system_id);

/*
 * Scheduling policies and execution accounting, per system. A system with no
 * policy is Normal class, without quota, cooperative. Accounting only counts: a
 * quota violation throttles nothing (SCHEDULER_ARCHITECTURE section 2.4,
 * priority classes and quotas).
 *
 * scheduling_class: 0=RealTime, 1=High, 2=Normal, 3=Low, 4=Background.
 * preemption_mode: 0=Cooperative, 1=Forced.
 */
DF_API int32_t df_scheduler_policies_set(
    uint32_t system_id,
    int32_t scheduling_class,
    int32_t max_latency_micros,
    int32_t max_jitter_micros,
    int32_t cpu_quota_micros_per_tick,
    int32_t preemption_mode);

DF_API int32_t df_scheduler_policies_get_class(uint32_t system_id);
DF_API int32_t df_scheduler_policies_get_quota(uint32_t system_id);
DF_API int32_t df_scheduler_policies_record_execution(uint32_t system_id, int64_t micros);
DF_API int32_t df_scheduler_policies_quota_exceeded(uint32_t system_id);
DF_API int64_t df_scheduler_policies_total_micros(uint32_t system_id);
DF_API int32_t df_scheduler_policies_quota_violations(uint32_t system_id);
DF_API void    df_scheduler_policies_reset_tick_stats(void);

DF_API int32_t df_scheduler_policies_order_by_priority(
    const uint32_t* in_ids, uint32_t in_count,
    uint32_t* out_ids, int32_t out_capacity);

DF_API void    df_scheduler_policies_clear(void);

/*
 * Preferred core of a system, -1 for none. Stored only: no thread is bound.
 */
DF_API int32_t df_scheduler_policies_set_affinity(uint32_t system_id, int32_t affinity_core_id);
DF_API int32_t df_scheduler_policies_get_affinity(uint32_t system_id);

/*
 * Work-stealing flag, enabled by default. Stored only: nothing reads it to
 * schedule.
 */
DF_API int32_t df_scheduler_work_stealing_enabled(void);
DF_API void    df_scheduler_set_work_stealing_enabled(int32_t enabled);

/*
 * Barrier type of a static phase: 0 = Full (default), 1 = Partial, 2 = None.
 * Stored per phase index.
 */
DF_API int32_t df_scheduler_set_phase_barrier(int32_t phase_index, int32_t barrier_type);
DF_API int32_t df_scheduler_get_phase_barrier(int32_t phase_index);

/*
 * Trace ring buffer and scheduler intrinsics.
 *
 * The trace is off by default; a dump returns the most recent events first.
 * event_type: 0=SystemWoken, 1=SystemDispatched, 2=SystemCompleted,
 * 3=PhaseStarted, 4=PhaseCompleted, 5=QuotaViolation, 6=FilterHit,
 * 7=FilterMiss.
 *
 * suspend, resume and panic_halt set flags that callers read; the library
 * stops no work of its own because of them.
 */

typedef struct {
    int32_t  event_type;
    uint32_t arg0;
    uint32_t arg1;
    int64_t  timestamp_micros;
    int64_t  value;
} df_trace_event;

DF_API void    df_scheduler_trace_set_enabled(int32_t enabled);
DF_API int32_t df_scheduler_trace_enabled(void);
DF_API void    df_scheduler_trace_push(int32_t event_type, uint32_t arg0, uint32_t arg1,
                                        int64_t timestamp_micros, int64_t value);
DF_API int32_t df_scheduler_trace_dump(df_trace_event* out_buffer, int32_t out_capacity);
DF_API int32_t df_scheduler_trace_event_count(void);
DF_API void    df_scheduler_trace_clear(void);

DF_API void    df_scheduler_suspend(void);
DF_API void    df_scheduler_resume(void);
DF_API int32_t df_scheduler_is_suspended(void);
DF_API void    df_scheduler_panic_halt(const char* message);
DF_API int32_t df_scheduler_is_panic(void);
DF_API int32_t df_scheduler_snapshot(char* out_buffer, int32_t out_capacity);
DF_API void    df_scheduler_intrinsics_reset(void);

/*
 * State-change filter (K-L13): tells a commit path cheaply whether a component
 * type has a subscriber. A type id of 256 or above cannot be subscribed and is
 * always reported as possibly subscribed.
 */
DF_API int32_t df_state_filter_may_have_subscribers(uint32_t component_type_id);
DF_API int32_t df_state_filter_has_entity_specific_subscriber(uint32_t component_type_id, uint32_t entity_id);

DF_API int32_t df_state_filter_subscribe_type(uint32_t component_type_id, uint32_t subscriber_system_id);
DF_API int32_t df_state_filter_subscribe_entity(uint32_t component_type_id, uint32_t entity_id, uint32_t subscriber_system_id);
DF_API int32_t df_state_filter_unsubscribe_type(uint32_t component_type_id, uint32_t subscriber_system_id);
DF_API int32_t df_state_filter_unsubscribe_entity(uint32_t component_type_id, uint32_t entity_id, uint32_t subscriber_system_id);

DF_API int32_t df_state_filter_type_wide_subscriber_count(uint32_t component_type_id);
DF_API int32_t df_state_filter_entity_subscriber_count(uint32_t component_type_id);

DF_API void    df_state_filter_clear(void);

// For one committed entity: when the filter reports a subscriber for the type,
// fires the StateChange wake in the wake registry. A batch flush does not call
// it: the caller does.
DF_API void    df_native_world_commit_hook(uint32_t component_type_id, uint32_t entity_id);

/*
 * Batched callback (K-L12): one reverse P/Invoke for a whole batch of managed
 * systems. The callback takes blittable arguments only and lets no managed
 * exception out (KERNEL_ARCHITECTURE section 5, C ABI conventions). A batch
 * without user_data gets the one given at registration.
 */

typedef struct {
    const uint32_t* system_ids;
    uint32_t        count;
    float           delta;
    void*           user_data;
} df_managed_system_batch;

typedef void (*df_managed_batch_fn)(const df_managed_system_batch* batch);

DF_API void    df_scheduler_register_managed_callback(df_managed_batch_fn cb, void* user_data);
DF_API int32_t df_scheduler_dispatch_managed_batch(const df_managed_system_batch* batch);
DF_API int32_t df_scheduler_managed_callback_registered(void);
DF_API void    df_scheduler_clear_managed_callback(void);

/*
 * Named memory regions inside the process. map returns a pointer into the
 * region, valid until destroy or clear. register_writer records the writer;
 * nothing enforces that only it writes.
 */
DF_API int32_t df_shm_create(uint32_t region_id, int32_t size_bytes);
DF_API void*   df_shm_map(uint32_t region_id);
DF_API int32_t df_shm_size(uint32_t region_id);
DF_API int32_t df_shm_unmap(uint32_t region_id);
DF_API int32_t df_shm_destroy(uint32_t region_id);
DF_API int32_t df_shm_register_writer(uint32_t region_id, uint32_t writer_system_id);
DF_API int32_t df_shm_writer(uint32_t region_id);
DF_API int32_t df_shm_region_count(void);
DF_API void    df_shm_clear(void);

/*
 * One scheduling step (K-L12, K-L13): fires the timer wakes of current_tick,
 * drains the runqueue and computes the per-tick graph of what it held, read
 * through the df_scheduler_per_tick_phase_* calls. It dispatches nothing. Other
 * wakes fired since the last call are in the runqueue already.
 */
DF_API int32_t df_scheduler_tick_begin(uint64_t current_tick);

#ifdef __cplusplus
}
#endif

#endif /* DF_CAPI_H */
