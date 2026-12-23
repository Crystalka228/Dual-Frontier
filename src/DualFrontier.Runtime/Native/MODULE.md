---
register_id: DOC-F-SRC-RUNTIME-NATIVE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-18
last_modified: '2026-12-23'
content_language: en
next_review_due: 2027-Q2
title: DualFrontier.Runtime.Native — module doc
review_cadence: phase-led
reviewer: Crystalka
provenance_note: Enrolled at CORPUS_CLOSURE_INVERSION_B CD2 per the ratified Cascade-B orphan triage (enroll F/4); real git provenance.
last_review_date: '2026-12-23'
last_review_event: 'UI_1 2026-12-23: the keyboard extension of xcb.'
---

# DualFrontier.Runtime.Native

## Purpose
The P/Invoke declarations for Vulkan, Win32 and XCB (with xkbcommon), and their structs and
constants. Only the rest of Runtime calls them.

## Boundaries
- Declarations stay `internal`. No third-party binding library
  ([VULKAN_SUBSTRATE](../../../docs/architecture/VULKAN_SUBSTRATE.md) section 0.2).
- Where P/Invoke may be declared at all:
  [KERNEL_ARCHITECTURE](../../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 2.
- Win32 and Xcb do not reference each other; the platform is chosen once, in
  `Window/PlatformWindow.cs`.

## What the code does not show
Vulkan:
- The library is declared as `vulkan-1.dll` everywhere. On Linux a resolver loads
  `libvulkan.so.1`. An assembly takes one resolver, so extend it rather than add a second.
- The surface and swapchain functions (KHR) are exports of the loader and are imported directly.
  The debug-utils functions (EXT) are not: fetch them with `vkGetInstanceProcAddr`.
- The driver writes whole C structs. A managed struct shorter than the C one corrupts memory, so
  padding is declared by hand. `VkPhysicalDeviceProperties` is 824 bytes on x64,
  `VkPhysicalDeviceMemoryProperties` 520. Add a size test with every new struct.

Win32:
- `RegisterClassEx` uses `DllImport` because the source generator cannot marshal the strings
  inside `WNDCLASSEX`.

XCB:
- The Linux libraries are `libxcb.so.1`, `libxkbcommon.so.0`, `libxkbcommon-x11.so.0`, for `free`
  `libc.so.6`, and for one request `libxcb-xkb.so.1`, which libxkbcommon-x11 needs itself, so it is no new
  dependency.
- Core libxcb otherwise. Adding `libxcb-icccm` or `libxcb-keysyms` adds an install dependency that
  nothing needs.
- X11 wire layouts are fixed by the protocol; do not let a struct change its offsets.

## Tests
`tests/DualFrontier.Runtime.Tests`: `Vulkan/VulkanStructSizeTests`, the marshalling tests in
`Graphics/`, `Window/XcbWindowTests` and `Window/XcbInputTests`.
