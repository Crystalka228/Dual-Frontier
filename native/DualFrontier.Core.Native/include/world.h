#pragma once

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

#include "component_store.h"
#include "composite.h"
#include "entity_id.h"
#include "keyed_map.h"
#include "set_primitive.h"
#include "string_pool.h"
#include "tile_field.h"

namespace dualfrontier {

class WriteBatch;  // forward declaration for friend access

// Defined in compute_pipeline.h, which this header does not pull in.
struct VulkanAttachment;
class ComputePipelineRegistry;

// One ECS world: entities, type-erased component stores, reference primitives and
// tile fields. Callers reach it only through the C ABI (df_capi.h).
//
// A refused mutation throws std::logic_error; the C ABI catches it.
//
// Component stores, fields and the walks over them take no lock and belong to
// the simulation thread (IDENTITY_AND_ABI_CONTRACT section 3.6, thread affinity).
// What mutation_mutex_ covers is said there.
//
// destroy_entity only marks the entity dead; its component rows stay until
// flush_destroyed. Index 0 is never issued.
class World {
public:
    World();
    ~World();

    EntityId create_entity();
    void     destroy_entity(EntityId id);
    [[nodiscard]] bool is_alive(EntityId id) const noexcept;
    [[nodiscard]] int32_t entity_count() const noexcept;
    void     flush_destroyed();

    void add_component(EntityId id, uint32_t type_id, const void* data,
                       int32_t size);
    [[nodiscard]] bool has_component(EntityId id, uint32_t type_id) const noexcept;
    bool get_component(EntityId id, uint32_t type_id, void* out_data,
                       int32_t size) const noexcept;
    void remove_component(EntityId id, uint32_t type_id);
    [[nodiscard]] int32_t component_count(uint32_t type_id) const noexcept;

    // Bulk forms: a dead entity is skipped on add, and reads as zero bytes on get.
    void add_components_bulk(const EntityId* entities, uint32_t type_id,
                             const void* component_data, int32_t component_size,
                             int32_t count);

    int32_t get_components_bulk(const EntityId* entities, uint32_t type_id,
                                void* out_data, int32_t component_size,
                                int32_t count) const noexcept;

    bool acquire_span(uint32_t type_id, const void** out_dense_ptr,
                      const int32_t** out_indices_ptr, int32_t* out_count);

    void release_span(uint32_t type_id);

    // Read-only view of versions_ (K-L22), indexed by ENTITY INDEX, not by dense
    // position; out_count is the table size, not entity_count().
    //
    // It has a counter of its own because it guards against another thing than a
    // component span does: create_entity may grow versions_ and move the buffer.
    // A span must not block creation, so the span counter cannot serve here.
    //
    // Not noexcept: both lock mutation_mutex_, and locking can throw.
    bool acquire_versions(const int32_t** out_versions_ptr,
                          int32_t* out_count);

    void release_versions();

    [[nodiscard]] int32_t active_version_views_count() const noexcept {
        return active_version_views_.load(std::memory_order_acquire);
    }

    // Creates an empty store. The same pair again succeeds; another size for a
    // known id, a size not above 0 or type_id 0 throws std::invalid_argument.
    bool register_component_type(uint32_t type_id, int32_t component_size);

    [[nodiscard]] int32_t active_spans_count() const noexcept {
        return active_spans_.load(std::memory_order_acquire);
    }

    // While this is above 0, direct mutations are refused.
    [[nodiscard]] int32_t active_batches_count() const noexcept {
        return active_batches_.load(std::memory_order_acquire);
    }

    // Set once df_engine_bootstrap has finished the world. No method of World
    // consults it.
    [[nodiscard]] bool is_bootstrapped() const noexcept {
        return bootstrapped_.load(std::memory_order_acquire);
    }

    // Throws std::logic_error on a second call.
    void mark_bootstrapped();

    // One string pool per world; the others are created on the first use of their
    // id. Id 0 gives nullptr; another size for a known id throws
    // std::invalid_argument.
    //
    // Any thread may call these. An object is never removed or moved, so
    // its pointer is good for the life of the world. Its elements have no lock: they
    // belong to the component that holds the id, and are read and written as that
    // component is (CONCURRENCY_AND_MEMORY_MODEL section 3.1, world storage).
    StringPool& string_pool() noexcept { return string_pool_; }
    KeyedMap*     get_or_create_keyed_map(uint32_t map_id, int32_t key_size, int32_t value_size);
    Composite*    get_or_create_composite(uint32_t composite_id, int32_t element_size);
    SetPrimitive* get_or_create_set(uint32_t set_id, int32_t element_size);

    // Mod ownership of interned strings; the other primitives have no scope.
    void begin_mod_scope(const std::string& mod_id);
    void end_mod_scope(const std::string& mod_id);
    void clear_mod_scope(const std::string& mod_id);

    // Fields are dense 2D grids beside the component stores; a cell is named by
    // field id, x and y, not by an entity (FIELDS section 4, identity and
    // namespacing).
    int32_t register_field(const std::string& field_id, int32_t width, int32_t height, int32_t cell_size);
    RawTileField* get_field(const std::string& field_id) noexcept;
    const RawTileField* get_field(const std::string& field_id) const noexcept;
    int32_t unregister_field(const std::string& field_id);
    [[nodiscard]] int32_t field_count() const noexcept {
        return static_cast<int32_t>(fields_.size());
    }

    // Walks over every component store, fn(type_id, const RawComponentStore&), and
    // every field, fn(const std::string& id, const RawTileField&). Simulation
    // thread only: a walk takes no lock and raises no counter, and fn must not change
    // the world. The order is that of a hash map: rely on none.
    template <typename Fn>
    void for_each_store(Fn&& fn) const {
        for (const auto& [type_id, store] : stores_) fn(type_id, *store);
    }
    template <typename Fn>
    void for_each_field(Fn&& fn) const {
        for (const auto& [id, field] : fields_) fn(id, *field);
    }

    // The Vulkan handles are lent by the managed runtime (K-L19): the world uses
    // them and never destroys them.
    void attach_vulkan(void* instance, void* physical_device, void* device,
                       void* async_compute_queue, uint32_t async_compute_queue_family_index);
    [[nodiscard]] bool has_vulkan_attached() const noexcept;
    [[nodiscard]] ComputePipelineRegistry& compute_pipelines() noexcept;
    [[nodiscard]] int32_t compute_pipeline_count() const noexcept;
    // For callers that create or destroy Vulkan objects on the lent device.
    [[nodiscard]] const VulkanAttachment& vulkan_attachment() const noexcept;

private:
    static constexpr std::size_t kInitialCapacity = 256;

    RawComponentStore* get_or_create_store(uint32_t type_id, int32_t size);
    RawComponentStore* create_store(uint32_t type_id, int32_t size);
    const RawComponentStore* find_store(uint32_t type_id) const noexcept;

    // For WriteBatch: the store its commands go to. Throws std::logic_error while a
    // span of that component is open, and std::invalid_argument for another component size. Spans of other components do not matter: the
    // systems of one phase run in parallel, and each reads and writes its own.
    RawComponentStore* store_for_batch(uint32_t type_id, int32_t size);

    friend class WriteBatch;
    void increment_active_batches() noexcept {
        active_batches_.fetch_add(1, std::memory_order_acq_rel);
    }
    void decrement_active_batches() noexcept {
        active_batches_.fetch_sub(1, std::memory_order_acq_rel);
    }
    // Version of a slot between destroy_entity and flush_destroyed. The rows of
    // the dead entity still exist, so a span can list its index; if the slot held
    // the successor version, the versions view would hand out a pair that
    // create_entity issues only later. No entity has a negative version, and
    // is_alive rejects the slot (IDENTITY_AND_ABI_CONTRACT section 1, note 1).
    static constexpr int32_t kTombstoneVersion = -1;

    // Serializes create_entity, destroy_entity, flush_destroyed and the versions
    // view: handing out the table pointer and raising the view counter must be one
    // step against a create that would move the table. Component add, remove and
    // bulk do not take it.
    std::mutex mutation_mutex_;

    std::vector<int32_t> versions_;
    int32_t next_index_ = 1; // Index 0 is never issued.
    int32_t live_count_ = 0;
    std::vector<int32_t> free_slots_;
    std::vector<EntityId> pending_destroy_;
    std::unordered_map<uint32_t, std::unique_ptr<RawComponentStore>> stores_;
    std::atomic<int32_t> active_spans_{0};
    // Open spans of components that have no store yet, by component type.
    std::mutex storeless_spans_mutex_;
    std::unordered_map<uint32_t, int32_t> storeless_spans_;
    std::atomic<int32_t> active_batches_{0};
    std::atomic<int32_t> active_version_views_{0};
    std::atomic<bool> bootstrapped_{false};

    StringPool string_pool_;  // Has a mutex of its own.

    // Guards the three tables, not the objects in them. A leaf: never held together
    // with another lock.
    std::mutex primitives_mutex_;
    std::unordered_map<uint32_t, std::unique_ptr<KeyedMap>> keyed_maps_;
    std::unordered_map<uint32_t, std::unique_ptr<Composite>> composites_;
    std::unordered_map<uint32_t, std::unique_ptr<SetPrimitive>> sets_;

    std::unordered_map<std::string, std::unique_ptr<RawTileField>> fields_;

    // Pointers, so that this header needs no compute_pipeline.h.
    std::unique_ptr<VulkanAttachment> vulkan_attachment_;
    std::unique_ptr<ComputePipelineRegistry> compute_pipelines_;
};

// Collects mutations of one component type and applies them together (K-L7).
//
//   * record_* copy the data; nothing is checked against the world yet.
//   * flush applies the commands in the order they were recorded, skips those of
//     dead entities and updates or removes of an absent component, and returns
//     how many applied.
//   * cancel drops them.
//   * the destructor flushes unless one of the two was called.
//
// A flush throws std::logic_error, and applies nothing, while a span of the same
// component is open. The destructor cannot pass that on.
//
// While any batch lives, direct mutations of the world throw std::logic_error.
// Several batches may live at once; their flushes do not block each other.

enum class CommandKind : uint8_t {
    Update = 1,
    Add = 2,
    Remove = 3,
};

struct WriteCommand {
    CommandKind kind;
    uint32_t entity_index;
    uint32_t entity_version;
};

class WriteBatch {
public:
    WriteBatch(World* world, uint32_t type_id, int32_t component_size);
    ~WriteBatch();

    WriteBatch(const WriteBatch&) = delete;
    WriteBatch& operator=(const WriteBatch&) = delete;
    WriteBatch(WriteBatch&&) = delete;
    WriteBatch& operator=(WriteBatch&&) = delete;

    int32_t record_update(uint64_t entity, const void* data);
    int32_t record_add(uint64_t entity, const void* data);
    int32_t record_remove(uint64_t entity);

    int32_t flush();
    void cancel();

    bool is_active() const noexcept { return !cancelled_ && !flushed_; }
    int32_t command_count() const noexcept {
        return static_cast<int32_t>(commands_.size());
    }

private:
    World* world_;
    uint32_t type_id_;
    int32_t component_size_;
    std::vector<WriteCommand> commands_;
    std::vector<uint8_t> command_data_;
    bool cancelled_;
    bool flushed_;
};

} // namespace dualfrontier
