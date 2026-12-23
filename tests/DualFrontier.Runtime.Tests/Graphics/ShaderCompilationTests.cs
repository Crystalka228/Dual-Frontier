using DualFrontier.Runtime.Graphics;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>The compiled shaders of the runtime are there, are whole words and load into a shader module.</summary>
public sealed class ShaderCompilationTests : IDisposable
{
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;

    public ShaderCompilationTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
    }

    public void Dispose()
    {
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanTheory]
    [InlineData("clearcolor.vert.spv")]
    [InlineData("clearcolor.frag.spv")]
    [InlineData("noop.comp.spv")]
    public void SpvFile_exists_and_is_aligned(string name)
    {
        string path = Repository.Shader(name);
        File.Exists(path).Should().BeTrue($"MSBuild CompileShaders target should produce {name}");
        long len = new FileInfo(path).Length;
        len.Should().BeGreaterThan(0L);
        (len % 4).Should().Be(0L, "SPIR-V bytecode is uint32 aligned");
    }

    [RequiresVulkanTheory]
    [InlineData("clearcolor.vert.spv")]
    [InlineData("clearcolor.frag.spv")]
    [InlineData("noop.comp.spv")]
    public void VulkanShaderModule_loads_compiled_spirv(string name)
    {
        string path = Repository.Shader(name);
        using var module = VulkanShaderModule.LoadFromFile(_device, path);
        module.Handle.Should().NotBe(IntPtr.Zero);
    }
}
