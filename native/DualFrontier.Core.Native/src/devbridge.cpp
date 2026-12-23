// The native provider of the development bridge (df_devbridge.h): read-only
// answers about the raw storage of one world. Built only with the CMake option
// DF_DEVBRIDGE.

#include "df_devbridge.h"

#include <algorithm>
#include <cstddef>
#include <cstring>
#include <string>
#include <type_traits>
#include <utility>
#include <vector>

#include "entity_id.h"
#include "world.h"

using dualfrontier::EntityId;
using dualfrontier::pack_entity;
using dualfrontier::RawComponentStore;
using dualfrontier::RawTileField;
using dualfrontier::unpack_entity;
using dualfrontier::World;

namespace {

// The layout the header promises. The managed mirror is held to the header by a
// test; these hold the compiler to it.
#define DF_LAYOUT(type, size)                                             \
    static_assert(std::is_standard_layout_v<type> && sizeof(type) == (size), \
                  "size of " #type)
#define DF_FIELD(type, field, offset) \
    static_assert(offsetof(type, field) == (offset), "offset of " #type "." #field)

static_assert(sizeof(void*) == 8, "the bridge is described for 64-bit processes");

DF_LAYOUT(df_devbridge_table, 24);
DF_FIELD(df_devbridge_table, struct_size, 0);
DF_FIELD(df_devbridge_table, version, 4);
DF_FIELD(df_devbridge_table, ctx, 8);
DF_FIELD(df_devbridge_table, call, 16);

DF_LAYOUT(df_devbridge_list, 8);
DF_FIELD(df_devbridge_list, count, 0);
DF_FIELD(df_devbridge_list, total, 4);

DF_LAYOUT(df_devbridge_entity_count, 4);
DF_FIELD(df_devbridge_entity_count, alive, 0);

DF_LAYOUT(df_devbridge_component_type, 12);
DF_FIELD(df_devbridge_component_type, type_id, 0);
DF_FIELD(df_devbridge_component_type, component_size, 4);
DF_FIELD(df_devbridge_component_type, row_count, 8);

DF_LAYOUT(df_devbridge_entities_with_request, 12);
DF_FIELD(df_devbridge_entities_with_request, type_id, 0);
DF_FIELD(df_devbridge_entities_with_request, offset, 4);
DF_FIELD(df_devbridge_entities_with_request, limit, 8);

DF_LAYOUT(df_devbridge_component_bytes_request, 16);
DF_FIELD(df_devbridge_component_bytes_request, entity, 0);
DF_FIELD(df_devbridge_component_bytes_request, type_id, 8);
DF_FIELD(df_devbridge_component_bytes_request, reserved, 12);

DF_LAYOUT(df_devbridge_field, 20);
DF_FIELD(df_devbridge_field, record_size, 0);
DF_FIELD(df_devbridge_field, width, 4);
DF_FIELD(df_devbridge_field, height, 8);
DF_FIELD(df_devbridge_field, cell_size, 12);
DF_FIELD(df_devbridge_field, name_length, 16);

DF_LAYOUT(df_devbridge_hello, 16);
DF_FIELD(df_devbridge_hello, contract_version, 0);
DF_FIELD(df_devbridge_hello, abi_version, 4);
DF_FIELD(df_devbridge_hello, process_id, 8);
DF_FIELD(df_devbridge_hello, has_native_provider, 12);

DF_LAYOUT(df_devbridge_log_tail_request, 8);
DF_FIELD(df_devbridge_log_tail_request, max_lines, 0);
DF_FIELD(df_devbridge_log_tail_request, filter_length, 4);

DF_LAYOUT(df_devbridge_sim_state, 16);
DF_FIELD(df_devbridge_sim_state, tick, 0);
DF_FIELD(df_devbridge_sim_state, pause_owners, 8);
DF_FIELD(df_devbridge_sim_state, ticks_run, 12);

DF_LAYOUT(df_devbridge_sim_step_request, 4);
DF_FIELD(df_devbridge_sim_step_request, ticks, 0);

DF_LAYOUT(df_devbridge_component_read_request, 16);
DF_FIELD(df_devbridge_component_read_request, entity, 0);
DF_FIELD(df_devbridge_component_read_request, name_length, 8);
DF_FIELD(df_devbridge_component_read_request, reserved, 12);

DF_LAYOUT(df_devbridge_entity_query_request, 16);
DF_FIELD(df_devbridge_entity_query_request, offset, 0);
DF_FIELD(df_devbridge_entity_query_request, limit, 4);
DF_FIELD(df_devbridge_entity_query_request, name_length, 8);
DF_FIELD(df_devbridge_entity_query_request, reserved, 12);

DF_LAYOUT(df_devbridge_frame, 32);
DF_FIELD(df_devbridge_frame, width, 0);
DF_FIELD(df_devbridge_frame, height, 4);
DF_FIELD(df_devbridge_frame, row_bytes, 8);
DF_FIELD(df_devbridge_frame, format, 12);
DF_FIELD(df_devbridge_frame, tick, 16);
DF_FIELD(df_devbridge_frame, frame_index, 24);

DF_LAYOUT(df_devbridge_camera, 20);
DF_FIELD(df_devbridge_camera, x, 0);
DF_FIELD(df_devbridge_camera, y, 4);
DF_FIELD(df_devbridge_camera, zoom, 8);
DF_FIELD(df_devbridge_camera, viewport_width, 12);
DF_FIELD(df_devbridge_camera, viewport_height, 16);

DF_LAYOUT(df_devbridge_camera_set_request, 12);
DF_FIELD(df_devbridge_camera_set_request, x, 0);
DF_FIELD(df_devbridge_camera_set_request, y, 4);
DF_FIELD(df_devbridge_camera_set_request, zoom, 8);

DF_LAYOUT(df_devbridge_message, 16);
DF_FIELD(df_devbridge_message, payload_length, 0);
DF_FIELD(df_devbridge_message, op, 4);
DF_FIELD(df_devbridge_message, request_id, 8);
DF_FIELD(df_devbridge_message, status, 12);

#undef DF_FIELD
#undef DF_LAYOUT

constexpr uint32_t kVersion =
    (DF_DEVBRIDGE_VERSION_MAJOR << 16) | DF_DEVBRIDGE_VERSION_MINOR;

// The caller's request bytes, which need not be aligned.
struct Request {
    const void* bytes;
    uint32_t length;

    template <typename T>
    df_status read(T& value) const {
        if (length != sizeof(T)) return DF_ERR_SIZE_MISMATCH;
        if (!bytes) return DF_ERR_INVALID_ARGUMENT;
        std::memcpy(&value, bytes, sizeof(T));
        return DF_OK;
    }

    df_status none() const { return length == 0 ? DF_OK : DF_ERR_SIZE_MISMATCH; }
};

// The caller's reply buffer. A reply is offered whole, so one that does not fit
// leaves the buffer as it was.
struct Reply {
    void* bytes;
    uint32_t capacity;
    uint32_t* length;

    df_status reserve(std::size_t size) const {
        if (size > UINT32_MAX) return DF_FAIL_PROVIDER;
        *length = static_cast<uint32_t>(size);
        return size <= capacity ? DF_OK : DF_COND_BUFFER_TOO_SMALL;
    }

    df_status write(const void* data, std::size_t size) const {
        const df_status status = reserve(size);
        if (status == DF_OK && size > 0) std::memcpy(bytes, data, size);
        return status;
    }

    template <typename Item>
    df_status write_list(const std::vector<Item>& items, uint32_t total) const {
        const df_devbridge_list head{static_cast<uint32_t>(items.size()), total};
        const df_status status = reserve(sizeof(head) + items.size() * sizeof(Item));
        if (status != DF_OK) return status;
        auto* to = static_cast<unsigned char*>(bytes);
        std::memcpy(to, &head, sizeof(head));
        if (!items.empty()) {
            std::memcpy(to + sizeof(head), items.data(), items.size() * sizeof(Item));
        }
        return DF_OK;
    }
};

const RawComponentStore* find_store(const World& world, uint32_t type_id) {
    const RawComponentStore* found = nullptr;
    world.for_each_store([&](uint32_t id, const RawComponentStore& store) {
        if (id == type_id) found = &store;
    });
    return found;
}

// Holds the versions view for a scope; the view must be given back on every path.
class VersionsView {
public:
    explicit VersionsView(World& world) : world_(world) {
        world_.acquire_versions(&versions_, &count_);
    }
    ~VersionsView() { world_.release_versions(); }
    VersionsView(const VersionsView&) = delete;
    VersionsView& operator=(const VersionsView&) = delete;

    int32_t operator[](int32_t index) const {
        return index < count_ ? versions_[index] : -1;
    }

private:
    World& world_;
    const int32_t* versions_ = nullptr;
    int32_t count_ = 0;
};

df_status entity_count(const World& world, const Request& req, const Reply& out) {
    if (const df_status status = req.none(); status != DF_OK) return status;
    const df_devbridge_entity_count reply{static_cast<uint32_t>(world.entity_count())};
    return out.write(&reply, sizeof(reply));
}

df_status component_types(const World& world, const Request& req, const Reply& out) {
    if (const df_status status = req.none(); status != DF_OK) return status;
    std::vector<df_devbridge_component_type> items;
    world.for_each_store([&](uint32_t id, const RawComponentStore& store) {
        items.push_back({id, static_cast<uint32_t>(store.component_size()),
                         static_cast<uint32_t>(store.count())});
    });
    // The walk has no order; the contract promises one.
    std::sort(items.begin(), items.end(),
              [](const auto& a, const auto& b) { return a.type_id < b.type_id; });
    return out.write_list(items, static_cast<uint32_t>(items.size()));
}

df_status entities_with(World& world, const Request& req, const Reply& out) {
    df_devbridge_entities_with_request ask;
    if (const df_status status = req.read(ask); status != DF_OK) return status;
    const RawComponentStore* store = find_store(world, ask.type_id);
    if (!store) return DF_COND_NOT_FOUND;

    std::vector<EntityId> alive;
    {
        const VersionsView versions(world);
        const int32_t* indices = store->dense_indices().data();
        for (int32_t i = 0; i < store->count(); ++i) {
            // Negative: the entity is dead and its row awaits the flush (K-L22).
            const int32_t version = versions[indices[i]];
            if (version >= 0) alive.push_back(EntityId{indices[i], version});
        }
    }
    std::sort(alive.begin(), alive.end(),
              [](const EntityId& a, const EntityId& b) { return a.index < b.index; });

    const std::size_t first = std::min<std::size_t>(ask.offset, alive.size());
    const std::size_t count = std::min<std::size_t>(ask.limit, alive.size() - first);
    std::vector<uint64_t> page;
    page.reserve(count);
    for (std::size_t i = first; i < first + count; ++i) {
        page.push_back(pack_entity(alive[i]));
    }
    return out.write_list(page, static_cast<uint32_t>(alive.size()));
}

df_status component_bytes(const World& world, const Request& req, const Reply& out) {
    df_devbridge_component_bytes_request ask;
    if (const df_status status = req.read(ask); status != DF_OK) return status;
    if (ask.reserved != 0) return DF_ERR_INVALID_ARGUMENT;
    const EntityId entity = unpack_entity(ask.entity);
    if (!world.has_component(entity, ask.type_id)) return DF_COND_NOT_FOUND;

    const int32_t size = find_store(world, ask.type_id)->component_size();
    const df_status status = out.reserve(static_cast<std::size_t>(size));
    if (status != DF_OK) return status;
    return world.get_component(entity, ask.type_id, out.bytes, size) ? DF_OK
                                                                     : DF_FAIL_PROVIDER;
}

df_status fields(const World& world, const Request& req, const Reply& out) {
    if (const df_status status = req.none(); status != DF_OK) return status;
    std::vector<std::pair<const std::string*, const RawTileField*>> found;
    world.for_each_field([&](const std::string& id, const RawTileField& field) {
        found.emplace_back(&id, &field);
    });
    std::sort(found.begin(), found.end(),
              [](const auto& a, const auto& b) { return *a.first < *b.first; });

    const df_devbridge_list head{static_cast<uint32_t>(found.size()),
                                 static_cast<uint32_t>(found.size())};
    std::vector<unsigned char> reply(sizeof(head));
    std::memcpy(reply.data(), &head, sizeof(head));
    for (const auto& [name, field] : found) {
        const std::size_t size =
            (sizeof(df_devbridge_field) + name->size() + 3) / 4 * 4;
        const df_devbridge_field record{static_cast<uint32_t>(size),
                                        static_cast<uint32_t>(field->width()),
                                        static_cast<uint32_t>(field->height()),
                                        static_cast<uint32_t>(field->cell_size()),
                                        static_cast<uint32_t>(name->size())};
        const std::size_t at = reply.size();
        reply.resize(at + size, 0);
        std::memcpy(reply.data() + at, &record, sizeof(record));
        std::memcpy(reply.data() + at + sizeof(record), name->data(), name->size());
    }
    return out.write(reply.data(), reply.size());
}

df_status dispatch(World& world, uint32_t op, const Request& req, const Reply& out) {
    switch (op) {
        case DF_DEVBRIDGE_OP_WORLD_ENTITY_COUNT:    return entity_count(world, req, out);
        case DF_DEVBRIDGE_OP_WORLD_COMPONENT_TYPES: return component_types(world, req, out);
        case DF_DEVBRIDGE_OP_WORLD_ENTITIES_WITH:   return entities_with(world, req, out);
        case DF_DEVBRIDGE_OP_WORLD_COMPONENT_BYTES: return component_bytes(world, req, out);
        case DF_DEVBRIDGE_OP_WORLD_FIELDS:          return fields(world, req, out);
        default:                                    return DF_ERR_UNSUPPORTED;
    }
}

extern "C" df_status native_call(void* ctx, uint32_t op, const void* req,
                                 uint32_t req_len, void* out, uint32_t out_cap,
                                 uint32_t* out_len) {
    if (!out_len) return DF_ERR_INVALID_ARGUMENT;
    *out_len = 0;
    if (!ctx) return DF_ERR_INVALID_HANDLE;
    if (!out && out_cap > 0) return DF_ERR_INVALID_ARGUMENT;
    df_status status;
    try {
        status = dispatch(*static_cast<World*>(ctx), op, Request{req, req_len},
                          Reply{out, out_cap, out_len});
    } catch (...) {
        status = DF_FAIL_PROVIDER;
    }
    if (status != DF_OK && status != DF_COND_BUFFER_TOO_SMALL) *out_len = 0;
    return status;
}

} // namespace

extern "C" DF_API df_status df_devbridge_native_table(df_world_handle world,
                                                      df_devbridge_table* out_table) {
    if (!world || !out_table) return DF_ERR_INVALID_HANDLE;
    if (out_table->struct_size < sizeof(df_devbridge_table)) return DF_ERR_SIZE_MISMATCH;
    *out_table = df_devbridge_table{sizeof(df_devbridge_table), kVersion, world,
                                    native_call};
    return DF_OK;
}
