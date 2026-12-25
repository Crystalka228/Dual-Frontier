---
register_id: DOC-F-SRC-RUNTIME
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-18
last_modified: '2026-12-24'
content_language: en
next_review_due: 2027-Q2
title: DualFrontier.Runtime — module doc
review_cadence: phase-led
reviewer: Crystalka
provenance_note: 'Enrolled at CORPUS_CLOSURE_INVERSION_B CD2 per the ratified Cascade-B orphan triage (REGISTER_INVERSION_A_MEASURE_REPORT §4, verdict: enroll F/4); real git provenance.'
last_review_date: '2026-12-24'
last_review_event: 'UI_2B1 2026-12-24: a planet behind the sprites.'
---

# DualFrontier.Runtime

## Purpose
The 2D Vulkan substrate: window, device, swapchain, batched sprites, views over them, a planet behind them, asset
loading, input events and field compute. The Launcher is its production user.

## Boundaries
- Knows nothing of gameplay. Its one project reference is Core.Interop, for field compute.
- Module layering and dependency rules:
  [VULKAN_SUBSTRATE](../../docs/architecture/VULKAN_SUBSTRATE.md) section 1.3. Hardware floor,
  refused at startup: section 0.1. Threads: section 2.4.

## What the code does not show
- Who disposes what: `Runtime.Dispose` releases everything `Runtime` exposes, after a device idle
  wait, and `Create` disposes what it built when it fails. The caller disposes what it allocates
  from those objects (command buffers, semaphores, fences), its own `SpriteTexture`, which
  owns the image and the sampler it was given, and the planet of `CreatePlanetBackdrop`, all before the runtime.
- Window calls belong to the thread that created the window.
- Validation is on by default in Debug, and startup fails if the layer is not installed.
- Shaders are compiled by the build where the compiler is found: in the repository on Windows, on the PATH
  elsewhere. Otherwise the committed `.spv` files are used, and editing a source changes nothing but the test
  that compares it with `assets/shaders/sources.sha256`.
- Only `MemoryAllocator.Map` maps memory. A block is mapped once and stays mapped, because buffers that do not
  know each other share it.
- `Runtime.Ui` draws an `IUiView` over the sprites, in their pass. Nothing of it is on the card before the first
  view, and what is made then stays. The view is asked to draw when its `Revision` or the window has changed; an
  unchanged one allocates nothing.
- A frame without a view lets go of the last one, so that a closed screen is not kept for its picture.
- A frame that gets a `PlanetBackdrop` draws it behind the sprites; without one nothing of the frame changes. The planet
  lies in a small picture of its own, drawn anew at most twenty times a second of its time, in a pass before that of the
  sprites. A recording that drew it has to be submitted, because later frames show the picture as it is.
- All views share one memory for their instances. It is written after the fence of the last frame; a new drawing
  over a recording that is not submitted throws.
- On a swapchain that is not sRGB the shader of the views encodes the colours itself. The sprites do not.
- A relative asset root is looked for from `RuntimeOptions.AssetSearchStart` upwards, else from the
  directory of the program, and the first that holds `shaders/` counts. The working directory plays no part. The search is
  `ProgramDirectory.FindUpwards` of Core.Interop, as for the distribution manifest.
- What the computer or the folder lacks is a `CannotStartException` with a sentence for a player: a
  display, a system library, a Vulkan loader for 1.3, a driver, a device of the tier, a surface, the
  asset root, a shader that is missing, cut or no SPIR-V. A shader the driver refuses or a failed
  `vkCreateDevice` is not one of them: the cause is not known there, and the exception ends the process.
- `Create` releases in a `finally`, so a caller can say in the filter of its catch why it failed before the
  release begins. When nothing catches the exception, .NET writes it first and may still run the
  `finally`: do not count on either.
- A driver that draws on the processor is chosen only when no hardware can draw, so an old card is refused
  with advice and not replaced. Among hardware the tier goes first, then discrete, integrated, virtual.
  `HardwareCapabilityCheck.ShortfallOf` is the one definition of the tier, for the choice and the refusal.
- The tier is checked against the version of the device. The loader has a version of its own, and it
  also lists devices below it.
- The PNG decoder takes 8-bit non-interlaced RGB and RGBA only and throws on the rest. The encoder
  writes the same two and nothing else.
- `Runtime.FrameCapture` is null unless `RuntimeOptions.EnableFrameCapture` is set, and a surface that
  cannot be copied from then refuses to start. Whoever drives the frames calls `Record` after the
  render pass and `Collect` after the fence. It holds one allocator block, so a window of more than
  64 MiB of pixels (`FrameCapture.MaxPixels`) cannot be captured: it is drawn all the same, and the
  request waits until the window is smaller. Ask for the size before the picture.
- All sprites of a frame go into one batch, of up to 64 textures over the renderer's life; one
  more, or more sprites than its capacity, throws. Sprites of different textures are not drawn in
  submission order.
- One frame in flight. A vertex slot refuses a new batch until the batch in it is submitted;
  that the GPU has finished reading it is the caller's frame fence to know, not the guard's.
- A recreated swapchain needs its framebuffers and per-image semaphores rebuilt before the next
  frame (`RecreateFramebuffersForSwapchain`, `PerImageSemaphores.Resize`). A render pass over the
  old framebuffers crashes in the driver.
- `VulkanDevice.WaitIdle` throws when the device did not become idle; `WaitIdleForTeardown` hands
  it to `RuntimeOptions.Log`, or to standard error without one, and lets the release go on. Device loss throws from both.
- `ValidationLog` is written from driver threads and is thread-safe.
- Input events queue without bound until someone drains them.
- A key is named by its place and is no text: the letter a player reads depends on his layout.
- A key held when the focus goes sends no release. Nobody publishes the focus of a window that opens without it.

## Tests
`tests/DualFrontier.Runtime.Tests`; GPU scenes in `tests/DualFrontier.Runtime.SmokeTest`.
