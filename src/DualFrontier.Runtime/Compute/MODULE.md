---
register_id: DOC-F-SRC-RUNTIME-COMPUTE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-18
last_modified: '2026-12-22'
content_language: en
next_review_due: 2027-Q2
title: DualFrontier.Runtime / Compute — module doc
review_cadence: phase-led
reviewer: Crystalka
provenance_note: Enrolled at CORPUS_CLOSURE_INVERSION_B CD2 per the ratified Cascade-B orphan triage (enroll F/4); real git provenance.
last_review_date: '2026-12-22'
last_review_event: 'REV_6 (CORPUS_REVISION_1) 2026-12-22: read against the module and its tests; nothing false found.'
---

# DualFrontier.Runtime.Compute

## Purpose
Compute pipelines on the Vulkan device, and the V1 diffusion primitive over the kernel's tile
fields.

## Boundaries
- Field storage belongs to the kernel
  ([FIELDS](../../../docs/architecture/FIELDS.md)); dispatch and its guarantees are
  [VULKAN_SUBSTRATE](../../../docs/architecture/VULKAN_SUBSTRATE.md) sections 4.3 and 5.1.
- The diffusion shader has CPU reference kernels in `DualFrontier.Core.Interop/CpuKernels` (section 6.2).

## What the code does not show
- No production code dispatches compute. The tests and the smoke scenes do.
- A field dispatch blocks the calling thread until the GPU fence signals.
- The result is copied back into the field's primary buffer, so the next iteration reads it
  without a `SwapBuffers`.
- The dispatch counts are workgroups of 8 by 8 cells; the push constants carry the cell width and
  height.
- The explicit step is stable only while `4 * D_max * dt` is below 1. At 1 the values oscillate,
  above it they diverge. Nothing checks this; stay at 0.5 or less.
- Sources are not part of the shader: write them into the field between dispatches.
- Pipelines registered through `FieldStorageBinding` live in the native world and are released
  with it. Dispose that world while the runtime's device is alive. The caller owns the world.
- `Runtime.ComputePipelines` is a separate registry, owned and disposed by the runtime.

## Tests
`tests/DualFrontier.Runtime.Tests/Compute`; `V1DiffusionEquivalenceTests` compares CPU and GPU.
