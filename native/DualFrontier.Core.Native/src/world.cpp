#include "world.h"
#include "compute_dispatch.h"
#include "compute_pipeline.h"

#include <algorithm>
#include <cstring>
#include <stdexcept>

namespace dualfrontier {

World::World() {
    versions_.assign(kInitialCapacity, 0);
    vulkan_attachment_ = std::make_unique<VulkanAttachment>();
    compute_pipelines_ = std::make_unique<ComputePipelineRegistry>();
}

World::~World() {
    // Both steps need the device pointer of vulkan_attachment_, and the device
    // must still be alive.
    if (vulkan_attachment_) {
        if (compute_pipelines_) {
            compute_pipelines_->clear(*vulkan_attachment_);
        }
        release_dispatch_resources(*vulkan_attachment_);
    }
}

void World::attach_vulkan(void* instance, void* physical_device, void* device,
                          void* async_compute_queue, uint32_t async_compute_queue_family_index)
{
    vulkan_attachment_->instance = instance;
    vulkan_attachment_->physical_device = physical_device;
    vulkan_attachment_->device = device;
    vulkan_attachment_->async_compute_queue = async_compute_queue;
    vulkan_attachment_->async_compute_queue_family_index = async_compute_queue_family_index;
    vulkan_attachment_->attached = (device != nullptr);
}

bool World::has_vulkan_attached() const noexcept {
    return vulkan_attachment_ && vulkan_attachment_->attached;
}

ComputePipelineRegistry& World::compute_pipelines() noexcept {
    return *compute_pipelines_;
}

int32_t World::compute_pipeline_count() const noexcept {
    return compute_pipelines_ ? compute_pipelines_->count() : 0;
}

const VulkanAttachment& World::vulkan_attachment() const noexcept {
    return *vulkan_attachment_;
}

EntityId World::create_entity() {
    std::lock_guard<std::mutex> guard(mutation_mutex_);

    // Recycling touches free_slots_/live_count_ only — it neither writes
    // versions_ nor reallocates it — so it is SAFE under a held versions view
    // and is not fenced.
    if (!free_slots_.empty()) {
        const int32_t recycled = free_slots_.back();
        free_slots_.pop_back();
        ++live_count_;
        return EntityId{recycled, versions_[recycled]};
    }

    if (static_cast<std::size_t>(next_index_) >= versions_.size()) {
        // GROWTH IS REQUIRED, and only here. resize reallocates the buffer a
        // versions view hands out as a raw pointer, so this is the one path a
        // live view must fence. The world
        // stays intact and the caller sees the request rejected (the C ABI
        // wrapper turns this into the 0 sentinel; the managed wrapper raises it
        // to an exception rather than returning a silent Invalid). Component
        // spans are deliberately NOT consulted — creation under a plain
        // component span is legal.
        if (active_version_views_.load(std::memory_order_acquire) > 0) {
            throw std::logic_error(
                "Cannot grow the entity table while a versions view is held — "
                "the resize would invalidate the view's pointer");
        }
        versions_.resize(versions_.size() * 2, 0);
    }

    const int32_t index = next_index_++;
    ++live_count_;
    return EntityId{index, versions_[index]};
}

bool World::is_alive(EntityId id) const noexcept {
    if (id.index <= 0) return false;
    if (static_cast<std::size_t>(id.index) >= versions_.size()) return false;
    // A tombstoned slot holds no entity at all: the row is awaiting
    // flush_destroyed and the version it will carry on recycle has not been
    // issued to anyone. Rejecting the whole slot is what makes the tombstone
    // "never-matching" — otherwise an id reconstructed from the versions view
    // during the pending window would equal the sentinel and read ALIVE.
    if (versions_[id.index] < 0) return false;
    return id.version == versions_[id.index];
}

int32_t World::entity_count() const noexcept {
    return live_count_;
}

void World::destroy_entity(EntityId id) {
    std::lock_guard<std::mutex> guard(mutation_mutex_);

    if (active_spans_.load(std::memory_order_acquire) > 0 ||
        active_batches_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while spans or batches are active");
    }
    // K-L22: a destroy rewrites versions_[index], which is CONTENT a live
    // versions view is reading. Refuse rather than let a reader observe a torn
    // generation mid-iteration.
    if (active_version_views_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while a versions view is held");
    }
    if (!is_alive(id)) return;

    // A tombstone, not an increment. The component row survives
    // until flush_destroyed, so a span acquired in this window still contains it.
    // Writing v+1 here would make the versions view hand back the very pair that
    // create_entity will later mint for the recycled slot: is_alive would accept
    // it, and the ABA law (IDENTITY_AND_ABI_CONTRACT section 1 note 1 -- a pair is
    // issued at most once per world lifetime) would be broken by an id nobody had
    // been issued yet. A negative sentinel is issuable by nothing (versions start
    // at 0 and only grow) and is_alive rejects the whole slot while it is
    // negative. flush_destroyed lifts it to the real v+1 immediately before the
    // slot becomes recyclable.
    pending_destroy_.push_back(id);
    versions_[id.index] = kTombstoneVersion;
    --live_count_;
}

void World::flush_destroyed() {
    std::lock_guard<std::mutex> guard(mutation_mutex_);

    if (active_spans_.load(std::memory_order_acquire) > 0 ||
        active_batches_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while spans or batches are active");
    }
    // K-L22: the flush returns indices to the free list, which is the
    // step that makes a slot recyclable by the next create_entity. A view held
    // across it would be reading a table whose slots are about to be reissued.
    if (active_version_views_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while a versions view is held");
    }
    for (const EntityId id : pending_destroy_) {
        for (auto& [type_id, store] : stores_) {
            (void)type_id;
            store->remove(id.index);
        }
        // Lift the tombstone to the destroyed entity's successor version BEFORE
        // free-listing, so the slot is recyclable and create_entity mints
        // (index, v+1) -- a pair that was never observable while the row was
        // pending. pending_destroy_ carries the ORIGINAL id, so v is exact.
        versions_[id.index] = id.version + 1;
        free_slots_.push_back(id.index);
    }
    pending_destroy_.clear();
}

void World::add_component(EntityId id, uint32_t type_id, const void* data,
                          int32_t size) {
    if (active_spans_.load(std::memory_order_acquire) > 0 ||
        active_batches_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while spans or batches are active");
    }
    if (!is_alive(id)) return;
    RawComponentStore* store = get_or_create_store(type_id, size);
    store->add(id.index, data, size);
}

bool World::has_component(EntityId id, uint32_t type_id) const noexcept {
    if (!is_alive(id)) return false;
    const RawComponentStore* store = find_store(type_id);
    if (!store) return false;
    return store->has(id.index);
}

bool World::get_component(EntityId id, uint32_t type_id, void* out_data,
                          int32_t size) const noexcept {
    if (!is_alive(id)) return false;
    const RawComponentStore* store = find_store(type_id);
    if (!store) return false;
    return store->get(id.index, out_data, size);
}

void World::remove_component(EntityId id, uint32_t type_id) {
    if (active_spans_.load(std::memory_order_acquire) > 0 ||
        active_batches_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while spans or batches are active");
    }
    if (!is_alive(id)) return;
    auto it = stores_.find(type_id);
    if (it == stores_.end()) return;
    it->second->remove(id.index);
}

int32_t World::component_count(uint32_t type_id) const noexcept {
    const RawComponentStore* store = find_store(type_id);
    return store ? store->count() : 0;
}

void World::add_components_bulk(const EntityId* entities, uint32_t type_id,
                                const void* component_data,
                                int32_t component_size, int32_t count) {
    if (active_spans_.load(std::memory_order_acquire) > 0 ||
        active_batches_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot mutate while spans or batches are active");
    }
    if (!entities || !component_data || component_size <= 0 || count <= 0) {
        return;
    }

    RawComponentStore* store = get_or_create_store(type_id, component_size);
    const uint8_t* data_bytes = static_cast<const uint8_t*>(component_data);

    for (int32_t i = 0; i < count; ++i) {
        if (!is_alive(entities[i])) continue;  // skip dead entities silently
        store->add(entities[i].index,
                   data_bytes + static_cast<std::size_t>(i) * component_size,
                   component_size);
    }
}

int32_t World::get_components_bulk(const EntityId* entities, uint32_t type_id,
                                   void* out_data, int32_t component_size,
                                   int32_t count) const noexcept {
    if (!entities || !out_data || component_size <= 0 || count <= 0) return 0;

    const RawComponentStore* store = find_store(type_id);
    uint8_t* out_bytes = static_cast<uint8_t*>(out_data);

    if (!store) {
        // Deterministic output: zero-fill all slots, return 0.
        std::memset(out_bytes, 0,
                    static_cast<std::size_t>(count) * component_size);
        return 0;
    }

    int32_t successful = 0;
    for (int32_t i = 0; i < count; ++i) {
        uint8_t* slot = out_bytes +
                        static_cast<std::size_t>(i) * component_size;
        if (!is_alive(entities[i])) {
            std::memset(slot, 0, component_size);
            continue;
        }
        if (store->get(entities[i].index, slot, component_size)) {
            ++successful;
        } else {
            std::memset(slot, 0, component_size);
        }
    }
    return successful;
}

bool World::acquire_span(uint32_t type_id, const void** out_dense_ptr,
                         const int32_t** out_indices_ptr,
                         int32_t* out_count) {
    if (!out_dense_ptr || !out_indices_ptr || !out_count) return false;

    // The counters rise before a pointer is read, and an empty span counts too:
    // release_span cannot tell it from another.
    active_spans_.fetch_add(1, std::memory_order_acq_rel);
    auto it = stores_.find(type_id);
    RawComponentStore* store = it == stores_.end() ? nullptr : it->second.get();
    if (store) {
        store->open_span();
    } else {
        std::lock_guard<std::mutex> guard(storeless_spans_mutex_);
        ++storeless_spans_[type_id];
    }

    if (!store || store->count() == 0) {
        *out_dense_ptr = nullptr;
        *out_indices_ptr = nullptr;
        *out_count = 0;
        return true;
    }

    *out_dense_ptr = store->dense_data();
    *out_indices_ptr = store->dense_indices().data();
    *out_count = store->count();
    return true;
}

void World::release_span(uint32_t type_id) {
    auto it = stores_.find(type_id);
    if (it != stores_.end()) {
        it->second->close_span();
    } else {
        std::lock_guard<std::mutex> guard(storeless_spans_mutex_);
        auto open = storeless_spans_.find(type_id);
        if (open != storeless_spans_.end() && --open->second == 0) {
            storeless_spans_.erase(open);
        }
    }

    int32_t prev = active_spans_.fetch_sub(1, std::memory_order_release);
    // Underflow guard: clamp to 0 if released more than acquired.
    if (prev <= 0) {
        active_spans_.store(0, std::memory_order_release);
    }
}

bool World::acquire_versions(const int32_t** out_versions_ptr,
                             int32_t* out_count) {
    if (!out_versions_ptr || !out_count) return false;

    // The SAME mutex create_entity / destroy_entity / flush_destroyed take.
    // Publishing the pointer and raising the counter must
    // not be a check-then-act pair against a concurrent create: a create that
    // observed zero could otherwise resize versions_ after this function had
    // already handed out data(), leaving every managed ReadOnlySpan<int> backed
    // by freed storage. Increment FIRST, then publish, both inside the section.
    std::lock_guard<std::mutex> guard(mutation_mutex_);
    active_version_views_.fetch_add(1, std::memory_order_acq_rel);

    // versions_ is never empty (the ctor assigns kInitialCapacity zeroes), so
    // unlike acquire_span there is no empty-store branch: data() is always a
    // real pointer and the count is always the table size.
    *out_versions_ptr = versions_.data();
    *out_count = static_cast<int32_t>(versions_.size());
    return true;
}

void World::release_versions() {
    std::lock_guard<std::mutex> guard(mutation_mutex_);
    int32_t prev = active_version_views_.fetch_sub(1, std::memory_order_acq_rel);
    // Underflow guard, mirroring release_span: a double release is tolerated
    // and clamps to 0 rather than leaving the counter negative -- a negative
    // counter would silently re-open the create_entity guard.
    if (prev <= 0) {
        active_version_views_.store(0, std::memory_order_release);
    }
}

bool World::register_component_type(uint32_t type_id, int32_t component_size) {
    if (type_id == 0) {
        throw std::invalid_argument("type_id 0 is reserved");
    }
    if (component_size <= 0) {
        throw std::invalid_argument("component_size must be > 0");
    }
    auto it = stores_.find(type_id);
    if (it != stores_.end()) {
        if (it->second->component_size() != component_size) {
            throw std::invalid_argument(
                "type_id already registered with different component_size");
        }
        return true;  // idempotent
    }
    create_store(type_id, component_size);
    return true;
}

RawComponentStore* World::get_or_create_store(uint32_t type_id, int32_t size) {
    auto it = stores_.find(type_id);
    if (it != stores_.end()) {
        return it->second.get();
    }
    return create_store(type_id, size);
}

RawComponentStore* World::create_store(uint32_t type_id, int32_t size) {
    // A span may be older than the store. Its release will come to the store, so
    // the store starts with it.
    std::lock_guard<std::mutex> guard(storeless_spans_mutex_);
    auto open = storeless_spans_.find(type_id);
    const int32_t spans = open == storeless_spans_.end() ? 0 : open->second;
    auto [it, _] = stores_.emplace(
        type_id, std::make_unique<RawComponentStore>(size, spans));
    if (open != storeless_spans_.end()) storeless_spans_.erase(open);
    return it->second.get();
}

RawComponentStore* World::store_for_batch(uint32_t type_id, int32_t size) {
    auto it = stores_.find(type_id);
    if (it != stores_.end()) {
        if (it->second->component_size() != size) {
            throw std::invalid_argument("The batch and the store differ in component size");
        }
        if (it->second->has_open_span()) {
            throw std::logic_error("Cannot apply a batch while a span of its component is open");
        }
        return it->second.get();
    }
    // A new store changes the table in which every span finds its own.
    if (active_spans_.load(std::memory_order_acquire) > 0) {
        throw std::logic_error("Cannot create a component store while spans are open");
    }
    return create_store(type_id, size);
}

const RawComponentStore* World::find_store(uint32_t type_id) const noexcept {
    auto it = stores_.find(type_id);
    return it == stores_.end() ? nullptr : it->second.get();
}

void World::mark_bootstrapped() {
    bool expected = false;
    if (!bootstrapped_.compare_exchange_strong(
            expected, true, std::memory_order_acq_rel)) {
        throw std::logic_error("World: double bootstrap detected");
    }
}

WriteBatch::WriteBatch(World* world, uint32_t type_id, int32_t component_size)
    : world_(world)
    , type_id_(type_id)
    , component_size_(component_size)
    , cancelled_(false)
    , flushed_(false) {
    if (!world_) {
        throw std::invalid_argument("world is null");
    }
    if (type_id_ == 0) {
        throw std::invalid_argument("type_id 0 is reserved");
    }
    if (component_size_ <= 0) {
        throw std::invalid_argument("component_size must be positive");
    }
    world_->increment_active_batches();
}

WriteBatch::~WriteBatch() {
    if (is_active()) {
        try {
            flush();
        } catch (...) {
            // A destructor cannot report. A caller that has to know calls flush.
        }
    }
    world_->decrement_active_batches();
}

int32_t WriteBatch::record_update(uint64_t entity, const void* data) {
    if (cancelled_ || flushed_) return 0;
    if (!data) return 0;

    EntityId id = unpack_entity(entity);
    try {
        commands_.push_back(WriteCommand{
            CommandKind::Update,
            static_cast<uint32_t>(id.index),
            static_cast<uint32_t>(id.version)});
        const std::size_t old_size = command_data_.size();
        command_data_.resize(old_size +
                             static_cast<std::size_t>(component_size_));
        std::memcpy(command_data_.data() + old_size, data,
                    static_cast<std::size_t>(component_size_));
        return 1;
    } catch (const std::bad_alloc&) {
        return 0;
    }
}

int32_t WriteBatch::record_add(uint64_t entity, const void* data) {
    if (cancelled_ || flushed_) return 0;
    if (!data) return 0;

    EntityId id = unpack_entity(entity);
    try {
        commands_.push_back(WriteCommand{
            CommandKind::Add,
            static_cast<uint32_t>(id.index),
            static_cast<uint32_t>(id.version)});
        const std::size_t old_size = command_data_.size();
        command_data_.resize(old_size +
                             static_cast<std::size_t>(component_size_));
        std::memcpy(command_data_.data() + old_size, data,
                    static_cast<std::size_t>(component_size_));
        return 1;
    } catch (const std::bad_alloc&) {
        return 0;
    }
}

int32_t WriteBatch::record_remove(uint64_t entity) {
    if (cancelled_ || flushed_) return 0;

    EntityId id = unpack_entity(entity);
    try {
        commands_.push_back(WriteCommand{
            CommandKind::Remove,
            static_cast<uint32_t>(id.index),
            static_cast<uint32_t>(id.version)});
        return 1;
    } catch (const std::bad_alloc&) {
        return 0;
    }
}

int32_t WriteBatch::flush() {
    if (cancelled_) {
        throw std::logic_error("Cannot flush cancelled batch");
    }
    if (flushed_) {
        throw std::logic_error("Batch already flushed");
    }

    flushed_ = true;
    if (commands_.empty()) return 0;

    // Without a store there is nothing to update or remove.
    if (!world_->find_store(type_id_) &&
        std::none_of(commands_.begin(), commands_.end(), [](const WriteCommand& cmd) {
            return cmd.kind == CommandKind::Add;
        })) {
        return 0;
    }

    // Asked before the first command, so that a refusal applies nothing.
    RawComponentStore* store = world_->store_for_batch(type_id_, component_size_);

    int32_t successful = 0;
    std::size_t data_offset = 0;

    for (const WriteCommand& cmd : commands_) {
        EntityId id{static_cast<int32_t>(cmd.entity_index),
                    static_cast<int32_t>(cmd.entity_version)};

        // The command keeps the version, so an entity destroyed after it was
        // recorded is found here.
        if (!world_->is_alive(id)) {
            if (cmd.kind == CommandKind::Update ||
                cmd.kind == CommandKind::Add) {
                data_offset += static_cast<std::size_t>(component_size_);
            }
            continue;
        }

        switch (cmd.kind) {
            case CommandKind::Update: {
                // Update is "set if exists". Skip if component absent.
                if (store->has(id.index)) {
                    store->add(id.index, command_data_.data() + data_offset,
                               component_size_);
                    ++successful;
                }
                data_offset += static_cast<std::size_t>(component_size_);
                break;
            }
            case CommandKind::Add: {
                // Add is "set unconditionally" — overwrite if present.
                store->add(id.index, command_data_.data() + data_offset,
                           component_size_);
                ++successful;
                data_offset += static_cast<std::size_t>(component_size_);
                break;
            }
            case CommandKind::Remove: {
                if (store->has(id.index)) {
                    store->remove(id.index);
                    ++successful;
                }
                break;
            }
        }
    }

    return successful;
}

void WriteBatch::cancel() {
    if (flushed_) return;  // Already flushed — cancel is no-op.
    cancelled_ = true;
    commands_.clear();
    command_data_.clear();
}

KeyedMap* World::get_or_create_keyed_map(uint32_t map_id,
                                          int32_t key_size,
                                          int32_t value_size) {
    if (map_id == 0) {
        return nullptr;
    }
    const std::lock_guard<std::mutex> guard(primitives_mutex_);
    auto it = keyed_maps_.find(map_id);
    if (it != keyed_maps_.end()) {
        if (it->second->key_size() != key_size ||
            it->second->value_size() != value_size) {
            throw std::invalid_argument(
                "World::get_or_create_keyed_map: size mismatch on existing id");
        }
        return it->second.get();
    }
    auto inserted = keyed_maps_.emplace(
        map_id, std::make_unique<KeyedMap>(key_size, value_size));
    return inserted.first->second.get();
}

Composite* World::get_or_create_composite(uint32_t composite_id,
                                            int32_t element_size) {
    if (composite_id == 0) {
        return nullptr;
    }
    const std::lock_guard<std::mutex> guard(primitives_mutex_);
    auto it = composites_.find(composite_id);
    if (it != composites_.end()) {
        if (it->second->element_size() != element_size) {
            throw std::invalid_argument(
                "World::get_or_create_composite: size mismatch on existing id");
        }
        return it->second.get();
    }
    auto inserted = composites_.emplace(
        composite_id, std::make_unique<Composite>(element_size));
    return inserted.first->second.get();
}

SetPrimitive* World::get_or_create_set(uint32_t set_id,
                                        int32_t element_size) {
    if (set_id == 0) {
        return nullptr;
    }
    const std::lock_guard<std::mutex> guard(primitives_mutex_);
    auto it = sets_.find(set_id);
    if (it != sets_.end()) {
        if (it->second->element_size() != element_size) {
            throw std::invalid_argument(
                "World::get_or_create_set: size mismatch on existing id");
        }
        return it->second.get();
    }
    auto inserted = sets_.emplace(
        set_id, std::make_unique<SetPrimitive>(element_size));
    return inserted.first->second.get();
}

void World::begin_mod_scope(const std::string& mod_id) {
    string_pool_.begin_mod_scope(mod_id);
}

void World::end_mod_scope(const std::string& mod_id) {
    string_pool_.end_mod_scope(mod_id);
}

void World::clear_mod_scope(const std::string& mod_id) {
    string_pool_.clear_mod_scope(mod_id);
}

int32_t World::register_field(const std::string& field_id, int32_t width, int32_t height, int32_t cell_size)
{
    if (field_id.empty()) {
        throw std::invalid_argument("World::register_field: field_id must be non-empty");
    }
    if (width <= 0 || height <= 0 || cell_size <= 0) {
        throw std::invalid_argument("World::register_field: dimensions and cell_size must be positive");
    }

    auto it = fields_.find(field_id);
    if (it != fields_.end()) {
        // Idempotent: same dimensions = no-op success; mismatch = throw.
        const RawTileField& existing = *it->second;
        if (existing.width() == width && existing.height() == height && existing.cell_size() == cell_size) {
            return 1;
        }
        throw std::invalid_argument("World::register_field: id already registered with different dimensions");
    }

    fields_.emplace(field_id, std::make_unique<RawTileField>(width, height, cell_size));
    return 1;
}

RawTileField* World::get_field(const std::string& field_id) noexcept
{
    auto it = fields_.find(field_id);
    return (it != fields_.end()) ? it->second.get() : nullptr;
}

const RawTileField* World::get_field(const std::string& field_id) const noexcept
{
    auto it = fields_.find(field_id);
    return (it != fields_.end()) ? it->second.get() : nullptr;
}

int32_t World::unregister_field(const std::string& field_id)
{
    auto it = fields_.find(field_id);
    if (it == fields_.end()) return 0;
    fields_.erase(it);
    return 1;
}

} // namespace dualfrontier
