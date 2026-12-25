---
register_id: DOC-A-VULKAN_SUBSTRATE_V2
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.4.0
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Vulkan Substrate (V) (authored rework; string-id ABI corrected, device-lost fail-fast v1)
supersedes:
- DOC-A-VULKAN_SUBSTRATE
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24 -- MINOR 1.3.0 -> 1.4.0. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION (checklist item [1]). Successor of DOC-A-VULKAN_SUBSTRATE per EVT-2026-07-15-CORPUS_REWORK_R3_SUBSTRATE; predecessor supersession chain (G-series/GODOT/VISUAL_ENGINE) untouched on the historical entry.
---

# Vulkan Substrate (V)

The architectural authority for Dual Frontier's unified Vulkan 1.3 layer — one `VkInstance` / `VkDevice` / `vulkan-1.dll` linkage serving two use cases (2D rendering and field compute) — covering device and queue policy, swapchain and presentation, compute pipelines, pipeline slots, synchronization, and the GPU-side failure-mode law.

> **Ratified successor (LOCKED v1.0.0 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION, 2026-07-17).** Successor of `docs/architecture/historical/VULKAN_SUBSTRATE.md` (DOC-A-VULKAN_SUBSTRATE, now SUPERSEDED). Produced by the corpus rework of 2026-07-15 (session report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)); content verified against code at HEAD `35364c2`.

| Status field | Value |
|---|---|
| **Role** | normative (ratified successor) |
| **Successor of** | `docs/architecture/historical/VULKAN_SUBSTRATE.md` (DOC-A-VULKAN_SUBSTRATE, LOCKED v1.2.0) |
| **Scope** | The V substrate: Vulkan instance/device/queue policy (К-L19 hardware mandate), Win32 window + input event surface, swapchain + recreation, render pipeline + batched sprite path, compute pipeline plumbing + the V1 diffusion primitive, pipeline slots (К-L16/К-L7.1 GPU side), GPU synchronization and visibility law, mod-facing GPU surface status, GPU failure modes, GPU-side save-boundary behavior. Everything in §§0–7 is current truth unless inside a FENCED block. |
| **Non-goals** | Field storage layout and span law (FIELDS.md); К-L invariant canon text (KERNEL_ARCHITECTURE.md Part 0); the process-wide threading model (THREADING.md); mod lifecycle, manifests, capabilities (MOD_OS_ARCHITECTURE.md); scheduler phases and dispatch authority (SCHEDULER_ARCHITECTURE.md); game-design content; forward sequencing (docs/ROADMAP.md). |
| **Authority domains** | **gpu** — GPU device selection and queue policy, swapchain lifetime, graphics/compute pipeline objects, shader toolchain, GPU memory objects, pipeline-slot GPU machinery, GPU sync primitives, GPU failure-mode policy. |
| **Defers to** | [FIELDS.md](./FIELDS.md) → storage/memory (field layout, span lease, mutation rejection, string-id law) · [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) Part 0 → invariant canon (К-L7/К-L7.1, К-L9, К-L16, К-L17, К-L18, К-L19) · [THREADING.md](./THREADING.md) → threading (thread census, scheduler execution, happens-before) · [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) → mod-lifecycle (unload chain, capability grammar) · [SCHEDULER_ARCHITECTURE.md](./SCHEDULER_ARCHITECTURE.md) → scheduling (Phase.Compute's place in the native tick) · [ROADMAP](../ROADMAP.md) → all forward state. |

---

## §0 Hardware mandate and foundation locks

### 0.1 К-L19: Vulkan 1.3 + async-compute queue family, fail-fast

The V substrate runs on exactly one hardware tier and refuses to start on anything below it. Per К-L19 (KERNEL_ARCHITECTURE.md Part 0), the mandate is **Vulkan 1.3 API + a compute-capable queue family**, and the enforcement is **fail-fast at startup, not graceful degradation**. Two shipped enforcement sites, both verified at HEAD `35364c2`:

1. **Instance-level version gate** — `VulkanInstance` asks for the Vulkan loader, verifies that `vkEnumerateInstanceVersion` gives at least `VK_API_VERSION_1_3`, and throws `CannotStartException` otherwise (`VulkanInstance.VerifyLoaderVersion`).
2. **Composition-level capability gate** — `Runtime.Create` invokes `HardwareCapabilityCheck.Verify` immediately after `VulkanDevice` construction (`src/DualFrontier.Runtime/Runtime.cs`); it checks the version of the selected device, which is not that of the loader, and requires a compute queue family (`HardwareCapabilityCheck.ShortfallOf`, which the choice of the device asks too), throwing `HardwareCapabilityException`; its message names the device and what it lacks. The choice takes hardware before a driver that draws on the processor, then a device of the tier, then discrete, integrated, virtual, then the order of the driver; so an old card beside a software driver is refused with advice. No further substrate composition occurs after a rejection.

The hardware-tier exclusion is an accepted architectural choice, not an oversight: the corresponding CPU execution story is an equivalence *oracle*, never a runtime fallback (§6). Revisiting the tier floor is an audience-driven decision tracked in [ROADMAP §Hardware tier expansion cascade](../ROADMAP.md); nothing in this document creates a fallback obligation.

One additional startup gate ships beyond К-L19's letter: after surface creation, `Runtime.Create` validates that the selected graphics queue family can actually present to the window surface (`vkGetPhysicalDeviceSurfaceSupportKHR`) and fails fast with a diagnostic if not (in `Runtime.Create`). Dual Frontier currently requires a graphics family that also presents; separate present-family *selection* is a recorded follow-up (§8).

### 0.2 Foundation locks (L1–L10)

The following decisions are committed foundation. Departure requires an explicit re-architecture milestone, not spec-level adjustment mid-implementation.

| # | Decision | Choice | Status note (2026-07-15) |
|---|---|---|---|
| L1 | GPU API | Vulkan 1.3 + async-compute queue family mandate (К-L19; consumed by К-L16 pipeline depth) | Enforced at two sites — §0.1 |
| L2 | Vulkan bindings | Pure P/Invoke to the platform Vulkan loader (`[LibraryImport]`), no third-party C# binding library | Shipped — 86 `LibraryImport` declarations in `Native/Vulkan/VkApi.cs`. The declared library name stays `vulkan-1.dll` on every platform; `Native/Vulkan/VulkanLibraryResolver.cs` maps it to `libvulkan.so.1` on Linux, so the Windows arm keeps working on untouched default probing (LINUX_PRESENT_1, 2026-08-26) |
| L3 | Window/OS surface | Pure P/Invoke, one backend per windowing system, no windowing library | Shipped — Windows: **18** declarations (17 `[LibraryImport]` + 1 `[DllImport]`; 16 `user32.dll` + 2 `kernel32.dll`) in `Native/Win32/Win32Api.cs`. Linux: **28** declarations in `Native/Xcb/` (18 `libxcb.so.1`, 1 `libc.so.6`, 4 `libxkbcommon.so.0`, 3 `libxkbcommon-x11.so.0`, 2 `libxcb-xkb.so.1`, which `libxkbcommon-x11` needs itself). Selected at `Window/PlatformWindow.cs` (LINUX_PRESENT_1, 2026-08-26) |
| L4 | Math | `System.Numerics` (BCL only) | Shipped |
| L5 | PNG loading | Manual decoder + `System.IO.Compression.DeflateStream` (BCL) | Shipped — `Assets/PngDecoder.cs`; the encoder beside it writes through `ZLibStream` (`Assets/PngEncoder.cs`) |
| L6 | Shader strategy | Build-time GLSL → SPIR-V via committed `tools/glslangValidator.exe` on Windows and `glslangValidator` from the PATH elsewhere, both graphics and compute; the results are committed | Shipped — §1.4 |
| L7 | Initial platform | Windows first (matches the К-L19 tier baseline); Linux shipped 2026-08-26 | **Superseded in part.** LINUX_PRESENT_1 shipped the Linux arm by the manual route — XCB over XWayland, no SDL2 — so the Launcher opens, renders and shuts down on both platforms. macOS remains unaddressed. OQ-V14 narrowed accordingly |
| L8 | Threading | Window+render thread merged; simulation thread preserved | In force — §2.4 |
| L9 | Migration approach | Parallel dual-backend until rendering cutover | **Completed and fully retired**: cutover 2026-05-23 (К-extensions cascade #2); the remaining inert Godot file surface (including the root `project.godot`) was deleted in the Godot Eradication Cascade, 2026-06-29/30 (F-5 CLOSED). No Godot artifact exists at HEAD. |
| L10 | Domain layer treatment | Preserved verbatim — zero modification by substrate work | Held; §1.3 Rule 1 is the mechanical check |

**Philosophy.** The substrate is total-ownership («без компромиссов»): every line above the OS API surface is project code. The production binary depends on the platform Vulkan loader (`vulkan-1.dll` on Windows, `libvulkan.so.1` on Linux) plus that platform's windowing client libraries (`user32`/`kernel32`, or `libxcb` + `libxkbcommon`), and on pre-compiled `.spv` files — no shader compiler, no binding library, no windowing library. The counterweight discipline is *features only on demand*: the Vulkan API surface is enormous, and every substrate feature must trace to a specific Domain requirement or gameplay mechanic; the substrate is not an engine-building exercise.

**Consolidation rationale (carried).** Rendering and compute share one physical Vulkan device; treating them as two substrates was documentation drift, resolved by the Q-G-1/Q-G-2 ratifications that produced the predecessor. The compute side reduces to three primitives — V0 plumbing, V1 diffusion, V2 wave — once gameplay mechanics are recognized as *configurations* of physical primitives rather than primitives in their own right. That reduction remains the load-bearing insight of this layer: distribution networks, navigation, and crowd behavior are all V1/V2 configurations (§4), so the substrate stays small while the gameplay surface stays expressive.

---

## §1 Shipped surface census

Everything in this section is evidence-marked current truth at HEAD `35364c2`. Forward state, sequencing, and gating live in [ROADMAP §V substrate](../ROADMAP.md) — the single forward-state authority. Verification-evidence rows for К-L-bound claims are tracked in the К-L14 evidence dashboard, not here.

### 1.1 Primitive census

| Primitive | Title | State — evidence |
|---|---|---|
| **V0** | Vulkan substrate foundation (rendering + compute plumbing) | **Shipped.** Sub-closures V0.A/V0.B 2026-05-18, V0.C.1/V0.C.2 2026-05-19; V0 substrate close 2026-05-19 per Q8 ratification (chronicle: `docs/MIGRATION_PROGRESS.md`, V-series table). Text/overlay scope was explicitly excluded from V0 — §1.6. |
| **V1** | Scalar field + diffusion shader (isotropic + anisotropic in one template) | **Shipped.** Closure 2026-05-19 (PR #40, recorded merge `88aebf2`). On disk: `tools/shaders/diffusion.comp` + `assets/shaders/diffusion.comp.spv`, `src/DualFrontier.Runtime/Compute/V1DiffusionPipeline.cs`, `DiffusionPushConstants.cs`, `Runtime.CreateFieldStorageBinding` / `Runtime.CreateV1DiffusionPipeline` factories (`Runtime.cs`), CPU oracle kernels (§6.2). |
| **V2** | Scalar field + wave shader (routed, breakable, distance/direction side products) | **Not on disk.** `tools/shaders/` contains no `wave.comp`; `assets/shaders/` contains no `wave.comp.spv`. Design rationale preserved in §4.4 (FENCED). |
| V close | Multi-field coexistence acceptance criterion | Pending — gated on V2; criteria tracked in ROADMAP. |

Two orthogonal truths complete the census honestly:

- **V1 has no production consumer today.** The only callers of the V1 factories are the smoke-test executable and the Runtime test suite (`tests/DualFrontier.Runtime.SmokeTest/Program.cs`; `tests/DualFrontier.Runtime.Tests/Compute/`). No Launcher/Application/mod code constructs a field binding or dispatches diffusion. The consumer wiring arrives with the demonstration mods (§3.1, FENCED; ROADMAP).
- **The rendering use case is in production every frame.** `DualFrontier.Launcher` is the shipping host: window, swapchain, batched sprite path, camera — §2.

### 1.2 On-disk tree (verified at `35364c2`)

```
src/
  // ====== Domain layer (preserved verbatim — zero substrate touch, L10) ======
  DualFrontier.AI/                     DualFrontier.Application/   (incl. Bridge/, Display/, Loop/, Modding/)
  DualFrontier.Components/             DualFrontier.Contracts/     (incl. Contracts/Modding, Contracts/Display)
  DualFrontier.Core/                   DualFrontier.Core.Interop/  (NativeWorld, FieldRegistry, FieldHandle<T>,
  DualFrontier.Crypto.Future/                                       PipelineSlotInterop, CpuKernels/)
  DualFrontier.Events/                 DualFrontier.Persistence/
  DualFrontier.Systems/

  // ====== V substrate (Vulkan + Win32 foundation) ======
  DualFrontier.Runtime/
    DualFrontier.Runtime.csproj        // exactly ONE project reference: DualFrontier.Core.Interop (csproj:8)
    Runtime.cs                         // top-level facade: composition + frame recording + compute factories
    RuntimeOptions.cs                  // window options, assets dir, validation default (#if DEBUG true / else false)
    MODULE.md                          // 11 MODULE.md files across the module directories

    Native/
      Win32/   Win32Api.cs / Win32Constants.cs / Win32Structs.cs / WindowProc.cs
      Vulkan/  VkApi.cs / VkEnums.cs / VkStructs.cs / VkConstants.cs / VkDelegates.cs

    Window/  IWindow.cs / Window.cs / WindowOptions.cs / InputEventQueue.cs
    Input/   IInputEvent.cs / KeyPressedEvent.cs / KeyReleasedEvent.cs / MouseMovedEvent.cs
             MouseButtonEvent.cs / MouseWheelEvent.cs / WindowResizeEvent.cs / WindowFocusEvent.cs
             PointerLeftEvent.cs / Key.cs / KeyModifiers.cs / MouseButton.cs
             ScanCodeMapper.cs / XkbKeyNameMapper.cs                       // a key is named by its place

    Graphics/
      VulkanInstance.cs / VulkanDevice.cs / VulkanSurface.cs / VulkanSwapchain.cs / SwapchainImage.cs
      VulkanRenderPass.cs / VulkanFramebuffer.cs / VulkanGraphicsPipeline.cs / VulkanPipelineLayout.cs
      VulkanCommandPool.cs / VulkanCommandBuffer.cs / VulkanShaderModule.cs
      VulkanBuffer.cs / VulkanImage.cs / VulkanSampler.cs / VulkanSemaphore.cs / VulkanFence.cs
      PerImageSemaphores.cs / FrameCapture.cs / ImageReadback.cs / CapturedFrame.cs
      TextureUploader.cs / MemoryAllocator.cs / ValidationLayer.cs
      HardwareCapabilityCheck.cs / HardwareCapabilityException.cs        // К-L19 fail-fast (§0.1)
      PhysicalDeviceInfo.cs / PhysicalDeviceType.cs / QueueFamilyInfo.cs

    Compute/                           // V0 compute side + V1 primitive
      VulkanComputePipeline.cs / VulkanComputeDescriptors.cs / ComputeDispatch.cs
      ComputePipelineRegistry.cs / FieldStorageBinding.cs
      V1DiffusionPipeline.cs / DiffusionPushConstants.cs

    Sprite/
      Sprite.cs / AtlasRegion.cs / SpriteVertex.cs / SpriteTransform.cs / SpriteTexture.cs
      SpriteIndexBuffer.cs / VertexBufferRing.cs / SpriteDescriptorSetLayout.cs
      VulkanSpritePipeline.cs / SpriteRenderer.cs                        // batched Begin/Submit/End
      TileMap.cs / Camera2D.cs

    Ui/                                // views over the sprites (§2.9)
      IUiView.cs / IUiCanvas.cs / UiCanvasText.cs                        // what a view is, and what it draws on
      UiRect.cs / UiCut.cs / UiColour.cs / UiTextStyle.cs / UiFont.cs / UiFonts.cs / UiViewport.cs
      UiAtlas.cs / UiFace.cs / UiAssets.cs / UiDrawList.cs / UiInstance.cs / UiRun.cs
      UiRenderer.cs / UiDeviceState.cs / VulkanUiPipeline.cs             // the side of the card

    Backdrop/  PlanetBackdrop.cs / PlanetConstants.cs                  // the planet behind the sprites (§2.10)

    Assets/  PngDecoder.cs / PngEncoder.cs / PngCrc32.cs / PngImage.cs / PngChunk.cs / PngDecoderException.cs
             AssetManager.cs / AssetPath.cs
    Diagnostic/  ValidationLog.cs      // the ONLY diagnostic type; no FrameTimer/DebugOverlay (§1.6)

  // ====== Presentation host ======
  DualFrontier.Launcher/
    Program.cs                         // Main(): the start, the main loop and the release (§2.2, §2.4)
    Game.cs                            // the parts of a running game: Runtime.Create + EngineComposer + renderer
    LauncherRenderer.cs                // IRenderer impl: bridge drain → dispatch → RecordSpritesFrame (§2.3, §5.3)
    RenderCommandDispatcher.cs / SceneState.cs / LauncherProceduralAtlas.cs / PawnSpriteEntry.cs
    MapView.cs / DistributionAssemblyProbe.cs
    InputRouter.cs / IInputScreen.cs    // where input goes (§2.2)
    LauncherDevBridge.cs / BridgeInput.cs                              // in a build with the development bridge only
    ModMenu/                           // the mod menu, an IInputScreen and an IUiView (MODULE.md)

tests/
  DualFrontier.Runtime.Tests/          // §1.5
  DualFrontier.Runtime.SmokeTest/      // manual GPU smoke executable (Program.cs + ProceduralAtlas.cs)

tools/
  shaders/                             // complete GLSL source set (§1.4):
    clearcolor.vert / clearcolor.frag  //   V0 foundation clear pass
    sprite.vert / sprite.frag          //   sprite pipeline
    noop.comp                          //   V0 empty-dispatch test shader
    diffusion.comp                     //   V1 substrate shader   (no wave.comp — V2 not on disk)
    ui.vert / ui.frag                  //   views over the sprites
    planet.frag / sky.frag             //   the planet behind them, with clearcolor.vert
  font-atlas/                          // bakes assets/fonts/ui.dfatlas from the fonts beside it (MODULE.md)
  glslangValidator.exe                 // committed Khronos compiler (build-time)
  scaffold-runtime.ps1                 // idempotent runtime-directory materializer

assets/
  shaders/                             // compiled SPIR-V, and sources.sha256 (§1.4)
  fonts/                               // ui.dfatlas, the glyphs of all text (§2.9)
  kenney/                              // art packs
  sprites/  scenes/                    // production sprite assets + scene samples

mods/                                  // strict-v3 skeletons + example (§3.2)
  DualFrontier.Mod.Example/
  DualFrontier.Mod.Vanilla.{Combat,Core,Inventory,Magic,Pawn,World}/
  Directory.Build.targets              // copies each mod, rewrites hotReload in Release — NO shader builds (§1.4)

native/
  DualFrontier.Core.Native/            // C++ kernel (CMake)
    include/  df_capi.h / compute_dispatch.h / pipeline_slot.h / phase_compute.h / tile_field.h / …
    src/      compute_dispatch.cpp / compute_pipeline.cpp / pipeline_slot.cpp / phase_compute.cpp /
              tile_field.cpp / world.cpp / mod_unload.cpp / system_graph.cpp / …
    test/     selftest.cpp
```

The scaffolding generator `tools/scaffold-runtime.ps1` remains committed and idempotent; running it materializes the rendering hierarchy without touching Domain. Repository-level census authority is the methodology layer (DEVELOPMENT_HYGIENE), not this document.

### 1.3 Module map and dependency rules

**`DualFrontier.Runtime` (top-level facade).** Generic 2D Vulkan substrate — window management, instance/device/queues, rendering primitives, batched sprite rendering, texture loading, input events, compute pipeline plumbing, scalar-field compute primitives. Knows nothing of Domain gameplay. Public surface via `Runtime.cs`: `Create(RuntimeOptions)` (full composition with fail-safe disposal + the К-L19 and F06 gates), `Window`/`InputQueue`, frame recording (`RecordSpritesFrame` batched Camera2D-driven production path; `BeginRenderPassForSprites`/`EndSpriteRenderPass` for a caller that fills the frame's one batch itself; `RecordSpriteFrame` for a single sprite), `CreatePlanetBackdrop` (§2.10), `RecreateFramebuffersForSwapchain`, compute (`ComputePipelines` registry property, `CreateFieldStorageBinding(NativeWorld)`, `CreateV1DiffusionPipeline(...)`).

**Sub-modules.**

- `Native.Win32`, `Native.Vulkan` — pure P/Invoke declaration layers; `internal` to Runtime; neither OS surface leaks beyond the Runtime project.
- `Window` — Win32 window lifecycle + message pump; owns `InputEventQueue` (the type lives in `Window/`).
- `Input` — typed input events, and the two mappers that name a key by its place (`ScanCodeMapper`, `XkbKeyNameMapper`); consumed by polling.
- `Graphics` — Vulkan rendering primitives with idiomatic `IDisposable` lifetimes. **Consumed on disk by `Sprite`, `Compute`, and `Diagnostic`** (the predecessor's "used by Sprite, Text, Diagnostic" listed a `Text` module that has never existed — corrected to disk truth; §1.6).
- `Compute` — compute pipeline, descriptors, dispatch wrapper, native pipeline registration (`FieldStorageBinding`), the shipped V1 primitive. Shares the one `VkInstance`/`VkDevice` with `Graphics`.
- `Sprite` — atlas-based batched 2D rendering; `SpriteRenderer` (`BeginFrame`/`Submit`/`EndFrame`), `TileMap`, `Camera2D`.
- `Ui` — an `IUiView` drawn over the sprites on an `IUiCanvas`: shapes, text, a clip area (§2.9). It knows no screen and no mod.
- `Backdrop` — a planet behind the sprites (§2.10). It uses the units and the colour rule of `Ui`.
- `Assets` — manual PNG decoder + asset path resolution (§2.7).
- `Diagnostic` — `ValidationLog` only: a thread-safe ring buffer (1024-message cap) receiving validation-layer callbacks from any driver thread; its `ErrorCount == 0` is the smoke-test exit criterion (`Diagnostic/ValidationLog.cs:1-16`).
- `DualFrontier.Launcher` — production presentation host; composes the engine session (via `EngineComposer`, whose content arrives from the distribution manifest's root mods) with Runtime; owns "what to draw" (`SceneState` + `RenderCommandDispatcher`); §2.2–§2.4.

**Dependency rules (locked invariants, mechanically verifiable via the project-reference graph):**

- **Rule 1.** `DualFrontier.Runtime` MUST compile and pass tests without any reference to Domain gameplay projects. Its only permitted project reference is `DualFrontier.Core.Interop` (the native kernel bridge, required for K9 field binding). Verified: the csproj carries exactly that one reference (`src/DualFrontier.Runtime/DualFrontier.Runtime.csproj:8`).
- **Rule 2.** Domain ↔ Runtime communication happens ONLY through the `DualFrontier.Launcher` host (consumer chain `PresentationBridge` drain → `RenderCommandDispatcher` → `SceneState` → `Runtime.RecordSpritesFrame`) and through the field/compute bridge (`DualFrontier.Core.Interop`, plus the `IModApi` v3 surface for mods when wired — §3). Domain knows nothing of Runtime; Runtime knows nothing of Domain gameplay.
- **Rule 3.** Within Runtime, dependency direction respects layering: `Native.Win32`/`Native.Vulkan` → `Window`/`Input`/`Assets` → `Graphics` → `Compute` → `Sprite` → `Ui` → `Backdrop` → `Diagnostic` → `Runtime.cs` facade.
- **Rule 4.** No layer skipping (`Diagnostic` does not import `Native.Vulkan` directly; it goes through `Graphics`).
- **Rule 5.** Runtime exposes a minimal public API; implementation details are `internal`. Vulkan/Win32 struct names keep canonical spec naming (`VkInstanceCreateInfo`, `WNDCLASSEX`); C# wrappers are Pascal-case per the coding-standards law.

### 1.4 Shader set and build pipeline

**Build-time SPIR-V compilation** runs as the `CompileShaders` target of the root `Directory.Build.props`, before the build of `DualFrontier.Runtime`. It compiles every `.vert`, `.frag` and `.comp` in `tools/shaders/` and replaces a file in `assets/shaders/` only when its bytes differ. Windows uses the committed `tools/glslangValidator.exe`; other systems use `glslangValidator` from the PATH. Without it the build says so and the committed files stand. When it compiles, it also writes `assets/shaders/sources.sha256`: the hash of the text of each source, whatever its line endings. `ShaderSourceTests` compares that file with the sources on every computer, so a source that nobody has compiled since its last change is found without a compiler; where the compiler has the version of the committed one, it also compares the compiled files byte for byte. The set, sources in `tools/shaders/`:

| Shader | Role |
|---|---|
| `clearcolor.vert` / `clearcolor.frag` | V0 foundation clear pass |
| `sprite.vert` / `sprite.frag` | Production sprite pipeline |
| `noop.comp` | V0 empty-dispatch test shader |
| `diffusion.comp` | V1 substrate shader (one template serving isotropic + anisotropic — §4.3) |
| `ui.vert` / `ui.frag` | Views over the sprites: shapes and distance-field text, one instance for each primitive (§2.9) |
| `planet.frag` / `sky.frag` | The planet, into its small picture; the sky with that picture in it, into the frame (§2.10). Both run behind `clearcolor.vert` and hold the same block of constants |

`mods/Directory.Build.targets` copies each mod to the folders it is loaded from and rewrites `hotReload` in Release -- **no mod build compiles shaders today**. The production binary depends on `vulkan-1.dll`, the pre-compiled `.spv` files and `assets/fonts/ui.dfatlas`, without which the start is refused; no shader-compiler dependency ships.

> **FENCED (target / planned — not current truth):** Mod-side compute shader compilation per К-L9 «vanilla = mods»: each vanilla mod compiles its compute shader during the mod build with the same `glslangValidator.exe` toolchain, embeds the `.spv` bytes into mod assets, and registers through the `IModApi.ComputePipelines` surface at startup (§3.1). `CompileShaders` takes a V2 `wave.comp` as soon as it lies in `tools/shaders/`. Planned — see [ROADMAP §V substrate](../ROADMAP.md).

### 1.5 Test surface

Domain tests are untouched by substrate work (L10). The substrate's own suites, verified on disk in `tests/DualFrontier.Runtime.Tests/`:

- **Assets:** `PngDecoderTests`, `PngEncoderTests`, `AssetManagerTests` — synthetic PNG → RGBA expectations; the upward search for the root.
- **Sprite:** `SpriteRendererTests`, `SpriteDrawPixelTests` (draws off screen and reads the pixels back), `VertexBufferRingTests`, `TileMapTests`, `SpriteVertexTests`, `SpriteIndexBufferTests`, `AtlasRegionTests`, `Camera2DTests`.
- **Input:** `KeyPlaceTests`, `InputRouterTests`, `WindowEventDecodeTests`, and `XcbInputTests`, which moves the keyboard and the mouse of an X server of its own; `MenuFrameTests`: a frame goes on with the mod menu.
- **Graphics:** marshalling/layout suites (`VulkanInstanceMarshallingTests`, `VulkanDeviceMarshallingTests`, `VulkanPipelineLayoutTests`, …), `HardwareCapabilityCheckTests`, `AsyncComputeQueueSelectionTests`, `ShaderCompilationTests`, `VulkanSwapchainTests`, `TextureUploaderTests`, `MemoryAllocatorTests`, `PerImageSemaphoresTests`, `DeviceLostTests`, `SwapchainUsageTests` (the create info, without a device), `ImageReadbackTests` (channel order for every readable format), per-wrapper lifecycle suites.
- **Views:** `UiViewportTests`, `UiAtlasTests`, `UiFontsTests`, `UiDrawListTests` (no device), `UiRendererTests` (draws off screen, reads the pixels back and counts the allocated bytes), `ShaderSourceTests` (§1.4). `tests/Shared/RecordingCanvas.cs` records what a view draws.
- **Backdrop:** `PlanetBackdropTests`: draws off screen and in a real window, reads the pixels back, counts the drawings and the allocated bytes, compares the constants of the two shaders, and asks the validation layer.
- **Frame capture:** `LauncherCaptureTests` takes pictures from the real `LauncherRenderer` on a real window: the
  colours, the one buffer, a resize while a request waits, and a silent validation layer.
- **Compute:** `ComputePipelineRegistrationTests` (register/dispatch round-trip), `FieldStorageBindingTests`, `DiffusionPushConstantsTests`, `V1DiffusionFactoryTests`, `V1DiffusionIntegrationTests`, and `V1DiffusionEquivalenceTests` — CPU oracle vs GPU output on synthetic grids, tolerance-bounded (§6.2). A V2 equivalence suite is bound to land with V2 (§6.4 law).

**GPU-dependent verification** runs through `tests/DualFrontier.Runtime.SmokeTest` (stress scene, 200×200 tile-map scene, V1 isotropic and anisotropic wire-path field scenes) plus the committed manual visual-verification protocols. Validation-layer output captured to the `ValidationLog`; **clean validation output is the success criterion and a pre-commit check owned by this document** (§6.4). The native kernel side is exercised by `native/DualFrontier.Core.Native/test/selftest.cpp` (includes the V0.B compute registration round-trip scenario).

### 1.6 Explicit absence census

Things a reader of the predecessor might believe exist, stated plainly as absent at HEAD `35364c2`, with the section that owns each:

| Absent surface | Truth | Owner section |
|---|---|---|
| `DebugOverlay`, `FrameTimer` | Never shipped; FPS measurement lives in the smoke-test executable | ROADMAP |
| `wave.comp` (V2) | Not on disk | §4.4 FENCED |
| Input forwarding into Domain | Does not exist — input reaches the open screen only (§2.2) | §2.2; §8 |
| Mod compute-pipeline registration | Contract placeholder; production returns `null` (§3.2) | §3 |
| Native `df_vulkan_unload_mod_resources` | No native symbol on disk; managed placeholder only (§3.3) | §3.3 |
| Runtime CPU-fallback dispatcher | Design option only, never built (§6.1) | §6.1 FENCED |
| `VK_ERROR_DEVICE_LOST` handling | Fail-fast v1 (M9, EQ_A4): classified at 5 sites → `DeviceLossBoundary` → `Environment.FailFast` (§6.3) | §6.3 (Realized); §8 OQ-V1 CLOSED |
| Field save/serialization path | No field save path exists; `SaveSystem` is a stub (§7) | §7 |
| Godot residue | None — fully eradicated 2026-06-29/30 (F-5 CLOSED) | §0.2 L9 |

---

## §2 Architecture — device, presentation, slots

### 2.1 Instance, device, and queues

**Instance.** `VulkanInstance` owns `VkInstance` lifecycle: the 1.3 version gate (§0.1), extension activation (`VK_KHR_surface`, `VK_KHR_win32_surface`; `VK_EXT_debug_utils` when validating), and validation-layer activation (`VK_LAYER_KHRONOS_validation`). Validation defaults are build-flavored: `RuntimeOptions.EnableValidationLayer` is `true` under `#if DEBUG`, `false` in RELEASE (`src/DualFrontier.Runtime/RuntimeOptions.cs:18-23`) — validation ALWAYS-ON in development, zero third-party surface in production.

**Device and queue selection.** `VulkanDevice` selects the physical device and resolves two queue handles:

- **Graphics queue** — `GraphicsQueue` / `GraphicsQueueFamilyIndex` (`Graphics/VulkanDevice.cs`). Drives the render path and — via `TextureUploader` — staging uploads (`Graphics/TextureUploader.cs:121` submits to the graphics queue).
- **Async compute queue** — `AsyncComputeQueue` / `AsyncComputeQueueFamilyIndex` (`VulkanDevice.cs`). Selection prefers a **dedicated compute-only family** and falls back to any compute-capable family (`VulkanDevice.cs`). On hardware without a dedicated compute-only family, the async compute queue **aliases the graphics queue handle** — a single queue create-info is used and Vulkan returns the same `VkQueue` (`VulkanDevice.cs`).

Two corrections to the predecessor's queue story, to disk truth: (a) there is **no separate copy/transfer queue** — the predecessor's §2.3.1 listed a third "Copy/transfer queue" for asset transfers; on disk, transfers ride the graphics queue through `TextureUploader`; (b) the predecessor's "Graphics queue not used for compute" holds only when a dedicated compute-only family exists — the К-L19 *check* requires a compute-capable family to be resolvable (`HardwareCapabilityCheck.ShortfallOf`), and the selection logic accepts the graphics family as that family when nothing dedicated exists. What К-L19 guarantees is therefore *an addressable compute queue*, with dedicated-family async execution as the preferred topology, not a universal hardware fact.

**Composition and teardown.** `Runtime.Create` composes, in order: `InputEventQueue` → `Window` → `VulkanInstance` (+ `ValidationLayer`) → `VulkanDevice` → **К-L19 gate** → `VulkanSurface` → **F06 present-support gate** → `VulkanSwapchain` (→ `FrameCapture`, only when `RuntimeOptions.EnableFrameCapture` is set) → `VulkanRenderPass` + per-image `VulkanFramebuffer`s → graphics + compute `VulkanCommandPool`s → `MemoryAllocator` (bump allocator) → `ComputePipelineRegistry` → asset/sampler/uploader → sprite shaders + descriptor-set layout + pipeline layout + pipeline → batched `SpriteRenderer` (65,536 sprites per frame) → `UiRenderer`, which holds nothing on the card yet (§2.9) → `Camera2D`. Any construction failure disposes every partially-constructed component before rethrowing — the «no leaked Vulkan handles» exit criterion. `Runtime.Dispose` waits for the device with `WaitIdleForTeardown`, then tears down in strict reverse construction order.

**Sprite batch.** A frame's sprites go into one batch, grouped by texture. A renderer serves at most 64 textures over its whole life, disposed ones included; the next one throws. The index buffer covers 10,000 quads from vertex 0, so a longer group is drawn in several calls that differ only in their vertex offset. The vertices live in a ring with one slot per swapchain image of the first swapchain. The ring refuses a slot whose batch is recorded and not submitted; that the GPU has finished with a submitted batch is known only to the caller's frame fence (§5.3).

**P/Invoke pattern.** All Vulkan and Win32 entry points are hand-written `[LibraryImport]` declarations (source-generated marshalling), e.g.:

```csharp
[LibraryImport("vulkan-1.dll", EntryPoint = "vkCreateInstance")]
internal static partial VkResult vkCreateInstance(
    in VkInstanceCreateInfo pCreateInfo, IntPtr pAllocator, out IntPtr pInstance);
```

Direct-`LibraryImport` dispatch (rather than `vkGetInstanceProcAddr` procedure-address loading) is the shipped choice; migrating post-foundation if profiling demands remains an open decision (§8). The full V0 foundation shipped on hand-written bindings without a binding library — the predecessor's R1 binding-tedium risk is resolved moot.

### 2.2 Window and input truth

**Window.** One backend per windowing system behind `IWindow`, selected at `Window/PlatformWindow.cs`. On Windows `Win32Window` registers the class, creates the window, and pumps messages; on Linux `XcbWindow` opens an xcb connection, creates the window, registers WM_DELETE_WINDOW, and drains `xcb_poll_for_event`. Either way the pump runs on the thread that owns the window — in production, the Launcher main thread — and lifecycle events (close, resize, focus) and raw input are translated into typed events and enqueued. `IWindow` carries no platform-tagged handle: surface creation lives behind the window (`IWindow.CreateVulkanSurface`), because Win32 needs an HINSTANCE plus an HWND while XCB needs a connection plus a window id. The resize decode — skip 0×0, skip unchanged — is stated once in `Window/WindowEventDecode.cs` and obeyed by both (LINUX_PRESENT_1, 2026-08-26).

**Input event surface (shipped).** `InputEventQueue` is an **unbounded `ConcurrentQueue<IInputEvent>`** channel (`src/DualFrontier.Runtime/Window/InputEventQueue.cs:13`) with `Enqueue`/`TryDequeue`/`Count`. Event types cover keyboard, mouse button/move/wheel, the pointer leaving, window resize, and window focus; `WM_SETFOCUS`/`WM_KILLFOCUS` are translated and enqueued as `WindowFocusEvent(Focused: true/false)` (`Window/Win32Window.cs`; the XCB arm mirrors it on FOCUS_IN/FOCUS_OUT).

**Where input goes.** Keys are named by their place, a press says whether it repeats and which modifiers are held, and every mouse event carries its position. `InputRouter` in the Launcher empties the queue once a frame: to the open screen (`IInputScreen`), otherwise to nobody; a closed screen sees first presses of keys, to find the one that opens it. The loss of the focus pauses the simulation, its return releases it, and a window that never had it runs on (`Program.FollowFocus`). A game with an open development bridge does not follow the focus. F10 is kept from Windows, which would open the menu of the window. The input → simulation path **does not exist** (§8).

**Presentation bridge (shipped, one-way).** The Domain → render channel is `PresentationBridge`: an **unbounded `ConcurrentQueue<IRenderCommand>`** (`src/DualFrontier.Application/Bridge/PresentationBridge.cs:21`), enqueued from any domain thread, drained only by the render backend's main thread via `DrainCommands` (`PresentationBridge.cs:45-52`). The link is strictly one-way; `QueueDepth` is the only diagnostic surface. There is no backpressure mechanism on either queue — both are unbounded by construction; the sole consumer discipline is the per-frame drain.

> **FENCED (target / planned — not current truth):** Input forwarding into the Domain — an input bridge carries events from the Launcher loop into Application and gives Domain systems a typed input stream. Planned — see [ROADMAP](../ROADMAP.md), Native foundation tracks; the *contract* of it (ownership, ordering, bounding) is an open architecture question (§8).

### 2.3 Swapchain and recreation

**Shipped mechanics.** `VulkanSwapchain` owns the swapchain and its image views: `AcquireNextImage(signalSemaphore, signalFence, out bool outOfDate)` surfaces `VK_ERROR_OUT_OF_DATE_KHR` as a flag while treating `VK_SUBOPTIMAL_KHR` as success (`Graphics/VulkanSwapchain.cs:59-64`); `Present(queue, waitSemaphore, imageIndex)` returns an out-of-date flag likewise (`VulkanSwapchain.cs:93`); `Recreate(width, height)` rebuilds the swapchain (`VulkanSwapchain.cs:43`). `Runtime.RecreateFramebuffersForSwapchain` rebuilds the framebuffer list over the new images. Every `Swapchain.Recreate` must be followed by it, with the device idle, before the next frame is recorded: the old framebuffers name destroyed image views, and recording a render pass over them crashes in the driver. The images are asked for as colour attachments and nothing else. Only `RuntimeOptions.EnableFrameCapture` adds `VK_IMAGE_USAGE_TRANSFER_SRC_BIT`; a surface whose supported usage lacks it then fails `Runtime.Create` with a message that names the option (section 5.6).

**Production recreation flow.** `LauncherRenderer.RenderFrame` meets an out-of-date swapchain at acquire, where it skips the frame, and at present, after it has waited for the frame's fence. Both call `LauncherRenderer.RecreateSwapchain`: return if the window is closing (shutdown-race guard), `VulkanDevice.WaitIdle()`, `Swapchain.Recreate(w,h)`, `RecreateFramebuffersForSwapchain()`, `PerImageSemaphores.Resize(imageCount)`, then re-fit the `Camera2D` viewport and zoom. A failed wait throws and nothing is replaced.

**Recreation transaction (Realized — EQ_A4 / Cascade D).** Swapchain recreation is a prepare-before-reclaim transaction. `VulkanSwapchain.Recreate` builds the new swapchain + image views into locals (with `oldSwapchain` as the hint), commits them onto the instance in one infallible field assignment, then reclaims the old set; `Runtime.RecreateFramebuffersForSwapchain` builds the new framebuffer list, swaps it in, then disposes the old set. Both, and `PerImageSemaphores.Resize`, reuse the all-or-nothing `PrepareBeforeReclaim.Build` primitive, so a mid-prepare failure rolls back the partial new work and leaves the old set intact — no zero-framebuffer window, no rollback gap. The seven-stage transaction law is owned by ELT §2.5 (Realized at EQ_A4).

The prepare-before-reclaim recreation transaction (build new swapchain/views/framebuffers alongside via Vulkan's `oldSwapchain`, quiesce, commit by single-assignment swap, then best-effort reclaim of the old set) is specified in [ENGINE_LIFECYCLE_AND_TRANSACTIONS.md](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) §2.5 (seven-stage vocabulary) and **Realized at EQ_A4 / Cascade D** — §8 OQ-V3 CLOSED. (Converted from FENCED to current truth: code on disk at the amending HEAD, anchors re-verified.)

### 2.4 Threading model

[THREADING.md](./THREADING.md) is the concurrency authority — thread census, scheduler execution truth, happens-before rules. The substrate's contribution to the process model is deliberately minimal (L8): **one render thread merged with the OS message pump** — in production, the `DualFrontier.Launcher` main thread — beside the existing self-ticking simulation thread. Domain tick scheduling is untouched by substrate work; per К-L12 (KERNEL_ARCHITECTURE.md Part 0) scheduling authority is native, and THREADING.md owns the current-vs-target wiring statement for it.

```
┌──────────────────────────────────────────────────────────────────┐
│ Process threads (production composition — Launcher)              │
├──────────────────────────────────────────────────────────────────┤
│  Main thread (Launcher: window + render — MERGED, L8)            │
│    Win32 message pump (Window.PumpMessages)                      │
│      → InputEventQueue (typed events incl. focus)                │
│    InputRouter — to the open screen, else dropped (§2.2)         │
│    LauncherRenderer.RenderFrame:                                 │
│      drain PresentationBridge → RenderCommandDispatcher          │
│        → SceneState → Runtime.RecordSpritesFrame                 │
│      acquire → record → submit → present                         │
│      per-image renderFinished semaphores + shared imageAvailable │
│      + frame fence Wait/Reset each frame (§5.3)                  │
│                                                                  │
│  Simulation thread (GameLoop — self-ticking background thread,   │
│  30 TPS fixed step; GameLoop.cs)                              │
│    system execution per THREADING.md (native graph authority     │
│    per К-L12; managed executor as current wiring)                │
│    → PresentationBridge.Enqueue (any-thread producer)            │
│    [designed home of V1 compute dispatch — no production         │
│     dispatch site exists today; §1.1, §4.3]                      │
│                                                                  │
│  GPU (asynchronous to CPU)                                       │
│    async compute queue — compute dispatches (may alias graphics  │
│      queue on non-dedicated hardware — §2.1)                     │
│    graphics queue — recorded command buffers + staging uploads   │
│    fences signal completion back to CPU                          │
│                                                                  │
│  Worker threads — managed phase parallelism                      │
│  (THREADING.md owns this model)                                  │
└──────────────────────────────────────────────────────────────────┘
```

**Cross-thread channels.** Exactly two substrate-adjacent queues cross threads: `PresentationBridge` (simulation → render, drained per frame) and `InputEventQueue` (window → consumer; today emptied by `InputRouter` on the same thread that fills it — §2.2). Compute dispatch, when a consumer exists, is a *synchronous* call on the dispatching thread: `V1DiffusionPipeline.ExecuteIteration` → native `dispatch_compute_field` → returns after the fence signals (§5.1) — so a subsequent `FieldHandle<T>.ReadCell` on that thread sees the dispatched result. The opt-in К-L7.1 pipeline-managed alternative (bounded one-tick slot-tail lag) is §2.5/§5.2. Thread-ownership rows for every GPU-adjacent object are tabulated in [CONCURRENCY_AND_MEMORY_MODEL.md](./CONCURRENCY_AND_MEMORY_MODEL.md) §2.3.

### 2.5 Pipeline depth and slots (К-L16, К-L7.1)

Per К-L16 (KERNEL_ARCHITECTURE.md Part 0), the substrate supports simulation-tick pipeline depth **D = 2 by default, configurable 1–3**, for *pipeline-managed* dispatches: the simulation thread may run D ticks ahead of the display thread for those dispatches, giving cross-layer async operations a full pipeline-depth window to complete without blocking simulation. Per К-L7.1, pipeline-managed field reads bind to the **slot tail**: sim-thread reads of a pipeline-managed field see the slot-tail state (sim_tick − 1) without a per-read fence query; К-L7 atomic-from-observer is preserved *within* a slot boundary, and cross-slot reads see different snapshots. Display reads take `CurrentSimTick − D` for pipeline-managed display state.

**Slot data model — preserved verbatim from the shipped header** (`native/DualFrontier.Core.Native/include/pipeline_slot.h:45-64`):

```c
// Slot state machine per spec §3.10 Item 33 verbatim.
typedef enum {
    SlotState_Empty = 0,           // Initial state, no sim_tick assigned
    SlotState_Dispatched = 1,      // Sim thread dispatched compute work к GPU
    SlotState_FenceCompleted = 2,  // GPU finished, results available
    SlotState_ReadableAsTail = 3   // Display/sim thread reads from here
} SlotState;

// PipelineSlot struct verbatim from spec §3.10 Item 33.
//
// fields_snapshot_ptr: К-L7.1 binding subject — pipeline-managed FieldStorageSnapshot.
// compute_fence_handle: VkFence opaque (cast к/от VkFence в integration code).
// world_snapshot_ptr: NativeWorld snapshot pointer (К-L7.1 binding subject).
typedef struct {
    uint64_t sim_tick;
    void* world_snapshot_ptr;
    void* fields_snapshot_ptr;
    void* compute_fence_handle;
    int32_t state;  // SlotState enum value (int32 для C ABI portability)
} PipelineSlot;
```

**Fence orchestration** tracks slot transitions `Empty → Dispatched → FenceCompleted → ReadableAsTail`. The shipped C ABI (`pipeline_slot.h`): `df_pipeline_init(depth)` / `df_pipeline_reset` / `df_pipeline_get_depth`; `df_pipeline_allocate_slot(sim_tick, out_slot)` (cycles through D slots; returns null when all D slots are in flight — the К-L16 backpressure point); `df_pipeline_get_slot(slot_offset, out_slot)` with `0` = current, `-1` = previous (the К-L7.1 sim-thread tail read), `-2..-D` = display tail; `df_pipeline_set_fence(slot, vk_fence)`; `df_pipeline_check_fences(out_transitioned)`; `df_pipeline_force_fence_completed(slot)`; `df_pipeline_transition_to_tail(slot)` (fires the slot-transition wake hook); `df_pipeline_is_quiescent(out)` — the К-L18 precondition primitive: quiescent means every slot is `Empty` or `ReadableAsTail` (no in-flight compute), consumed by the mod-unload chain before mod operations. Save/load slot-metadata serialization primitives also ship (§7.1).

**Wiring truth, stated honestly.** The slot state machine, its C ABI, and the managed mirror (`src/DualFrontier.Core.Interop/PipelineSlotInterop.cs`) are on disk and test-exercised (7 dedicated interop tests on disk — `PipelineSlotInteropTests.cs`; 35 interop tests + 14 native selftest pipeline scenarios recorded at К10.3 v2 closure). Two integration edges are explicitly *not* live:

- `df_pipeline_check_fences` is a **recorded stub**: it returns "zero slots transitioned" without polling — actual `vkGetFenceStatus` integration was deferred to the Phase.Compute commit that has a `VulkanAttachment` context, and callers are directed to `df_pipeline_force_fence_completed` (test path) meanwhile (`native/DualFrontier.Core.Native/src/pipeline_slot.cpp:153-163`).
- **No production consumer opts in.** Phase.Compute infrastructure (`phase_compute.h/.cpp` — named `Update/Compute/Display` phases, per-tick dispatch registry, single-`VkQueueSubmit` batching of up to 256 dispatches) is scaffold; actual pipeline-managed compute consumers were scoped out of К10.3 v2 and have not arrived since. The `FenceCompleted → ReadableAsTail` wake hook has an observable fire counter, and the `[WakeOnSlotTransition]` consumer attribute exists (`src/DualFrontier.Contracts/Scheduling/WakeOnSlotTransitionAttribute.cs`), but subscriber-registry integration for it is Planned — THREADING.md states the same.

**Coexistence law (current truth).** The V1 synchronous dispatch path (К-L7 — §5.1) is the default and remains fully operational, orthogonal to the slot machinery; К-L7.1 pipeline management is opt-in per field, an author choice per К-L9 «Vanilla = mods». Nothing on disk forces any field onto the slot path today, and nothing routes through it in production.

### 2.6 Display composition (К-L17)

Per К-L17 (KERNEL_ARCHITECTURE.md Part 0), display output is composed from layers with independent latency contracts. The framework lives one architectural layer **above** the substrate — `src/DualFrontier.Application/Display/` (`CompositionFramework.cs`, `SimStateLayer.cs`, `IntentOverlayLayer.cs`, `CombatFeedbackLayer.cs`, `Layer.cs`, `ILayerRenderContext.cs`) with the mod-facing attribute surface in `src/DualFrontier.Contracts/Display/` (`LayerAttribute.cs`, `LayerType.cs`). The substrate's role under К-L17 is fixed: it exposes rendering primitives (`SpriteRenderer`, `Camera2D`, `TileMap`); layer composition operates above them and above the preserved `IRenderer` interface, not by extending them.

**Wiring truth.** The composition framework is on disk and test-exercised (`tests/DualFrontier.Application.Tests/Display/`), but the production render path does **not** route through it: `LauncherRenderer` drains the bridge and records sprites directly (§2.2), and `CompositionFramework` has zero production consumers at HEAD. К-L17's three-layer model is therefore framework-shipped, composition-pending.

> **FENCED (target / planned — not current truth):** The К-L17 composed pipeline — (1) **SimStateLayer**: the V substrate render path as the default layer slot, reading slot tail for pipeline-managed display state (К-L16 `D × tick_period` latency) or current state for К-L7 sync fields; (2) **IntentOverlayLayer**: current input state read from `InputEventQueue` at display-tick time, ≤ 16 ms contract (blocked today on the same missing input forwarding as §2.2); (3) **CombatFeedbackLayer**: Fast-tier event consumers per К-L15 (KERNEL_ARCHITECTURE.md Part 0) rendering damage numbers/hit feedback, ≈ ≤ 17 ms event-to-visible. Composition order: SimState first, intent + combat overlays on top, static layers last. Mod-registered layers use `[Layer(LayerType.Intent | CombatFeedback)]` plus registry-emitted `kernel.layer.intent:{FQN}` / `kernel.layer.combat_feedback:{FQN}` tokens (observable via `GetKernelCapabilities()`, not manifest-declarable — MOD_OS_ARCHITECTURE.md §3.2) — vanilla layers register through the identical pattern per К-L9. Wiring the framework into the Launcher path is Planned — see [ROADMAP §V substrate](../ROADMAP.md).

### 2.7 Asset pipeline

PNG loading flow, all substrate-owned:

```
disk PNG file
  → PngDecoder.Decode                 (manual chunk parsing: IHDR/IDAT/IEND; DEFLATE via BCL
                                       DeflateStream; Sub/Up/Average/Paeth unfiltering; CRC32;
                                       RGBA8 output — other formats deferred)
  → PngImage (RGBA bytes + dimensions)
  → VulkanImage.CreateFromPngImage    (staging upload via TextureUploader on the graphics queue,
                                       with layout transitions)
  → SpriteTexture (image + sampler) + AtlasRegion rects
  → Sprite instances → SpriteRenderer.Submit   (consumed by the Launcher's SceneState)
```

`AssetManager` finds a relative root from the directory of the manifest upwards (`RuntimeOptions.AssetSearchStart`, `ProgramDirectory.FindUpwards`); `Runtime.Create` loads sprite shader modules through the resolved root (`Runtime.cs`). The production atlas today is procedurally generated in the Launcher (`LauncherProceduralAtlas`) and uploaded once at composition (`Game.cs`); atlas metadata format (code vs data file) remains an open decision (§8).

### 2.8 Relationship to the K substrate

The V substrate (this document) and the native ECS kernel are two independent native layers under the managed Application layer, symmetric by design: pure P/Invoke each (`vulkan-1.dll` for V; `DualFrontier.Core.Native.dll` for K), thin managed adapters, single ownership boundary, direction-disciplined. Rendering knows nothing of ECS storage; the kernel knows nothing of Vulkan. The single integration point is field compute: **storage is K's** (`RawTileField` — [FIELDS.md](./FIELDS.md)), **compute is V's**, and the binding is `FieldStorageBinding` handing Vulkan handles to the kernel via `df_world_attach_vulkan` (§4.3). Native-side C ABI conventions (status codes, exception swallowing at the boundary) are the kernel document's law and apply unchanged to the compute entry points.

### 2.9 Views over the sprites

`Runtime.Ui` draws an `IUiView`: `LauncherRenderer.Screen` names it, and null draws nothing. It draws in the render pass of the sprites, after them, with a pipeline of its own, so that neither the ambient tint nor the grouping by texture touches it.

- **The contract.** A view draws on `IUiCanvas`: filled shapes with cut corners, borders, lines, text, one clip area. What is drawn later lies above. Lengths are in units of a design of 1280 by 720, which one factor scales to the window and which stands in the middle; `Window` is the whole window in these units. Edges go to whole pixels.
- **When it draws.** The view is asked only when its `Revision` or the size of the window has changed, or when a frame without a view lay between. In between, its last instances are recorded again, and the frame allocates nothing for them. Each piece between two changes of the clip area is one draw call.
- **Text** comes from one atlas of distances with one channel (`assets/fonts/ui.dfatlas`), so one size serves every size of text. Characters in a row that a face lacks are one empty box. It is baked offline from fonts under the Open Font License by `tools/font-atlas` and committed; the published game carries the licences.
- **On the card.** Pipeline, atlas and one buffer of instances are made with the first view and kept until the runtime is disposed, because the allocator gives nothing back. The buffer is written after the fence of the last frame (§5.3); a new drawing over a recording that is not submitted throws.
- **Loading.** The atlas and the two shaders are read on another thread while the game starts, and `LauncherRenderer.Initialize` waits for them, so a game without these files is refused at its start.
- **Colour.** Colours are given in sRGB. On a swapchain that is not sRGB the shader of the views encodes them itself, and what is translucent comes out a little darker. The sprites have no such handling.
- **Mapping.** `MemoryAllocator.Map` is the only place that maps memory. It maps a block once and keeps it mapped, because buffers that do not know each other share it.

### 2.10 A planet behind the sprites

`Runtime.RecordSpritesFrame` takes a `PlanetBackdrop` and draws it first in the pass of the sprites; without one the frame is what it was. The caller makes it with `Runtime.CreatePlanetBackdrop`, keeps it and disposes it before the runtime. No host makes one yet.

- **Two passes.** The planet is costly and soft, the sky cheap and sharp. So the planet goes into a picture of 640 by 640 half floats, in a pass of its own before that of the sprites, and each frame draws the sky and that picture in it. The pass ends with the picture readable by a shader and with a dependency on the fragment shader that reads it (`VulkanRenderPass`, `sampledAfterwards`); the validation layer sees a missing dependency only with synchronization validation, which no suite run switches on.
- **When it draws.** `Time` is the caller's, in seconds, and counts in steps of a twentieth. The picture is drawn anew when the step, the `Seed` or the size of the window has changed, so one time and one seed are one picture, and a time that stands costs the sky alone. A frame allocates nothing for it.
- **The recording counts.** A frame that drew the picture has to be submitted, because later frames show it as it is. The picture is one, and one frame is in flight (§5.3), so the frame before has read it.
- **Its place** is in the units of the views (§2.9), beside their texts, at every size of the window.

---

## §3 Mod GPU surface

### 3.1 Design allocation (К-L9)

Per К-L9 «vanilla = mods» (KERNEL_ARCHITECTURE.md Part 0), compute shaders belong to mods, not the engine. The substrate ships *mechanisms* (V1 diffusion template, V2 wave template when authored, dispatch + fence + point-query plumbing); mods own every gameplay field and its parameters. Third-party mods extend through the same registration API as vanilla.

> **FENCED (target / planned — not current truth):** The designed allocation: `Vanilla.Magic` owns the mana field + isotropic V1 configuration; `Vanilla.Electricity` owns the power field + anisotropic V1 configuration; `Vanilla.Movement` owns routed flow-field configurations on V2. Mod startup registers fields and pipelines through the `IModApi` v3 sub-APIs — illustrative design sketch (string ids throughout, matching the shipped ABI; the `ComputePipelines.RegisterPipeline` and `Systems.RegisterFieldUpdate` calls shown **do not exist yet**):
>
> ```csharp
> public class MagicMod : IMod
> {
>     public void Initialize(IModApi api)
>     {
>         var manaField = api.Fields.RegisterField<float>("vanilla.magic.mana", 200, 200);
>         var diffusion = api.ComputePipelines.RegisterPipeline(
>             "vanilla.magic.mana_diffusion",
>             EmbeddedResource.Load("shaders/mana_diffusion.spv"));
>
>         api.Systems.RegisterFieldUpdate(
>             "ManaFieldUpdate",
>             phase: SimulationPhase.PostPawn,
>             interval: TickInterval.Every(30),          // mana diffuses slowly
>             handler: ctx => manaField.DispatchCompute(diffusion, manaParams, iterations: 5));
>     }
> }
> ```
>
> The registration surface, per-mod resource tracking (feeding §3.3), and the demonstration mods (mana, electricity, movement — the Q-R-1 M-V series) are Planned — see [ROADMAP §V substrate](../ROADMAP.md). Exact API law at landing time is [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md)'s to ratify.

### 3.2 On-disk truth

- **`IModApi.Fields` is not wired in production.** `RestrictedModApi` builds `RestrictedFieldApi` only when it receives a field registry, and `ModIntegrationPipeline.Apply` constructs it without one, so `Fields` is `null`. The contract (`src/DualFrontier.Contracts/Modding/IModFieldApi.cs`) exposes `RegisterField<T>(string id, int width, int height)`, `GetField<T>(string id)`, `IsRegistered(string id)` — string field ids namespaced by mod id (`"vanilla.magic.mana"` for mod `vanilla.magic`), capability-gated at acquisition. Storage semantics defer to [FIELDS.md](./FIELDS.md).
- **`IModApi.ComputePipelines` is a placeholder returning `null`.** The production property is hardwired: `public IModComputePipelineApi? ComputePipelines => null;` (`RestrictedModApi`). The contract itself (`src/DualFrontier.Contracts/Modding/IModComputePipelineApi.cs`) carries only a `Name` property and a self-describing placeholder comment — there is **no registration or dispatch member in the contract today**, and no `DispatchCompute` symbol exists anywhere in `src/` (grep-verified). Mods must null-check and degrade gracefully.
- **No mod registers a compute pipeline.** `Vanilla.{Combat,Inventory,Magic,Pawn,World}` register nothing: `Initialize` logs the slice's promise, and the mechanics are W5 work. `Vanilla.Core` is the shared mod that holds those promises. `Vanilla.Scenario` and the Weather pair ship content and no pipeline. `Vanilla.Electricity`, `Vanilla.Water` and `Vanilla.Movement` do not exist as projects.
- **The V1 pipeline is engine-composed.** Where V1 runs at all (smoke test, tests), pipelines are constructed via the `Runtime` factories (§4.3), not via any mod surface.

### 3.3 Mod unload — V resource cleanup (Step 3.6)

The mod-unload chain (MOD_OS_ARCHITECTURE.md §9-series law) includes a V-substrate cleanup step. Its on-disk truth at HEAD, precisely:

- **Managed placeholder shipped.** `VResourceCleanup.UnloadModResources(modId)` exists and is invoked from the unload pipeline; it **returns `Success = true` with zero counts** — pipelines/descriptor-sets/buffers/images destroyed all `0` — because no pipeline-managed mod resources can be registered yet (`src/DualFrontier.Application/Bridge/VResourceCleanup.cs:52-68`). Per the MOD_OS best-effort law, Step 3.6 failures would surface as validation warnings, not halt the chain.
- **No native primitive exists.** `df_vulkan_unload_mod_resources` has **no symbol in the native tree** (grep over `native/` headers and sources: zero hits) — the predecessor presented the C signature and `VulkanModUnloadResult` struct as a landed ABI; on disk they are design-only, mirrored in shape by the managed `Result` class. This document records the C-level surface as design, not shipped.
- **Precondition already real.** The К-L18 quiescent-state check that must precede Step 3.6 *is* shipped — `df_pipeline_is_quiescent` (§2.5) — so the ordering contract holds even while the cleanup body is vacuous.

> **FENCED (target / planned — not current truth):** Full implementation lands when mod-registered Vulkan resources exist to clean: the native `df_vulkan_unload_mod_resources(const char* mod_id, VulkanModUnloadResult* out)` primitive performing `vkDestroyPipeline` / `vkFreeDescriptorSets` / `vkDestroyBuffer` / `vkDestroyImage` over per-mod-tracked handles, best-effort sequential, error messages surfaced in the result struct; the managed wrapper switches from placeholder to P/Invoke translation. Per-mod resource tracking parallels the pipeline-registration bookkeeping of §4.3. Sequenced with the mod-facing registration surface (§3.1) — see [ROADMAP §V substrate](../ROADMAP.md); [RESOURCE_OWNERSHIP_AND_LIFETIME.md](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) holds no per-handle lifetime rows for them; they are added there with the registration surface.

---

## §4 Compute path

### 4.1 Two compute domains

The compute use case serves two architecturally distinct workload categories; both remain LOCKED as supported domains.

**Domain A — field updates (primary, foundational; V1 + V2 primitives).** Spatial scalar/vector fields stored as dense 2D grids; each cell updates per tick (or sub-tick) via local-stencil operations — diffusion (V1), wave propagation (V2), decay. Embarrassingly parallel; one shader invocation per cell. Storage is the kernel's `RawTileField` (K9; layout, conductivity map, storage flags, span law all per [FIELDS.md](./FIELDS.md)). Field-based mechanics are not an optimization target; they are a generative architectural pattern that absorbs new gameplay mechanics through additive registration — the reason compute is foundational in this substrate.

**Domain B — entity-keyed bulk computation (secondary, deferred disposition).** Per-entity uniform calculations that scale poorly on CPU at high entity counts (the original projectile case). Suitable when per-entity work is branch-free, counts are high (≳ 500), and output tolerates one-tick asynchronous readback. Storage would expose native component spans directly as SSBO content, no marshalling. **Substrate disposition is deferred**: whether Domain B becomes a V3+ primitive, its own substrate, or stays consumer-level is decided at the amendment that reactivates projectile bulk-compute work (§8; sketch preserved in §4.7 FENCED).

### 4.2 Why GPU compute is foundational here (rationale, carried)

The pre-pivot deferral rationale (managed-runtime dispatch overhead of 0.5–2 ms per roundtrip, breakeven ≈ 500 projectiles) was correct for the managed-era architecture and **does not apply** post-pivot: the dispatch path is native → `vulkan-1.dll` with no managed crossings, component/field data is already SoA, and the Vulkan device is already live for rendering. Native dispatch overhead is microseconds. For Domain A the choice was never "CPU now, GPU when scale demands" — it is "field math on CPU forever (with a scaling cap) vs. field math on GPU (free at any scale)"; given the К-L19 hardware baseline and the architectural fit, the GPU path is structurally preferable and is the shipped law. Domain B retains the threshold-driven deferral story.

### 4.3 V1 diffusion — the shipped primitive

**Mathematical model.** One shader template serves both variants:

- Isotropic (mana, basic spread): `∂P/∂t = D·∇²P + S(x,y) − K·P` — uniform D.
- Anisotropic (electricity/water — wires/pipes channel flow): `∂P/∂t = ∇·(D(x,y)·∇P) + S(x,y) − C(x,y)·effectiveness(P)` — per-cell D; wire/pipe tiles D ≈ 10.0, off-path D ≈ 0.1, insulators D = 0.0.

**Shipped shader truth** (`tools/shaders/diffusion.comp`, verified): a single ~65-line GLSL compute shader, `local_size 8×8`, three storage-buffer bindings — `FieldIn` (readonly), `FieldOut` (writeonly), `Conductivity` (readonly) — and a 16-byte push-constant block `{ float decayCoefficient; float deltaTime; uint width; uint height; }`. The per-cell D always comes from the conductivity buffer: a uniform-valued buffer *is* the isotropic case; a per-cell map *is* the anisotropic case — one template, parameter-selected, exactly as designed. The flow rule is the asymmetric `flow(self → neighbour) = min(D_self, D_neighbour) · (P_n − P_self)`, which guarantees blocking when either tile is a non-conductor — "narrow wave" along a wire is emergent, not coded. Boundary handling: a missing neighbor contributes zero flow (equivalent to a reflective boundary), matching the CPU reference convention. Two precision notes against the older prose: the **source term `S(x,y)` is not in the shipped shader** — sources are applied managed-side (`FieldHandle<T>.WriteCell`) between dispatches; and the **diffusion coefficient has no dedicated push constant** — conductivity carries it entirely.

**Registration and dispatch plumbing (all string-addressed).** The shipped C ABI on `df_capi.h` — corrected here to the on-disk signatures; the predecessor's §3.4 sketch showed `uint32_t field_id` parameters, contradicting both its own shipped bridge and the string-id law of [FIELDS.md](./FIELDS.md), and that sketch is superseded by the following (the one-line correction the corpus rework owes this section). Key signatures exact; mid-block field accessors are compressed with elided parameters marked `…`:

```c
/* Field surface (storage law: FIELDS.md; all functions string-addressed) */
DF_API int32_t  df_world_register_field(df_world_handle, const char* field_id,
                                        int32_t width, int32_t height, int32_t cell_size);
DF_API int32_t  df_world_field_unregister(df_world_handle, const char* field_id);
DF_API int32_t  df_world_field_read_cell / _write_cell(…, const char* field_id, …);
DF_API int32_t  df_world_field_acquire_span / _release_span(…, const char* field_id, …);
DF_API int32_t  df_world_field_set_conductivity(…, const char* field_id, …);
DF_API float    df_world_field_get_conductivity(…, const char* field_id, …);
DF_API int32_t  df_world_field_set_storage_flag / _get_storage_flag(…, const char* field_id, …);
DF_API int32_t  df_world_field_swap_buffers(df_world_handle, const char* field_id);
DF_API int32_t  df_world_field_count(df_world_handle);

/* Compute surface (V0.B; df_capi.h) */
DF_API int32_t  df_world_attach_vulkan(df_world_handle,
                    void* vk_instance, void* vk_physical_device, void* vk_device,
                    void* vk_async_compute_queue, uint32_t async_compute_queue_family_index);
DF_API uint32_t df_world_register_compute_pipeline(df_world_handle,
                    const char* pipeline_name, const uint8_t* spirv_bytecode, int32_t spirv_size,
                    uint32_t descriptor_binding_count, uint32_t push_constant_size);
DF_API int32_t  df_world_field_dispatch_compute(df_world_handle,
                    const char* field_name, uint32_t pipeline_id,
                    const uint8_t* push_constant_data, int32_t push_constant_size,
                    uint32_t dispatch_x, uint32_t dispatch_y, uint32_t dispatch_z);
DF_API int32_t  df_world_compute_pipeline_count(df_world_handle);
```

Identity law as shipped: **fields are addressed by string id everywhere**; a compute *pipeline* registers under a string name and receives a non-zero numeric `pipeline_id` (monotonic from 1) used for dispatch — 0 signals registration failure (duplicate name, empty/misaligned SPIR-V, Vulkan object creation failure).

**Managed layers above the ABI.**

- `DualFrontier.Core.Interop`: `NativeWorld.Fields` (`NativeWorld.cs`) → `FieldRegistry` (`Register<T>`, `Get<T>`/`TryGet<T>`/`IsRegistered`/`Unregister`/`Count`) → `FieldHandle<T>` (`ReadCell`/`WriteCell` at `FieldHandle.cs:43,63`, `AcquireSpan()` returning the ref-struct `FieldSpanLease<T>` at `:82`, `SetConductivity`/`GetConductivity` at `:103,120`, `SetStorageFlag`/`GetStorageFlag` at `:134,152`, `SwapBuffers` at `:166`). Semantics (mutation rejection while spans are active, span lifetime, ping-pong law) are FIELDS.md's.
- `DualFrontier.Runtime.Compute`: `FieldStorageBinding` wraps world attachment and pipeline registration — `Attach(VulkanInstance, VulkanDevice)` (`FieldStorageBinding.cs:31`) hands the instance/physical-device/device/async-compute-queue handles to the kernel via `df_world_attach_vulkan`; `Register(name, spirv, bindingCount, pushConstantSize)` (`:54`) wraps pipeline registration; `DispatchField(...)` (`:66`) wraps dispatch. `V1DiffusionPipeline` composes on top: construction registers the diffusion pipeline (3 bindings, 16-byte push range) and `ExecuteIteration(fieldName, pushConstants, dispatchX, dispatchY)` performs one synchronous iteration; the consumer owns the iteration loop (typical gameplay use 5–10 iterations per dispatch tick). The kernel copies the result back into the primary buffer, so the next iteration reads it as it is; a `SwapBuffers` between iterations would replace it with the back buffer, which no dispatch writes.
- `Runtime` facade factories: `CreateFieldStorageBinding(NativeWorld)` (`Runtime.cs` — world ownership stays with the caller; validates attachment) and `CreateV1DiffusionPipeline(binding, pipelineName)` (`Runtime.cs` — loads `diffusion.comp.spv` once via the AssetManager root and caches the bytecode for subsequent registrations).

**Native dispatch flow (К-L7 sync path).** `dispatch_compute_field` maintains per-field shadow `VkBuffer`s (input + output + conductivity), uploads CPU field state, records and submits the dispatch to the attached async-compute queue, **blocks on the dispatch `VkFence`**, then reads the GPU result back into the field's primary CPU buffer (`native/DualFrontier.Core.Native/include/compute_dispatch.h:1-11`; fence wait at `src/compute_dispatch.cpp:326-332`). Two architectural consequences: the **CPU-side `RawTileField` remains the canonical state at every instant the call is not executing** (the GPU is a transient executor, which is what makes the CPU oracle and the future save story coherent — §6.2, §7), and dispatch is a blocking simulation-thread operation by design (§5.1). Failure modes returned as `false`/0: unknown pipeline id, unregistered field, Vulkan operation failure, push-constant overflow, world not Vulkan-attached.

**Consumers today.** The registration round-trip and dispatch are exercised by `ComputePipelineRegistrationTests`, the V1 suites, and the smoke-test field scenes (isotropic 200×200; anisotropic wire-path). No production dispatch site exists (§1.1). The separate `ComputePipelineRegistry` on the `Runtime` facade (`Compute/ComputePipelineRegistry.cs`) is a substrate-side named registry owning `VulkanComputePipeline` + `VulkanComputeDescriptors` objects for runtime-composed consumers; it is composed at startup and disposed with the facade — distinct from the kernel-side registration used by the V1 field path.

**Managed-side gameplay patterns (design allocation, mod-level; carried).** Storage cells (batteries/tanks/thermal mass) are gameplay-level dynamic spikes on the topology, not a shader feature: the owning mod modulates cells between dispatches (`storage[t+1] = α·storage[t] + (1−α)·field_local[t]`, release `β·storage[t]` on demand; α ≈ 0.95–0.99). Cliff-threshold consumer effectiveness (the electricity 60% rule: full effect at `P ≥ demand`, proportional in `[0.6·demand, demand)`, zero below) is computed managed-side after the field update — below-threshold consumers pull nothing, freeing capacity, and the system self-stabilizes. Both belong to consumer mods per К-L9; the substrate shader stays simple.

### 4.4 V2 wave — design rationale (not on disk)

> **FENCED (target / planned — not current truth):** **V2 — scalar field + wave-propagation shader through a discrete topology overlay.** Routed (not isotropic), **breakable** — propagation respects walls / cliffs / closed pipes / cut cables. Distance and direction fields fall out as **side products** of propagation, which is why no separate flow-field-infrastructure primitive exists (folded here by the Q-G-2 reductions).
>
> **Baseline math (Option B — distance-ish field via diffusion):** `∂D/∂t = ∇²D − K·D + spike_at_target`. Not geodesic-accurate, but produces a correct gradient toward the target; cheaper, less machinery, ~99% gameplay-equivalent for a colony sim (pawns don't optimize paths; players don't notice ~5% suboptimal routing).
>
> **Deferred math (Option A — eikonal):** `‖∇D(x,y)‖ = 1/speed(x,y)` with `speed` 1.0 open ground / 0.5 difficult / 0 walls; GPU implementation via Fast Sweeping or Fast Marching, Godunov-upwind update per sweep, 5–10 sweeps converging on a 200×200 grid in microseconds on the mandated hardware tier. Whether eikonal is a V2 tunable (compile-/dispatch-time selection) or a separate primitive is **evidence-gated**: if the Option-B baseline shows gameplay-relevant suboptimality, upgrade; otherwise diffusion stays (§8).
>
> **Direction field extraction:** after the distance field stabilizes, one pass computes the normalized negative gradient per cell (`dir = normalize(vec2(w−e, n−s))`), stored as `vec2` per cell — 320 KB per 200×200 field, trivial.
>
> **Exit criteria (design contract, to be evidenced at V2 closure):** distance field converges to a correct gradient on representative grids; direction extraction yields a walkable gradient; propagation respects wall/closed-pipe/cut-cable barriers in synthetic obstacle scenarios; the electricity-through-cables and pawn-navigation demonstration mods exercise both use cases. The V2 equivalence suite and a CPU reference kernel are mandatory at landing (§6.4).
>
> **Hybrid V1↔V2 coupling (TBD):** how V1 diffusion picks up from a broken V2 wave node (water propagates in pipes via V2; on pipe break it diffuses ambient via V1). The coupling spec is deliberately deferred to a V-substrate amendment at the first integration point (the water demonstration) — held open in §8.

### 4.5 Gameplay configurations of V1/V2 (design allocation)

> **FENCED (target / planned — not current truth):** The configuration table — every row is a mod-owned configuration of a substrate primitive, never a new primitive:
>
> | Field | Sources | Sinks | Conductivity | Storage (gameplay-config) | Primitive |
> |---|---|---|---|---|---|
> | Mana | springs, ley lines | spell casts | uniform | magic accumulators | V1 |
> | Electricity | generators, solar | consumers (cliff rule) | wires (high D) | batteries | V1 |
> | Water | pumps, wells | drains, irrigation | pipes (high D) | tanks | V1 + V2 (wave in pipes; ambient diffusion on break — coupling TBD) |
> | Heat | furnaces, sun | cold tiles, refrigerators | air medium / insulation low | thermal-mass walls | V1 |
> | Sound | combat, machinery | decay-dominated | air, walls | — | V1 |
> | Scent | food, blood, entities | time decay | air, terrain | — | V1 |
> | Routed navigation | target tile (spike) | (gradient) | walkable terrain | — | V2 (distance + direction side products) |
>
> Modder-defined fields extend the same templates. Engine-vs-mod placement: the substrate provides field binding (shipped), the V1 template (shipped), the V2 template (pending), dispatch + fence + point queries (shipped); mods provide every field definition, parameterization, recompute policy, and lifecycle (flow fields as per-target ephemeral resources with LRU eviction and a capped pool — mod-managed, not substrate).

### 4.6 Flow-field navigation (design allocation)

> **FENCED (target / planned — not current truth):** Pathfinding is mathematically isomorphic to wave propagation — target spike ≙ generator, walkability ≙ conductivity, distance field ≙ power field, gradient read ≙ effectiveness read — so V2 adds navigation without new architectural surface. Cost model: per-target field computation `O(K·M)` once plus `O(N)` per-pawn point reads, versus per-pawn A* `O(N·M log M)`; cost decouples from pawn count. Pawn movement is a **three-mode hybrid** (mode selection is mod-level tuning): **Mode A** — autonomous baseline: persistent GPU direction fields per recurring destination type, all autonomous pawns read them (the hot loop, pawn-count-independent); **Mode B** — small player command (≤ ~10 pawns): CPU per-pawn A* via the existing `IPathfindingService`/`AStarPathfinding` (cheaper than spinning up a temporary dispatch; threshold N is gameplay tuning, §8); **Mode C** — mass event: one temporary V2 dispatch creates a destination field all affected pawns read, destroyed after resolution. Local avoidance stays a separate mod-level concern (steering on top of the field direction; pure managed CPU). Mode-C visibility latency is governed by the К-L17 composition framework (§2.6) uniformly — no special-case mechanism.

### 4.7 Domain B kernel sketch (deferred)

> **FENCED (target / planned — not current truth):** The preserved projectile-style Domain B pattern: one invocation per entity (`local_size_x = 64`), read-only entity input buffer + output buffer + obstacle buffer, `{dt, count}` push constants; integrate position, brute-force collision test, write result; dispatched once per tick with one-tick asynchronous readback. Threshold for adoption is experimental (CPU degradation point), and post-pivot integration cost is negligible relative to the original framing, so the threshold may shift downward. Disposition (V3+ primitive vs own substrate vs consumer-level) is decided at the reactivation amendment (§8).

### 4.8 Memory budget

Per 200×200 float field, from the shipped kernel layout (`native/DualFrontier.Core.Native/include/tile_field.h:18-23`): primary buffer 160 KB + ping-pong back buffer 160 KB + conductivity map 160 KB (floats) + storage flags **5 KB** (per-cell *bit*, byte-packed `(w·h+7)/8` — the predecessor's 40 KB assumed a byte per cell) ≈ **485 KB CPU-side per active field**. The V1 dispatch path additionally maintains GPU shadow buffers (input + output + conductivity ≈ 480 KB per dispatched field) for the lifetime of the attachment (§4.3). Ten simultaneous fields ≈ 5 MB CPU + 5 MB GPU — negligible against the hardware tier. A future 1000×1000 map scales to ≈ 12 MB per field CPU-side; still trivial.

---

## §5 Synchronization and visibility

### 5.1 К-L7 sync dispatch path (default; fence-block truth)

The default compute dispatch is **synchronous to the caller**: `V1DiffusionPipeline.ExecuteIteration` → `df_world_field_dispatch_compute` → native `dispatch_compute_field`, which submits to the async-compute queue and **blocks on the dispatch fence** — `vkResetFences` → `vkQueueSubmit(…, dispatch_fence)` → `vkWaitForFences(…, VK_TRUE, UINT64_MAX)` — before reading results back into CPU storage (`src/compute_dispatch.cpp:326-332`; sync model declared in `compute_dispatch.h:9-11`; the doc comment of `V1DiffusionPipeline.ExecuteIteration` says that it blocks until the compute fence signals). Consequence: a `FieldHandle<T>.ReadCell` issued after the call sees the dispatched result, unconditionally. This is К-L7 atomic-from-observer in its simplest form.

Cross-document note for consumers: any description of field dispatches as "non-blocking" is wrong for this path — the sync path *blocks by contract* (the corpus rework corrects the FIELDS-side wording; N-24). Non-blocking behavior is exactly what the opt-in К-L7.1 path (§5.2) provides, at the price of one-tick lag.

### 5.2 К-L7.1 slot-tail reads (opt-in)

For pipeline-managed fields (§2.5), sim-thread reads bind to the slot tail: `df_pipeline_get_slot(slot_offset = -1)` returns the sim_tick − 1 snapshot without any per-read fence query (predicted ~30–50% `ReadCell` latency reduction on managed paths — a prediction, not yet a measurement, since no production consumer exists). К-L7 atomic-from-observer holds *within* a slot; cross-slot reads see different snapshots; the one-tick lag is bounded and deterministic. Coexistence is a standing law: К-L7 sync remains the default for every existing consumer; К-L7.1 is per-field author opt-in (К-L9).

### 5.3 Graphics-side frame synchronization

The production frame loop (`LauncherRenderer`) keeps one frame in flight: one **shared `imageAvailable` semaphore**, **per-swapchain-image `renderFinished` semaphores** (`PerImageSemaphores`; a binary semaphore cannot be reused while still pending in present, and the set is resized when a recreation changes the image count), and a **frame fence** that the loop waits and resets every frame *before* any recreation. The fence is what allows the next frame to overwrite its sprite vertices and reuse the command buffer (К-L7 atomic-from-observer, simple form). The vertex ring guards only the step before it: a slot whose batch is recorded and not submitted is refused. A second frame in flight would need a fence per frame, waited before its slot is begun. Submission waits `imageAvailable` at the color-attachment-output stage and signals the per-image semaphore consumed by present.

### 5.4 Device-wide waitIdle census

`vkDeviceWaitIdle` is deliberately rare. Every **production** call site, exhaustively (the manual SmokeTest executable additionally device-idles between scenes): swapchain recreation (`LauncherRenderer.RecreateSwapchain`), renderer shutdown (`LauncherRenderer.Shutdown`) and runtime disposal (`Runtime.Dispose`). Recreation uses `WaitIdle`, which throws on any failure, so nothing is replaced under a busy device. The other two use `WaitIdleForTeardown`, which hands a failure to the log of the host (`RuntimeOptions.Log`; standard error without one) and lets the release go on: teardown has no old state to keep (ENGINE_LIFECYCLE_AND_TRANSACTIONS §1.1, corollary 2). Device loss throws from both. The tick path never device-idles — compute uses the per-dispatch fence (§5.1), graphics the per-frame fence (§5.3). The predecessor's phrasing "waitIdle … only used for save snapshots and shutdown" is corrected on both ends: **no save path exists to use it** (§7), and **recreation uses it** in addition to shutdown. On the normal exit path the two shutdown-path calls (renderer, runtime) run after the shutdown transaction has joined the simulation thread and destroyed the native world ([ENGINE_LIFECYCLE_AND_TRANSACTIONS.md](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) §2.6 (world shutdown)); the exception path has no ruled order (ledger F-98).

### 5.5 Why relaxed read visibility is acceptable (carried rationale)

For gameplay consumers on the sync path there is no in-flight window at all (§5.1). For future async/pipeline-managed consumers, a point read may see last-tick state — acceptable because field values are continuous and slow-changing; pawn systems read on per-tick cadence, so one-tick staleness is invisible; and the cliff-threshold rule (§4.3) is hysteresis-free, so brief inconsistencies don't cascade. Hard device-wide sync stays reserved for the §5.4 census sites.

### 5.6 Reading a frame back

`Runtime.FrameCapture` gives a picture of the window on request. It exists only when
`RuntimeOptions.EnableFrameCapture` is set; without it the frame makes the same Vulkan calls, the swapchain asks for
the same usage and no memory is taken.

The copy is recorded into the frame's own command buffer, between the end of the render pass and the end of the
buffer. After present the image is no longer the application's. The order is:

1. a barrier from `PRESENT_SRC_KHR` to `TRANSFER_SRC_OPTIMAL`, from ALL_COMMANDS, because the transition that ends the
   render pass is finished only at the bottom of the pipe;
2. `vkCmdCopyImageToBuffer`;
3. a barrier back to `PRESENT_SRC_KHR`; the semaphore that present waits on covers the rest;
4. a barrier from transfer writes to host reads, which the fence alone does not give.

The pixels are read on the render thread after the frame fence (section 5.3), so one frame in flight needs one buffer.
The capture owns its allocator, since the shared one frees nothing.
The buffer has the size of the swapchain and is replaced when that changes. One allocator block of 64 MiB bounds a picture at 16,777,216 pixels (`FrameCapture.MaxPixels`). A larger window is drawn and not copied.

A request stays open until a frame is drawn, presented and read. A frame skipped at acquire, one whose present was out of date, or one too large
for a picture leaves it to the next frame. A new request drops a picture that nobody has taken.

The result is a value: width, height, RGBA bytes, the number of the frame. BGRA images are reordered, sRGB bytes are
kept as stored, which is what the display shows, and the alpha is set to opaque, as the window is composited. A
swapchain format other than 8-bit RGBA or BGRA is refused at start. The caller encodes the file.

---

## §6 Hardware policy and failure modes

### 6.1 Exclusion, not fallback

Not all hardware supports Vulkan 1.3 compute reliably, and pure software environments (CI, headless agents) may lack GPU access entirely. The shipped policy resolves this by **exclusion, not fallback**:

- **К-L19 fail-fast (shipped).** `Runtime.Create` runs `HardwareCapabilityCheck.Verify` at startup and throws `HardwareCapabilityException` if the Vulkan 1.3 + compute-queue tier is absent (§0.1). The tier exclusion is an accepted architectural choice — KERNEL_ARCHITECTURE.md Part 0, К-L19 row.
- **CPU reference kernels (shipped — test-oracle role, nothing else).** The diffusion shader has managed CPU reference implementations, runnable without any GPU; this is how field logic is exercised on CI (§6.2).
- **Runtime CPU-fallback dispatch: design option, not wired.** No fallback dispatcher is on disk.

> **FENCED (target / planned — not current truth):** A config-selected per-tick CPU execution path for fields exists only as design. Reopening it (e.g., for a broader hardware audience) is a hardware-tier-*expansion* decision, not a bug fix — see [ROADMAP §Hardware tier expansion cascade](../ROADMAP.md). Nothing in the current substrate depends on its existence.

### 6.2 CPU reference kernels — the equivalence oracle

`IsotropicDiffusionKernel` and `AnisotropicDiffusionKernel` (`src/DualFrontier.Core.Interop/CpuKernels/`) are **the GPU equivalence oracle, not a performance target and not a fallback** — the framing is load-bearing and preserved verbatim from the code's own law: "this kernel exists as the GPU equivalence oracle, not as a performance target" (`IsotropicDiffusionKernel.cs:21-22`; same statement `AnisotropicDiffusionKernel.cs:27`). They serve three purposes and no others: (1) the V1 equivalence suites compare GPU output against them within tolerance on synthetic grids (`V1DiffusionEquivalenceTests`); (2) they exercise field logic in GPU-less environments; (3) they are the *designed* source of canonical field state for future save snapshots (§7.2 — that use is design, not implemented). They must not grow into a runtime dispatcher; that would be the §6.1 fenced decision by the back door.

### 6.3 Device-lost — fail-fast v1 (M9, EQ_A4)

**Device-lost is handled — fail-fast v1 (D1, EQ_A4).** `VK_ERROR_DEVICE_LOST` (defined `src/DualFrontier.Runtime/Native/Vulkan/VkEnums.cs:14`) is classified at the 5 render-stack wrapper sites — `DeviceLost.ThrowIfLost` throws `DeviceLostException` at submit / present / wait-fence / acquire / device-wait-idle (`src/DualFrontier.Runtime/Graphics/`). At the render-loop boundary `DeviceLossBoundary.RunGuarded` (wired in `Program.cs`) catches it, composes a structured diagnostic (failed call, frame index, swapchain state) and terminates deliberately via `Environment.FailFast` — crash cleanly rather than render garbage, consistent with the К-L19 startup posture. **No recovery in v1**: device re-creation is a separate future epic. The fault-taxonomy row and the decision are owned by [ENGINE_LIFECYCLE_AND_TRANSACTIONS.md](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) §4 (class 6) and §6 OQ-3 (**CLOSED by D1**); IAC §4/§7 carries the VkResult mapping. Device-free tests: `tests/DualFrontier.Runtime.Tests/Graphics/DeviceLostTests.cs`; real-GPU behavior via the Cascade-D run. §8 OQ-V1 CLOSED. (Converted from FENCED to current truth: code on disk at the amending HEAD.)

### 6.4 Verification law and live risks

Two binding checks carried from the predecessor's methodology adjustments — they are substrate law, not optional process:

1. **Validation-clean output is a pre-commit check owned by this document.** Development runs with `VK_LAYER_KHRONOS_validation` on (DEBUG default — §2.1); the smoke-test protocols capture output through `ValidationLog`, and `ErrorCount == 0` is the exit criterion (§1.5).
2. **Every new compute shader ships with a CPU reference implementation and an equivalence test** on representative inputs within tolerance, before commit. Realized for V1; binds V2 and every subsequent shader.

Risk register, pruned to what is still live: **Vulkan complexity bugs** (synchronization, layout transitions, compute fence sync) remain high-probability and are mitigated by the two checks above plus RenderDoc/Nsight debugging; **scope creep into engine-building** remains the standing cultural risk, answered by the features-only-on-demand rule (§0.2); **compute determinism across hardware** is a live, accepted property with its save-time mitigation deliberately deferred (§7.2). Resolved-moot risks (binding tedium, PNG decoder edge cases, font tooling) are historical record. Required tooling in use since V0: LunarG Vulkan SDK for development/debugging (not for shader builds — §1.4), RenderDoc, Visual Studio 2026 (18.0)+ for `[LibraryImport]` source generators.

---

## §7 Save boundary and determinism

### 7.1 GPU-side save protocol (slot metadata — shipped; consumer — stub)

The GPU-side save law, per the shipped slot machinery (`pipeline_slot.h`, Item-34 block):

- **Snapshot boundary: display-tick state, `CurrentSimTick − D`.** The display thread already observes a coherent world at that tick, so **no pipeline drain is required at save time** — in-flight dispatches for newer ticks are simply not part of the snapshot. This is deliberately cheaper than drain-and-quiesce.
- **Pause protocol: natural convergence.** The sim thread completes its current tick and issues no new dispatch; pipeline depth absorbs already-dispatched work; the К-L18 quiescence check (`df_pipeline_is_quiescent` — §2.5) verifies the drained state before mod operations.
- **Load/resume: orderly refill** from the saved tick; display unblocks once D slots repopulate.
- **What serializes:** slot *metadata only* — depth header + per-slot `sim_tick` and `state` (4 + D×16 bytes max); the runtime pointers (`world_snapshot_ptr`, `fields_snapshot_ptr`, `compute_fence_handle`) are **never persisted** and regenerate on load via re-dispatch. `df_pipeline_serialize_display_state` / `df_pipeline_deserialize_display_state` ship on the C ABI.

**Consumer truth.** No production save exists to invoke any of this: managed persistence integration is deferred and `SaveSystem` is a stub (`src/DualFrontier.Core.Interop/PipelineSlotInterop.cs:202` records it verbatim). The field payload itself (which buffers serialize, resize policy, identity law) is [FIELDS.md](./FIELDS.md)'s domain; the cross-system snapshot boundary — including reconciling this section's "no drain at save" with any drain-at-save reading of К-L16 — is specified by [PERSISTENCE_SNAPSHOT_CONTRACT.md](./PERSISTENCE_SNAPSHOT_CONTRACT.md) (AUTHORED draft) §1, which this document defers to for everything above the GPU boundary.

### 7.2 Determinism posture

GPU compute results may vary across hardware/driver combinations (floating-point ordering, parallel reduction, driver optimization). The shipped posture: **realtime simulation does not require bit-exact determinism** (single-player, no replays); **save/load must produce reproducible state on load**; network multiplayer (unscoped) would require strict determinism and is not promised by this substrate. Determinism *classes* as corpus vocabulary are [TIME_AND_CONSISTENCY_MODEL.md](./TIME_AND_CONSISTENCY_MODEL.md)'s to define; this document only pins the substrate facts above.

> **FENCED (target / planned — not current truth):** **Canonical-CPU-state save mitigation — designed, explicitly not implemented** (no field save path exists at all): at save time, pause GPU dispatch and run one CPU-oracle iteration (§6.2) to produce canonical field state; serialize that; on load, restore fields from canonical state and resume GPU dispatch. This makes saves hardware-independent while leaving the realtime path free. Integration is sequenced with the persistence milestone — [PERSISTENCE_SNAPSHOT_CONTRACT.md](./PERSISTENCE_SNAPSHOT_CONTRACT.md) (AUTHORED draft) carries the invariant; [ROADMAP](../ROADMAP.md) carries the schedule. For hobby-scale single-player, slight cross-session non-determinism remains acceptable in the interim.

---

## §8 Open questions

The «stop, escalate, lock» rule applies: when implementation meets a design question not answered here, the response is *stop, record it here, wait for the lock* — never improvisation in code. Opening any item requires a brief and an amendment to §0/§1. Pruned to still-open at 2026-07-15:

| # | Decision | Trigger to resolve |
|---|---|---|
| OQ-V1 | Device-lost policy (fail-fast v1 vs device re-creation) — §6.3 | **CLOSED by D1 (EQ_A4): fail-fast v1 ratified and Realized (§6.3); no recovery in v1** |
| OQ-V2 | Input into the Domain (forwarding, ownership, ordering, queue bounding) — §2.2. Routing to a screen and the pause of the focus are built (UI_1) | Input-bridge cascade authoring |
| OQ-V3 | Swapchain recreation transaction (adopt prepare-before-reclaim protocol) — §2.3 | **CLOSED by M6 (EQ_A4): §2.3 prepare-before-reclaim Realized** |
| OQ-V4 | Present-queue-family selection (surface-aware device selection; today: require graphics-family present, F06) — §0.1 | First hardware report of a split graphics/present topology, or proactive hardening brief |
| OQ-V5 | Fence-poll integration (`df_pipeline_check_fences` stub → real `vkGetFenceStatus` wiring) — §2.5 | First pipeline-managed consumer (Phase.Compute activation) |
| OQ-V6 | Mod compute-pipeline registration surface (contract members, per-mod tracking, unload wiring) — §3 | M-V demonstration cascade; MOD_OS §4.3 amendment |
| OQ-V7 | Eikonal upgrade: V2 tunable vs separate primitive — §4.4 | Evidence-gated at V2 close (Option-B suboptimality measurement) |
| OQ-V8 | Domain B (entity-keyed bulk compute) substrate disposition — §4.1/§4.7 | Projectile-reactivation amendment authoring |
| OQ-V9 | Hybrid V1↔V2 broken-node coupling — §4.4 | Water demonstration amendment authoring |
| OQ-V10 | Navigation mode threshold N (~10 placeholder) — §4.6 | Movement-mod authoring (gameplay tuning) |
| OQ-V11 | Font system and UI architecture — §2.9 | **CLOSED by UI_1:** one distance-field atlas, baked offline; a view is laid out on a change and kept otherwise |
| OQ-V12 | Vulkan dispatch mechanism (`LibraryImport` vs `vkGetInstanceProcAddr`) — §2.1 | Post-foundation, if profiling demands |
| OQ-V13 | Atlas metadata format (code vs JSON/TOML) — §2.7 | When the atlas outgrows the procedural generator |
| OQ-V14 | Cross-platform support — §0.2 L7. **Narrowed 2026-08-26 (LINUX_PRESENT_1):** the SDL2-vs-manual question is answered for Linux — manual XCB shipped, over XWayland on a Wayland session. What remains open is a Wayland-NATIVE backend (ledgered) and macOS/Cocoa | Wayland-native and macOS each need their own milestone |
| OQ-V15 | Editor scope | Post-rendering-completeness evaluation |

---

## Cross-references

| Document | Relation | Note |
|---|---|---|
| [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) | defers-to | Part 0 invariant canon consumed here: К-L7/К-L7.1 (sync/slot-tail), К-L9 (vanilla = mods), К-L16 (pipeline depth), К-L17 (display composition), К-L18 (quiescence), К-L19 (hardware tier); kernel C ABI error conventions |
| [FIELDS.md](./FIELDS.md) | defers-to | Field storage layout, span lease + mutation rejection, string field-id law, field save payload; this doc owns only the GPU binding/dispatch of fields |
| [THREADING.md](./THREADING.md) | defers-to | Thread census and scheduler execution truth; §2.4 here adds only the merged window+render thread |
| [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) | defers-to | Mod lifecycle and unload chain (Step 3.6 consumes §3.3), capability grammar, `IModApi` v3 law |
| [SCHEDULER_ARCHITECTURE.md](./SCHEDULER_ARCHITECTURE.md) | cites | Phase.Compute's position in the native tick lifecycle (scheduler-side view of §2.5) |
| [ARCHITECTURE.md](./ARCHITECTURE.md) | cites | Layer map and project census; §1.3 Rule 1/2 mirror its dependency law |
| [EVENT_BUS.md](./EVENT_BUS.md) | cites | Fast-tier consumption by the fenced CombatFeedbackLayer (§2.6) |
| [PERFORMANCE.md](./PERFORMANCE.md) | cites | Sprite/tile and field-compute budgets |
| [ROADMAP](../ROADMAP.md) | defers-to (forward state) | Single authority for V2, M-V demonstrations, text/UI, input bridge, hardware-tier expansion, sequencing |
| [ENGINE_LIFECYCLE_AND_TRANSACTIONS.md](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) | cites | Swapchain recreation transaction (§2.5 there ↔ §2.3 here); fault taxonomy incl. device-lost (§4/OQ-3 there ↔ §6.3 here); shutdown transaction (§2.6 there ↔ §5.4 note) |
| [PERSISTENCE_SNAPSHOT_CONTRACT.md](./PERSISTENCE_SNAPSHOT_CONTRACT.md) (AUTHORED draft) | cites | Cross-system snapshot boundary above the GPU line (§7) |
| [CONCURRENCY_AND_MEMORY_MODEL.md](./CONCURRENCY_AND_MEMORY_MODEL.md) | cites | Owner-thread rows for GPU/presentation objects; pipeline-slot operation matrix |
| [TIME_AND_CONSISTENCY_MODEL.md](./TIME_AND_CONSISTENCY_MODEL.md) | cites | Determinism-class vocabulary consumed by §7.2; visibility-table home for the §5 rules |
| [RESOURCE_OWNERSHIP_AND_LIFETIME.md](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) | cites | Vulkan handle ownership/dispose-order rows (§2.1 teardown, §3.3 mod handles) |
| [EXECUTION_AUTHORITY_MATRIX.md](./EXECUTION_AUTHORITY_MATRIX.md) | cites | gpu-domain ownership row; cutover-gate discipline referenced for pipeline-managed activation (§2.5) |
| [FRAMEWORK.md](../governance/FRAMEWORK.md) | governance | Ratification path (§7), authority predicate (§14.7) |

Historical inputs (superseded; not linked per rework law): the predecessor `VULKAN_SUBSTRATE.md` v1.2.0 and, through it, `RUNTIME_ARCHITECTURE.md` v1.0 + `GPU_COMPUTE.md` v2.0 and the retired dual-backend-era specs. Q-G-1/Q-G-2 ratification provenance lives in the register and the historical corpus.

## Amendment protocol

Amendments follow the «stop, escalate, lock» discipline: open an §8 row (or cite an existing one), author a brief, obtain the lock, then amend the affected §§ in one commit with rationale. FENCED blocks convert to current-truth sections only with code on disk at the amending HEAD and re-verified `file:line` anchors. Version and lifecycle are owned by the document register; this file carries no self-pinned version claims.

## Change history

| Date | Change |
|---|---|
| 2026-12-24 | UI_2B1 (v1.3.0 -> v1.4.0 MINOR): §2.10, §1.2 to §1.5: a planet behind the sprites. §2.9: a frame without a view lets go of the last one. |
| 2026-12-22 | REV_5A (CORPUS_REVISION_1) (v1.0.6 → v1.0.7 PATCH): §3.2 `IModApi.Fields` is not wired in production; the §3.2 mod census and the title say what is on disk; §3.3 pointer to the lifetime document. |
| 2026-12-22 | REV_5B (CORPUS_REVISION_1) (v1.0.7 → v1.0.8 PATCH): §4.3 the kernel copies the diffusion result back into the primary buffer, so no `SwapBuffers` belongs between iterations. §0.2 row L3 counts 31 XCB declarations. §6.1 gives CPU reference kernels to the diffusion shader only. |
| 2026-12-22 | REV_6 (CORPUS_REVISION_1) (v1.0.8 -> v1.0.9 PATCH): the notes on forward work point at the ROADMAP sections that hold it after the rewrite, V substrate and UI_1. Pointer correction only. |
| 2026-12-22 | LEDGER_1 (v1.0.9 -> v1.1.0 MINOR): §2.1 describes the sprite batch: one per frame, up to 65,536 sprites and 64 textures, a ring slot guarded until its batch is submitted. §2.3: a recreation rebuilds framebuffers and per-image semaphores, and a failed wait stops it. §5.3 and §5.4 name the one frame in flight, its fence, and the two idle waits. Line numbers into source files that moved are gone; files and members are named. |
| 2026-12-23 | UI_1 (v1.2.2 -> v1.3.0 MINOR): §5.4: the runtime speaks through the log that its host gives it. §0.2 L3, §1.2, §1.3, §1.5, §1.6, §2.2, §2.4 and OQ-V2: a key is named by its place, input goes to the open screen, and the loss of the focus pauses the simulation. §0.2 L6, §1.2 to §1.6, §2.1, §2.9 and OQ-V11: views over the sprites, text from one distance-field atlas, and shaders that every system with the compiler builds, with the hashes of their sources. §2.9: characters that a face lacks. §1.2, §1.4 and §2.2: the files of the Launcher, the atlas the start needs, and where the input bridge stands in the plan. |
| 2026-12-23 | GRAPH_A (v1.2.1 -> v1.2.2 PATCH): the anchor of `FieldRegistry.Register` names the member. |
| 2026-12-23 | DIST_1 (v1.2.0 -> v1.2.1 PATCH): section 0.1, the two startup gates read the loader and the device and refuse with a sentence, and hardware of the tier is chosen first; section 1.4, what the mods targets do; the asset root is found from the manifest upwards. |
| 2026-12-23 | DEVBRIDGE_1 (v1.1.0 -> v1.2.0 MINOR): section 5.6, reading a frame back; section 2.3 names the usage of the swapchain images; sections 0.2, 1.2, 1.5 and 2.1 list the capture and the PNG encoder. section 5.6 names the bound of a picture. |
| 2026-07-18 | EQ_A4_RENDER_TAIL Cascade D (v1.0.3 → v1.0.4 PATCH): §2.3 swapchain recreation unfenced to current truth — prepare-before-reclaim Realized (M6: VulkanSwapchain.Recreate + Runtime.RecreateFramebuffersForSwapchain + PrepareBeforeReclaim); §6.3 device-lost unfenced — fail-fast v1 Realized (M9: DeviceLost.ThrowIfLost → DeviceLossBoundary → Environment.FailFast, no recovery); §8 OQ-V1 + OQ-V3 CLOSED; owned by ELT §2.5 / §4 class 6 / OQ-3 and IAC §4/§7. |
| 2026-07-17 | HALT-1-ratified review corrections (CORPUS_CLOSURE_INVERSION_B, D1 R3-1..R3-8; register 0.1.0 → 0.1.1): slot-header anchor `:47-70`→`:45-64`; targets anchor split (`:23-26` copy + `:36-45` rewrite); compute-surface range →`:551-577`; §2.5 test-count claim re-anchored to current disk truth (7 dedicated interop tests; 35/14 = К10.3 v2 closure record); §5.4 waitIdle census scoped to production call sites; OQ-V6 pointer §4.6→§4.3 (successor map); cinzel wording → never-committed/git-ignored truth; §2.6 layer tokens corrected to registry-emitted observables (not manifest-declarable, MOD_OS §3.2). |
| 2026-07-15 | Authored as successor of DOC-A-VULKAN_SUBSTRATE (v1.2.0) per the corpus rework: current-truth/target separation via FENCED blocks; §3.4 field-id sketch corrected to the shipped string-id ABI; device-lost, input-discard, swapchain-protocol, queue-topology, waitIdle-census, unload-placeholder, and memory-budget truths pinned to HEAD `35364c2`; closure-evidence tables and migration narrative retired to the historical predecessor. |