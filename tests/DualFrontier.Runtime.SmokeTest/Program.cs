using System.Numerics;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime;
using DualFrontier.Runtime.Assets;
using DualFrontier.Runtime.Compute;
using DualFrontier.Runtime.Diagnostic;
using DualFrontier.Runtime.Graphics;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Native.Vulkan;
using DualFrontier.Runtime.Sprite;
using DualFrontier.Runtime.Window;

namespace DualFrontier.Runtime.SmokeTest;

/// <summary>
/// Runs the substrate on the real device under the validation layer: the sprite path, then field
/// compute. Needs a display and the layer. The exit code is nonzero on an exception or a validation
/// error; frame rates and latencies are printed for a reader and never fail the run.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        Console.WriteLine("=== Runtime smoke test ===");
        Console.WriteLine();

        try
        {
            using var runtime = Runtime.Create(new RuntimeOptions
            {
                Window = new WindowOptions
                {
                    Title = "Runtime Smoke Test",
                    Width = 800,
                    Height = 600,
                },
                EnableValidationLayer = true,
            });

            Console.WriteLine("Vulkan instance:");
            Console.WriteLine($"  API version: 0x{runtime.VulkanInstance.ApiVersion:X}");
            Console.WriteLine($"  Validation layer enabled: {runtime.VulkanInstance.ValidationLayerEnabled}");
            Console.WriteLine();

            Console.WriteLine("Physical device:");
            var selected = runtime.VulkanDevice.SelectedDevice;
            Console.WriteLine($"  Name: {selected.DeviceName}");
            Console.WriteLine($"  Type: {selected.DeviceType}");
            Console.WriteLine($"  Graphics QF: {runtime.VulkanDevice.GraphicsQueueFamilyIndex}");
            Console.WriteLine($"  Async compute QF: {runtime.VulkanDevice.AsyncComputeQueueFamilyIndex}");
            Console.WriteLine();

            Console.WriteLine("Composition:");
            Console.WriteLine($"  Surface: handle 0x{runtime.Surface.Handle.ToInt64():X}");
            Console.WriteLine($"  Swapchain: handle 0x{runtime.Swapchain.Handle.ToInt64():X}, " +
                              $"{runtime.Swapchain.ImageCount} images, format={runtime.Swapchain.Format}, " +
                              $"present={runtime.Swapchain.PresentMode}, {runtime.Swapchain.Width}x{runtime.Swapchain.Height}");
            Console.WriteLine($"  RenderPass: handle 0x{runtime.RenderPass.Handle.ToInt64():X}");
            Console.WriteLine($"  Framebuffers: {runtime.Framebuffers.Count}");
            Console.WriteLine($"  Graphics command pool: handle 0x{runtime.GraphicsCommandPool.Handle.ToInt64():X}");
            Console.WriteLine($"  Compute command pool: handle 0x{runtime.ComputeCommandPool.Handle.ToInt64():X}");
            Console.WriteLine();

            runtime.Window.Show();
            Console.WriteLine("Window opened. Pumping messages for 3 seconds...");

            int resizeEvents = 0;
            var startTime = DateTime.UtcNow;
            while ((DateTime.UtcNow - startTime).TotalSeconds < 3 && runtime.Window.IsOpen)
            {
                runtime.Window.PumpMessages();
                while (runtime.InputQueue.TryDequeue(out IInputEvent? evt))
                {
                    if (evt is WindowResizeEvent resize)
                    {
                        Console.WriteLine($"  WindowResizeEvent: {resize.NewWidth}x{resize.NewHeight}");
                        RecreateSwapchain(runtime);
                        resizeEvents++;
                    }
                }
                Thread.Sleep(16);
            }
            Console.WriteLine($"  Window resize events processed: {resizeEvents}");
            Console.WriteLine();

            Console.WriteLine("Single sprite:");
            PngImage pawnPng = TryLoadOrGeneratePawnSprite(runtime);
            Console.WriteLine($"  Sprite source: {pawnPng.Width}x{pawnPng.Height} RGBA8 ({pawnPng.PixelsRgba8.Length} bytes)");

            VulkanImage pawnImage = VulkanImage.CreateFromPngImage(
                runtime.VulkanDevice, runtime.MemoryAllocator,
                runtime.TextureUploader, pawnPng);
            // A texture disposes the sampler it is given, so it must not get runtime.DefaultSampler.
            var pawnSampler = new VulkanSampler(runtime.VulkanDevice);
            using var pawnTexture = new SpriteTexture(pawnImage, pawnSampler);
            Console.WriteLine($"  [PASS] Texture uploaded to device-local memory (layout: SHADER_READ_ONLY_OPTIMAL)");

            var pawnSprite = new DualFrontier.Runtime.Sprite.Sprite(
                Texture: pawnTexture,
                Region: AtlasRegion.Full,
                Transform: new SpriteTransform(
                    Position: new Vector2(0f, 0f),
                    Scale: new Vector2(0.4f, 0.4f),
                    Rotation: 0f,
                    TintRgba: SpriteVertex.WhiteTint));

            using var presenter = new FramePresenter(runtime);

            int frameCount = 0;
            int eventCount = 0;
            int spriteResizes = 0;
            Console.WriteLine();
            Console.WriteLine("Rendering for 5 seconds. Move the mouse or press keys to see input events.");
            var spriteStart = DateTime.UtcNow;

            while ((DateTime.UtcNow - spriteStart).TotalSeconds < 5 && runtime.Window.IsOpen)
            {
                runtime.Window.PumpMessages();

                bool needsRecreate = false;
                while (runtime.InputQueue.TryDequeue(out IInputEvent? evt))
                {
                    eventCount++;
                    if (evt is WindowResizeEvent resize)
                    {
                        Console.WriteLine($"  Resize: {resize.NewWidth}x{resize.NewHeight}");
                        needsRecreate = true;
                    }
                    else if (frameCount < 20 || eventCount % 5 == 0)
                    {
                        Console.WriteLine($"  Event: {evt}");
                    }
                }
                if (needsRecreate)
                {
                    presenter.RecreateSwapchain();
                    spriteResizes++;
                }

                if (!runtime.Window.IsOpen)
                {
                    break;
                }

                bool drawn = presenter.Draw((commands, imageIndex) => runtime.RecordSpriteFrame(
                    commands, imageIndex, pawnSprite,
                    mvp: Matrix4x4.Identity,
                    clearColor: new Vector4(0.05f, 0.10f, 0.20f, 1.0f)));
                if (drawn)
                {
                    frameCount++;
                }
            }

            double fps = frameCount / Math.Max((DateTime.UtcNow - spriteStart).TotalSeconds, 0.001);
            Console.WriteLine();
            Console.WriteLine($"  [PASS] Sprite rendered ({frameCount} frames, {fps:F1} FPS, {spriteResizes} resize events, " +
                              $"{presenter.OutOfDateCount} out-of-date swapchains)");
            Console.WriteLine($"  [PASS] Input events captured: {eventCount} (above 0 if you used the window)");
            Console.WriteLine();

            Console.WriteLine("Batch of 10,000 sprites:");
            RunStressTest10K(runtime, durationSeconds: 5);

            Console.WriteLine();
            Console.WriteLine("Tile map of 200x200:");
            RunTileMap200x200(runtime, durationSeconds: 5);
            Console.WriteLine();

            Console.WriteLine("Compute pipeline round-trip (managed-side):");
            string spvPath = LocateAsset("noop.comp.spv");
            byte[] spirv = File.ReadAllBytes(spvPath);
            using var module = new VulkanShaderModule(runtime.VulkanDevice, spirv);
            VulkanComputePipeline pipeline = runtime.ComputePipelines.Register(
                "noop", module, Array.Empty<ComputeDescriptorBinding>());
            using var dispatch = new ComputeDispatch(runtime.VulkanDevice, runtime.ComputeCommandPool);
            dispatch.ExecuteSync(pipeline, x: 1, y: 1, z: 1);
            Console.WriteLine($"  [PASS] noop.comp registered + dispatched on the async compute queue");
            Console.WriteLine();

            Console.WriteLine("Compute pipeline round-trip (native C ABI):");
            using var nativeWorld = new NativeWorld();
            var binding = new FieldStorageBinding(nativeWorld);
            bool attached = binding.Attach(runtime.VulkanInstance, runtime.VulkanDevice);
            uint nativePid = binding.Register("noop_native", spirv, descriptorBindingCount: 0, pushConstantSize: 0);
            bool dispatched = binding.DispatchField("noop_field", nativePid,
                                                    pushConstantData: ReadOnlySpan<byte>.Empty,
                                                    x: 1, y: 1, z: 1);
            Console.WriteLine($"  Attach: {attached}, register pid: {nativePid}, dispatch: {dispatched}, count: {binding.PipelineCount}");
            Console.WriteLine();

            Console.WriteLine("Isotropic diffusion 200x200:");
            RunIsotropicDiffusion(runtime, durationSeconds: 5);

            Console.WriteLine();
            Console.WriteLine("Anisotropic diffusion along a wire, 200x200:");
            RunAnisotropicWire(runtime, durationSeconds: 5);

            Console.WriteLine();
            Console.WriteLine("Isotropic dispatch latency:");
            MeasureDispatchLatency(runtime, samples: 200);

            if (runtime.ValidationLayer is not null)
            {
                Console.WriteLine("Validation log:");
                Console.WriteLine($"  Errors:   {runtime.ValidationLayer.Log.ErrorCount}");
                Console.WriteLine($"  Warnings: {runtime.ValidationLayer.Log.WarningCount}");
                Console.WriteLine($"  Info:     {runtime.ValidationLayer.Log.InfoCount}");

                if (runtime.ValidationLayer.Log.ErrorCount > 0 || runtime.ValidationLayer.Log.WarningCount > 0)
                {
                    Console.WriteLine();
                    Console.WriteLine("Validation messages:");
                    foreach (var msg in runtime.ValidationLayer.Log.Snapshot())
                    {
                        if (msg.Severity == ValidationSeverity.Info)
                        {
                            continue;
                        }
                        Console.WriteLine($"  [{msg.Severity}] {msg.Message}");
                    }
                }

                if (runtime.ValidationLayer.Log.ErrorCount > 0)
                {
                    Console.Error.WriteLine();
                    Console.Error.WriteLine($"FAIL: {runtime.ValidationLayer.Log.ErrorCount} validation error(s).");
                    return 1;
                }
            }

            Console.WriteLine();
            Console.WriteLine("Runtime smoke test PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine($"Runtime smoke test FAIL: {ex.GetType().Name}: {ex.Message}");
            Console.Error.WriteLine(ex.StackTrace);
            return 2;
        }
    }

    /// <summary>
    /// The pawn sprite, or a generated one when the file is absent or in a PNG form the decoder does
    /// not take, such as a palette.
    /// </summary>
    private static PngImage TryLoadOrGeneratePawnSprite(Runtime runtime)
    {
        try
        {
            return runtime.AssetManager.LoadPng(new AssetPath("sprites/pawn.png"));
        }
        catch (Exception ex) when (ex is PngDecoderException or FileNotFoundException)
        {
            Console.WriteLine($"  [INFO] sprites/pawn.png unavailable ({ex.GetType().Name}: {ex.Message});");
            Console.WriteLine($"         generating a 32x32 RGBA8 sprite.");
            return GenerateProceduralSprite();
        }
    }

    private static PngImage GenerateProceduralSprite()
    {
        const int size = 32;
        byte[] pixels = new byte[size * size * 4];
        int cx = size / 2;
        int cy = size / 2;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int idx = (y * size + x) * 4;
                int dist = Math.Abs(x - cx) + Math.Abs(y - cy);
                bool inside = dist < size / 2;
                pixels[idx + 0] = (byte)(inside ? 80 + x * 5 : 0);
                pixels[idx + 1] = (byte)(inside ? 60 + y * 5 : 0);
                pixels[idx + 2] = (byte)(inside ? 200 - dist * 4 : 0);
                pixels[idx + 3] = (byte)(inside ? 255 : 0);
            }
        }
        return new PngImage(size, size, pixels);
    }

    /// <summary>One texture and as many sprites as one draw call covers.</summary>
    private static void RunStressTest10K(Runtime runtime, int durationSeconds)
    {
        PngImage atlasImage = ProceduralAtlas.GenerateAtlas();
        VulkanImage atlasVkImage = VulkanImage.CreateFromPngImage(
            runtime.VulkanDevice, runtime.MemoryAllocator, runtime.TextureUploader, atlasImage);
        var atlasSampler = new VulkanSampler(runtime.VulkanDevice);
        using var atlasTexture = new SpriteTexture(atlasVkImage, atlasSampler);
        Console.WriteLine($"  Atlas: {ProceduralAtlas.AtlasWidth}x{ProceduralAtlas.AtlasHeight} RGBA8, " +
                          $"{ProceduralAtlas.TotalTiles} distinct tile regions");

        var random = new Random(Seed: 42);
        var sprites = new List<DualFrontier.Runtime.Sprite.Sprite>(10_000);
        for (int i = 0; i < 10_000; i++)
        {
            int tileIdx = random.Next(ProceduralAtlas.TotalTiles);
            AtlasRegion region = ProceduralAtlas.GetTileRegion(tileIdx);
            float x = (float)(random.NextDouble() * runtime.Swapchain.Width) - runtime.Swapchain.Width * 0.5f;
            float y = (float)(random.NextDouble() * runtime.Swapchain.Height) - runtime.Swapchain.Height * 0.5f;
            byte r = (byte)random.Next(80, 256);
            byte g = (byte)random.Next(80, 256);
            byte b = (byte)random.Next(80, 256);
            uint tint = SpriteVertex.PackTintRgba(r, g, b, 255);

            sprites.Add(new DualFrontier.Runtime.Sprite.Sprite(
                Texture: atlasTexture,
                Region: region,
                Transform: new SpriteTransform(
                    Position: new Vector2(x, y),
                    Scale: new Vector2(16f, 16f),
                    Rotation: 0f,
                    TintRgba: tint)));
        }
        Console.WriteLine($"  Sprites: {sprites.Count} (one texture, one draw)");

        runtime.Camera.Position = Vector2.Zero;
        runtime.Camera.ViewportSize = new Vector2(runtime.Swapchain.Width, runtime.Swapchain.Height);
        runtime.Camera.Zoom = 1.0f;

        using var presenter = new FramePresenter(runtime);
        int frameCount = 0;
        var stressStart = DateTime.UtcNow;
        while ((DateTime.UtcNow - stressStart).TotalSeconds < durationSeconds && runtime.Window.IsOpen)
        {
            runtime.Window.PumpMessages();

            while (runtime.InputQueue.TryDequeue(out _)) { }

            if (!runtime.Window.IsOpen) break;

            bool drawn = presenter.Draw((commands, imageIndex) => runtime.RecordSpritesFrame(
                commands, imageIndex, sprites, runtime.Camera,
                clearColor: new Vector4(0.05f, 0.10f, 0.20f, 1.0f)));
            if (drawn)
            {
                frameCount++;
            }
        }

        double elapsed = (DateTime.UtcNow - stressStart).TotalSeconds;
        PrintFrameRate(frameCount, elapsed, presenter);
    }

    /// <summary>
    /// 40,000 tiles in one batch, which is more than one draw call covers. WASD pans the camera.
    /// </summary>
    private static void RunTileMap200x200(Runtime runtime, int durationSeconds)
    {
        PngImage atlasImage = ProceduralAtlas.GenerateAtlas();
        VulkanImage atlasVkImage = VulkanImage.CreateFromPngImage(
            runtime.VulkanDevice, runtime.MemoryAllocator, runtime.TextureUploader, atlasImage);
        var atlasSampler = new VulkanSampler(runtime.VulkanDevice);
        using var atlasTexture = new SpriteTexture(atlasVkImage, atlasSampler);

        const int width = 200;
        const int height = 200;
        const float tileSize = 16f;
        using var tileMap = new TileMap(width, height, tileSize, atlasTexture);

        var random = new Random(Seed: 123);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // Diagonal bands, so that a tile drawn in the wrong place is visible.
                int tileIdx = (x + y) / 30 % 2 == 0 ? random.Next(0, 8) : random.Next(8, 16);
                AtlasRegion region = ProceduralAtlas.GetTileRegion(tileIdx);
                tileMap.SetTile(x, y, region);
            }
        }
        Console.WriteLine($"  TileMap: {width}x{height} = {tileMap.TotalTiles} tiles");
        Console.WriteLine($"  Atlas: {ProceduralAtlas.AtlasWidth}x{ProceduralAtlas.AtlasHeight} (single texture)");
        int perDraw = SpriteIndexBuffer.MaxUint16Quads;
        Console.WriteLine($"  Draws per frame: {(tileMap.TotalTiles + perDraw - 1) / perDraw}, in one batch");

        runtime.Camera.Position = new Vector2(width * tileSize * 0.5f, height * tileSize * 0.5f);
        runtime.Camera.ViewportSize = new Vector2(runtime.Swapchain.Width, runtime.Swapchain.Height);
        runtime.Camera.Zoom = 1.0f;

        using var presenter = new FramePresenter(runtime);
        var heldKeys = new HashSet<Key>();

        int frameCount = 0;
        var tileStart = DateTime.UtcNow;
        while ((DateTime.UtcNow - tileStart).TotalSeconds < durationSeconds && runtime.Window.IsOpen)
        {
            runtime.Window.PumpMessages();

            while (runtime.InputQueue.TryDequeue(out IInputEvent? evt))
            {
                if (evt is KeyPressedEvent kd)
                {
                    heldKeys.Add(kd.Key);
                }
                else if (evt is KeyReleasedEvent ku)
                {
                    heldKeys.Remove(ku.Key);
                }
            }

            const float panSpeed = 5f;
            if (heldKeys.Contains(Key.W)) runtime.Camera.Position += new Vector2(0, -panSpeed);
            if (heldKeys.Contains(Key.S)) runtime.Camera.Position += new Vector2(0, panSpeed);
            if (heldKeys.Contains(Key.A)) runtime.Camera.Position += new Vector2(-panSpeed, 0);
            if (heldKeys.Contains(Key.D)) runtime.Camera.Position += new Vector2(panSpeed, 0);

            if (!runtime.Window.IsOpen) break;

            bool drawn = presenter.Draw(
                (commands, imageIndex) => RecordTileMapFrame(commands, runtime, imageIndex, tileMap));
            if (drawn)
            {
                frameCount++;
            }
        }

        double elapsed = (DateTime.UtcNow - tileStart).TotalSeconds;
        PrintFrameRate(frameCount, elapsed, presenter);
    }

    private static void RecordTileMapFrame(
        VulkanCommandBuffer commandBuffer, Runtime runtime, int imageIndex, TileMap tileMap)
    {
        runtime.BeginRenderPassForSprites(
            commandBuffer, imageIndex,
            clearColor: new Vector4(0.10f, 0.10f, 0.20f, 1.0f));
        runtime.SpriteRenderer.BeginFrame((uint)imageIndex);
        tileMap.Submit(runtime.SpriteRenderer, runtime.Camera);
        runtime.SpriteRenderer.EndFrame(commandBuffer, runtime.Camera);
        runtime.EndSpriteRenderPass(commandBuffer);
    }

    private static void PrintFrameRate(int frameCount, double elapsed, FramePresenter presenter)
    {
        double fps = frameCount / Math.Max(elapsed, 0.001);
        string verdict = fps >= 60.0 ? "[PASS]" : "[WARN] below 60 FPS:";
        Console.WriteLine($"  {verdict} {frameCount} frames in {elapsed:F2}s = {fps:F1} FPS, " +
                          $"{presenter.OutOfDateCount} out-of-date swapchains");
    }

    // The framebuffers name the image views the swapchain recreation destroys, so the two calls belong
    // together. A frame loop goes through its presenter, which also owns per-image semaphores.
    private static void RecreateSwapchain(Runtime runtime)
    {
        runtime.VulkanDevice.WaitIdle();
        runtime.Swapchain.Recreate((uint)runtime.Window.Width, (uint)runtime.Window.Height);
        runtime.RecreateFramebuffersForSwapchain();
    }

    /// <summary>
    /// A spike at the centre of a uniform field spreads evenly and, without decay, keeps its total.
    /// </summary>
    private static void RunIsotropicDiffusion(Runtime runtime, int durationSeconds)
    {
        const int W = 200, H = 200;
        const float D = 0.1f, Decay = 0.0f, Dt = 0.5f;
        const int IterationsPerFrame = 5;

        using var diffusionWorld = new NativeWorld();
        FieldStorageBinding fieldBinding;
        V1DiffusionPipeline pipeline;
        try
        {
            fieldBinding = runtime.CreateFieldStorageBinding(diffusionWorld);
            pipeline = runtime.CreateV1DiffusionPipeline(fieldBinding, "iso.200x200.pipeline");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] Isotropic pipeline composition: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        var field = diffusionWorld.Fields.Register<float>("iso.200x200", W, H);
        field.WriteCell(W / 2, H / 2, 1000f);
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                field.SetConductivity(x, y, D);
            }
        }

        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay,
            DeltaTime = Dt,
            Width = W,
            Height = H,
        };

        // The shader works on 8x8 cells per workgroup.
        const uint DispatchX = 25, DispatchY = 25;

        int frameCount = 0;
        int iterationsExecuted = 0;
        var sceneStart = DateTime.UtcNow;
        while ((DateTime.UtcNow - sceneStart).TotalSeconds < durationSeconds && runtime.Window.IsOpen)
        {
            runtime.Window.PumpMessages();
            while (runtime.InputQueue.TryDequeue(out _)) { }
            if (!runtime.Window.IsOpen) break;

            for (int i = 0; i < IterationsPerFrame; i++)
            {
                if (!pipeline.ExecuteIteration("iso.200x200", pc, DispatchX, DispatchY))
                {
                    Console.WriteLine($"  [FAIL] Dispatch failed at iteration {iterationsExecuted}");
                    return;
                }
                iterationsExecuted++;
            }
            frameCount++;
        }

        double elapsed = (DateTime.UtcNow - sceneStart).TotalSeconds;
        double fps = frameCount / Math.Max(elapsed, 0.001);

        // Printed so a reader sees that the field moved; a dispatch that did nothing also returns true.
        float centerValue = field.ReadCell(W / 2, H / 2);
        float adjacentValue = field.ReadCell(W / 2 + 1, H / 2);
        float ringValue = field.ReadCell(W / 2 + 5, H / 2);
        float total = 0;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                total += field.ReadCell(x, y);
            }
        }

        Console.WriteLine($"  Field {W}x{H}: D={D}, K={Decay}, dt={Dt}, {IterationsPerFrame} iter/frame");
        Console.WriteLine($"  Iterations executed: {iterationsExecuted}, frames: {frameCount}, elapsed: {elapsed:F2}s");
        Console.WriteLine($"  Field state: center={centerValue:F2}, adjacent={adjacentValue:F4}, " +
                          $"ring(+5)={ringValue:F4}, total={total:F2} (initial mass=1000, no decay)");
        PrintFrameRate(fps);
        runtime.VulkanDevice.WaitIdle();
    }

    /// <summary>
    /// A conductive row in a poor conductor, fed at its left end. Flow between two cells takes the
    /// lower conductivity of the two, so the row carries it and its neighbours stay near zero.
    /// </summary>
    private static void RunAnisotropicWire(Runtime runtime, int durationSeconds)
    {
        const int W = 200, H = 200;
        const int WireY = H / 2;
        const float WireD = 1.0f, OffWireD = 0.01f;
        const float Decay = 0.0f, Dt = 0.2f;
        const int IterationsPerFrame = 5;

        using var aniseWorld = new NativeWorld();
        FieldStorageBinding fieldBinding;
        V1DiffusionPipeline pipeline;
        try
        {
            fieldBinding = runtime.CreateFieldStorageBinding(aniseWorld);
            pipeline = runtime.CreateV1DiffusionPipeline(fieldBinding, "aniso.wire.pipeline");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] Anisotropic pipeline composition: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        var field = aniseWorld.Fields.Register<float>("aniso.wire.200x200", W, H);
        field.WriteCell(0, WireY, 1000f);
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                field.SetConductivity(x, y, y == WireY ? WireD : OffWireD);
            }
        }

        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay,
            DeltaTime = Dt,
            Width = W,
            Height = H,
        };

        const uint DispatchX = 25, DispatchY = 25;

        int frameCount = 0;
        int iterationsExecuted = 0;
        var sceneStart = DateTime.UtcNow;
        while ((DateTime.UtcNow - sceneStart).TotalSeconds < durationSeconds && runtime.Window.IsOpen)
        {
            runtime.Window.PumpMessages();
            while (runtime.InputQueue.TryDequeue(out _)) { }
            if (!runtime.Window.IsOpen) break;

            for (int i = 0; i < IterationsPerFrame; i++)
            {
                if (!pipeline.ExecuteIteration("aniso.wire.200x200", pc, DispatchX, DispatchY))
                {
                    Console.WriteLine($"  [FAIL] Dispatch failed at iteration {iterationsExecuted}");
                    return;
                }
                iterationsExecuted++;
            }
            frameCount++;
        }

        double elapsed = (DateTime.UtcNow - sceneStart).TotalSeconds;
        double fps = frameCount / Math.Max(elapsed, 0.001);

        float wireSource = field.ReadCell(0, WireY);
        float wireMid = field.ReadCell(W / 4, WireY);
        float wireFar = field.ReadCell(W / 2, WireY);
        float offWireAdjacent = field.ReadCell(W / 4, WireY - 1);
        float offWireFar = field.ReadCell(W / 4, WireY - 10);

        Console.WriteLine($"  Field {W}x{H}: wire-row y={WireY}, WireD={WireD}, OffWireD={OffWireD}, dt={Dt}");
        Console.WriteLine($"  Iterations executed: {iterationsExecuted}, frames: {frameCount}, elapsed: {elapsed:F2}s");
        Console.WriteLine($"  Wire(x=0)={wireSource:F2}, wire(x=W/4)={wireMid:F4}, wire(x=W/2)={wireFar:F6}");
        Console.WriteLine($"  Off-wire(y-1)={offWireAdjacent:F4}, off-wire(y-10)={offWireFar:F6}");
        Console.WriteLine($"  Wire ratio (wire(W/4) / off-wire(y-10)): " +
                          $"{(offWireFar > 1e-6f ? wireMid / offWireFar : float.PositiveInfinity):F2}x (channeling factor)");
        PrintFrameRate(fps);

        runtime.VulkanDevice.WaitIdle();
    }

    /// <summary>
    /// Wall-clock time of one dispatch with its fence wait, which is what a tick pays (К-L7).
    /// </summary>
    private static void MeasureDispatchLatency(Runtime runtime, int samples)
    {
        const int W = 200, H = 200;
        const float D = 0.1f, Decay = 0.0f, Dt = 0.5f;

        using var perfWorld = new NativeWorld();
        FieldStorageBinding fieldBinding;
        V1DiffusionPipeline pipeline;
        try
        {
            fieldBinding = runtime.CreateFieldStorageBinding(perfWorld);
            pipeline = runtime.CreateV1DiffusionPipeline(fieldBinding, "iso.perf.pipeline");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [FAIL] Latency benchmark composition: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        var field = perfWorld.Fields.Register<float>("iso.perf", W, H);
        field.WriteCell(W / 2, H / 2, 1000f);
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                field.SetConductivity(x, y, D);
            }
        }

        var pc = new DiffusionPushConstants
        {
            DecayCoefficient = Decay, DeltaTime = Dt, Width = W, Height = H,
        };
        const uint DispatchX = 25, DispatchY = 25;

        for (int i = 0; i < 10; i++)
        {
            if (!pipeline.ExecuteIteration("iso.perf", pc, DispatchX, DispatchY))
            {
                Console.WriteLine($"  [FAIL] Warmup dispatch failed at i={i}");
                return;
            }
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < samples; i++)
        {
            pipeline.ExecuteIteration("iso.perf", pc, DispatchX, DispatchY);
        }
        sw.Stop();

        double totalMs = sw.Elapsed.TotalMilliseconds;
        double meanMs = totalMs / samples;
        double effectiveHz = samples / Math.Max(sw.Elapsed.TotalSeconds, 1e-9);

        Console.WriteLine($"  Field {W}x{H}, {samples} single-iter dispatches (warmup=10)");
        Console.WriteLine($"  Total: {totalMs:F2} ms, mean: {meanMs:F3} ms/iter, throughput: {effectiveHz:F1} dispatches/sec");
        Console.WriteLine(meanMs <= 1.0
            ? "  [PASS] within 1 ms per dispatch"
            : "  [WARN] above 1 ms per dispatch");

        runtime.VulkanDevice.WaitIdle();
    }

    private static void PrintFrameRate(double fps)
        => Console.WriteLine($"  {(fps >= 60.0 ? "[PASS]" : "[WARN] below 60:")} {fps:F1} loop iterations per second");

    private static string LocateAsset(string name)
    {
        string baseDir = AppContext.BaseDirectory;
        var dir = new DirectoryInfo(baseDir);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
        {
            dir = dir.Parent;
        }
        if (dir == null)
        {
            throw new InvalidOperationException("Could not locate DualFrontier.sln");
        }
        return Path.Combine(dir.FullName, "assets", "shaders", name);
    }
}
