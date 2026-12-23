#include "event_type_registry.h"

#include <cstring>
#include <mutex>
#include <unordered_map>

namespace dualfrontier {
namespace {

struct RegistryEntry {
    BusTier    tier;
    uint32_t   payload_size_bytes;
    const char* fqn;
    CoalesceFn coalesce_fn;
};

// One registry per process, shared with the background queue. Every access
// takes the one mutex.
std::unordered_map<uint32_t, RegistryEntry>& registry() {
    static std::unordered_map<uint32_t, RegistryEntry> g_registry;
    return g_registry;
}

std::mutex& registry_mutex() {
    static std::mutex g_mutex;
    return g_mutex;
}

} // namespace
} // namespace dualfrontier

using namespace dualfrontier;

extern "C" {

DF_API int32_t df_event_type_registry_register(
    uint32_t type_id,
    int32_t  tier_value,
    uint32_t payload_size_bytes,
    const char* fqn,
    void (*coalesce_fn)(void*, const void*))
{
    if (tier_value < 0 || tier_value > 2) return 0;
    if (fqn == nullptr) return 0;
    BusTier tier = static_cast<BusTier>(tier_value);
    // A Background event cannot be queued without a way to coalesce it (K-L15).
    if (tier == BusTier::Background && coalesce_fn == nullptr) return 0;

    std::lock_guard<std::mutex> lock(registry_mutex());
    auto& reg = registry();
    auto [it, inserted] = reg.try_emplace(type_id);
    if (!inserted) {
        // The same name and metadata again succeeds, the name from any buffer.
        // Anything else is refused and the first registration stands. Another
        // name on the same id is a hash collision, and accepting it would file
        // two events under one channel (IDENTITY_AND_ABI_CONTRACT section 1,
        // note 3). A reloaded mod's Background event carries a new coalesce
        // pointer and so is refused: no unload drops its entry.
        const auto& existing = it->second;
        if (existing.tier != tier ||
            existing.payload_size_bytes != payload_size_bytes ||
            existing.coalesce_fn != coalesce_fn ||
            std::strcmp(existing.fqn, fqn) != 0) {
            return 0;
        }
        return 1;
    }
    it->second = RegistryEntry{tier, payload_size_bytes, fqn, coalesce_fn};
    return 1;
}

DF_API int32_t df_event_type_registry_lookup(
    uint32_t type_id,
    int32_t* out_tier,
    uint32_t* out_payload_size_bytes,
    const char** out_fqn,
    void (**out_coalesce_fn)(void*, const void*))
{
    std::lock_guard<std::mutex> lock(registry_mutex());
    auto& reg = registry();
    auto it = reg.find(type_id);
    if (it == reg.end()) return 0;
    if (out_tier)               *out_tier               = static_cast<int32_t>(it->second.tier);
    if (out_payload_size_bytes) *out_payload_size_bytes = it->second.payload_size_bytes;
    if (out_fqn)                *out_fqn                = it->second.fqn;
    if (out_coalesce_fn)        *out_coalesce_fn        = it->second.coalesce_fn;
    return 1;
}

DF_API int32_t df_event_type_registry_get_tier(
    uint32_t type_id,
    int32_t* out_tier)
{
    if (out_tier == nullptr) return 0;
    std::lock_guard<std::mutex> lock(registry_mutex());
    auto& reg = registry();
    auto it = reg.find(type_id);
    if (it == reg.end()) {
        // An unregistered id is Normal tier (K-L15).
        *out_tier = static_cast<int32_t>(BusTier::Normal);
        return 1;
    }
    *out_tier = static_cast<int32_t>(it->second.tier);
    return 1;
}

DF_API int32_t df_event_type_registry_count(void) {
    std::lock_guard<std::mutex> lock(registry_mutex());
    return static_cast<int32_t>(registry().size());
}

DF_API void df_event_type_registry_clear(void) {
    std::lock_guard<std::mutex> lock(registry_mutex());
    registry().clear();
}

} // extern "C"
