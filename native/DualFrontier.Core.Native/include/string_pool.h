#pragma once

#include <cstdint>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

namespace dualfrontier {

// Strings of one world, each kept once under an id with a generation.
//
// Every public member may be called from any thread; one mutex covers the pool. An
// intern may move the strings, so no pointer or reference into the pool leaves this
// class: content is copied out under the mutex. The mutex is a leaf: under it nothing
// else is locked and no managed code runs (CONCURRENCY_AND_MEMORY_MODEL section 5,
// lock-order law).
//
// The scope of a mod owns what is interned while it is open; without one the owner
// is the core, "". Clearing a scope reclaims the ids that no other owner holds and
// raises their generation, so an old {id, generation} is not found instead of
// naming a later string. There is one open scope per pool, not one per thread, so
// begin, end and clear belong where no system runs (section 3.1, world storage).
//
// A save holds content, never ids (IDENTITY_AND_ABI_CONTRACT section 1, identity
// registry).
class StringPool {
public:
    static constexpr uint32_t kEmptyId = 0;
    static constexpr uint32_t kUninitializedGeneration = 0;

    StringPool();

    // The id of this content, a new one if the pool does not hold it. The open
    // scope becomes a further owner. Empty content is kEmptyId and is not stored.
    [[nodiscard]] uint32_t intern(const std::string& content);

    // Copies the content into out_buffer, cut at out_buffer_size bytes and without a
    // terminator, and returns the bytes written. 0: the id is empty or unknown, or
    // was reclaimed since that generation.
    int32_t resolve(uint32_t id, uint32_t expected_generation,
                    char* out_buffer, int32_t out_buffer_size) const;

    [[nodiscard]] uint32_t generation_for(uint32_t id) const;

    // A begin replaces the open scope. An end that names another scope than the open
    // one throws std::logic_error.
    void begin_mod_scope(const std::string& mod_id);
    void end_mod_scope(const std::string& mod_id);

    // Needs no begin or end around it.
    void clear_mod_scope(const std::string& mod_id);

    [[nodiscard]] int32_t count() const;
    [[nodiscard]] uint32_t current_generation() const;

private:
    // Guards every member below.
    mutable std::mutex mutex_;

    // Both indexed by id; index 0 is the empty sentinel.
    std::vector<std::string> contents_;
    std::vector<uint32_t> generation_per_id_;
    std::unordered_map<std::string, uint32_t> lookup_;
    // Owner to the ids it holds; an id may have several owners.
    std::unordered_map<std::string, std::vector<uint32_t>> ids_by_mod_;
    std::vector<uint32_t> free_ids_;

    std::string current_mod_scope_;
    uint32_t current_generation_;

    // The caller holds mutex_.
    void reclaim_id(uint32_t id);
};

} // namespace dualfrontier
