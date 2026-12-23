#pragma once

#include <cstdint>

// Per-event-type metadata of the native bus (K-L15): tier, payload size, the
// fully qualified name and, for the Background tier, the coalesce function.

namespace dualfrontier {

// Dispatch tier (K-L15):
//   Fast       -- the subscriber runs during the publish call
//   Normal     -- batched, delivered at the phase boundary
//   Background -- coalesced, dispatched in idle time
enum class BusTier : int32_t {
    Fast       = 0,
    Normal     = 1,
    Background = 2,
};

// Merges new_event into existing, in place, when the Background queue already
// holds an event with the same (type_id, coalesce_key).
typedef void (*CoalesceFn)(void* existing, const void* new_event);

// Per-event-type metadata. POD layout.
struct EventTypeMetadata {
    uint32_t   type_id;
    BusTier    tier;
    uint32_t   payload_size_bytes;
    const char* fqn;             // owned by caller; lifetime ≥ registry
    CoalesceFn coalesce_fn;       // nullable; required for Background tier
};

} // namespace dualfrontier

#ifdef __cplusplus
extern "C" {
#endif

#if defined(_WIN32)
    #if defined(DF_NATIVE_BUILDING_DLL)
        #define DF_API __declspec(dllexport)
    #else
        #define DF_API __declspec(dllimport)
    #endif
#else
    #define DF_API __attribute__((visibility("default")))
#endif

// C ABI of the one process-wide registry.
//
// Return codes:
//   1 -- success
//   0 -- failure (refused, not found, invalid args)
//
// register stores the fqn POINTER and reads it again on a later registration of
// the same id, so the buffer must stay readable until clear. It succeeds for a
// new id, and for a known id only with the same name and metadata. An id that
// was never registered reads as Normal tier.

DF_API int32_t df_event_type_registry_register(
    uint32_t type_id,
    int32_t  tier,                  // dualfrontier::BusTier value
    uint32_t payload_size_bytes,
    const char* fqn,                 // null-terminated UTF-8; stored by pointer
    void (*coalesce_fn)(void*, const void*));

DF_API int32_t df_event_type_registry_lookup(
    uint32_t type_id,
    int32_t* out_tier,
    uint32_t* out_payload_size_bytes,
    const char** out_fqn,
    void (**out_coalesce_fn)(void*, const void*));

DF_API int32_t df_event_type_registry_get_tier(
    uint32_t type_id,
    int32_t* out_tier);

DF_API int32_t df_event_type_registry_count(void);

DF_API void    df_event_type_registry_clear(void);

#ifdef __cplusplus
}
#endif
