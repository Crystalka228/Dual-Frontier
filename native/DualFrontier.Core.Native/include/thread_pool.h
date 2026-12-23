#pragma once

#include <atomic>
#include <condition_variable>
#include <cstddef>
#include <functional>
#include <mutex>
#include <queue>
#include <thread>
#include <vector>

namespace dualfrontier {

// Task-queue thread pool of the bootstrap graph (K-L5). df_engine_bootstrap
// shuts down every pool it builds before it returns; a tick is dispatched by
// the managed scheduler, not from here (THREADING section 1, scheduling model).
// The caller sizes the pool. submit() and shutdown() may be called from any
// thread.
//
// Failure modes:
//   - Constructor: re-throws whatever std::thread spawn raised, after joining
//     the workers already started.
//   - submit() after shutdown: throws std::logic_error.
class ThreadPool {
public:
    using Task = std::function<void()>;

    // Zero thread_count means std::thread::hardware_concurrency(), or 4 when
    // that reports 0.
    explicit ThreadPool(std::size_t thread_count);

    // Joins all threads. Pending tasks completed first.
    ~ThreadPool();

    ThreadPool(const ThreadPool&) = delete;
    ThreadPool& operator=(const ThreadPool&) = delete;

    // Submit a single task. Throws std::logic_error if already shut down.
    void submit(Task task);

    // Enqueues all tasks under one lock acquisition. Throws std::logic_error if
    // already shut down.
    void submit_batch(std::vector<Task> tasks);

    // Block calling thread until queue is empty AND all in-flight tasks complete.
    void wait_idle();

    // wait_idle() under the name the barrier between two phases uses.
    void wait_phase_barrier() { wait_idle(); }

    // Stored flag, on by default. There are no per-worker deques: every worker
    // drains the one queue whatever it says.
    void set_work_stealing_enabled(bool enabled) noexcept {
        work_stealing_.store(enabled, std::memory_order_release);
    }
    [[nodiscard]] bool work_stealing_enabled() const noexcept {
        return work_stealing_.load(std::memory_order_acquire);
    }

    // Stop accepting new tasks. Drain in-flight, then exit. Idempotent.
    void shutdown();

    // Number of worker threads.
    [[nodiscard]] std::size_t thread_count() const noexcept {
        return workers_.size();
    }

private:
    std::vector<std::thread> workers_;
    std::queue<Task> task_queue_;
    std::mutex queue_mutex_;
    std::condition_variable queue_cv_;
    std::condition_variable idle_cv_;
    std::atomic<int> in_flight_{0};
    std::atomic<bool> stopping_{false};
    std::atomic<bool> work_stealing_{true};

    void worker_loop();
};

} // namespace dualfrontier
