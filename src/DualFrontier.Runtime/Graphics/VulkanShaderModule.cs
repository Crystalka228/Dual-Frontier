using System.Runtime.InteropServices;
using DualFrontier.Core.Interop;
using DualFrontier.Runtime.Native.Vulkan;

namespace DualFrontier.Runtime.Graphics;

/// <summary>
/// A VkShaderModule over SPIR-V bytecode. It may be disposed once the pipelines made from it exist: the
/// driver keeps what it compiled.
/// </summary>
public sealed class VulkanShaderModule : IDisposable
{
    private readonly IntPtr _device;
    private IntPtr _module;
    private bool _disposed;

    public IntPtr Handle => _module;

    /// <exception cref="CannotStartException">The file is missing or cannot be read.</exception>
    public static VulkanShaderModule LoadFromFile(VulkanDevice device, string spirvPath)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(spirvPath);
        return new VulkanShaderModule(device, ReadShader(spirvPath));
    }

    internal static byte[] ReadShader(string spirvPath)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(spirvPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CannotStartException(
                $"the game is incomplete: its shader '{spirvPath}' is missing or cannot be read",
                CannotStartException.UnpackAgain, inner: ex);
        }
        return IsWholeModule(bytes)
            ? bytes
            : throw new CannotStartException(
                $"the game is damaged: its shader '{spirvPath}' is cut or no shader", CannotStartException.UnpackAgain);
    }

    /// <summary>
    /// Whether the bytes are SPIR-V from the first word to the last: the header, then instructions that each
    /// give their own length, the last of them the end of a function. What the instructions mean is the
    /// driver's to judge.
    /// </summary>
    private static bool IsWholeModule(ReadOnlySpan<byte> bytes)
    {
        const uint Magic = 0x07230203;
        const int HeaderWords = 5;
        const uint OpFunctionEnd = 56;

        if (bytes.Length % sizeof(uint) != 0)
        {
            return false;
        }

        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(bytes);
        if (words.Length <= HeaderWords || words[0] != Magic)
        {
            return false;
        }

        uint last = 0;
        int at = HeaderWords;
        while (at < words.Length)
        {
            int length = (int)(words[at] >> 16);
            if (length == 0 || length > words.Length - at)
            {
                return false;
            }
            last = words[at] & 0xFFFF;
            at += length;
        }
        return last == OpFunctionEnd;
    }

    public unsafe VulkanShaderModule(VulkanDevice device, byte[] spirvBytecode)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(spirvBytecode);
        if (spirvBytecode.Length == 0 || spirvBytecode.Length % 4 != 0)
        {
            throw new ArgumentException(
                $"SPIR-V bytecode length must be a non-zero multiple of 4 (got {spirvBytecode.Length})",
                nameof(spirvBytecode));
        }
        _device = device.Handle;

        fixed (byte* codePtr = spirvBytecode)
        {
            var createInfo = new VkShaderModuleCreateInfo
            {
                sType = VkStructureType.VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO,
                pNext = IntPtr.Zero,
                flags = 0,
                codeSize = (nuint)spirvBytecode.Length,
                pCode = (uint*)codePtr,
            };
            VkResult result = VkApi.vkCreateShaderModule(_device, in createInfo, IntPtr.Zero, out _module);
            if (result != VkResult.VK_SUCCESS)
            {
                throw new InvalidOperationException($"vkCreateShaderModule failed: {result}");
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        if (_module != IntPtr.Zero)
        {
            VkApi.vkDestroyShaderModule(_device, _module, IntPtr.Zero);
            _module = IntPtr.Zero;
        }
        _disposed = true;
    }
}
