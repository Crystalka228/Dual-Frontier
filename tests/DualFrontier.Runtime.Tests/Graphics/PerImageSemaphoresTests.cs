using AwesomeAssertions;
using DualFrontier.Runtime.Graphics;
using Xunit;

namespace DualFrontier.Runtime.Tests.Graphics;

/// <summary>
/// The semaphore set follows the image count of a recreated swapchain. No driver can be told to change
/// that count, so the new count is given directly.
/// </summary>
public sealed class PerImageSemaphoresTests : IDisposable
{
    private readonly VulkanInstance _instance;
    private readonly VulkanDevice _device;

    public PerImageSemaphoresTests()
    {
        _instance = new VulkanInstance(enableValidation: false);
        _device = new VulkanDevice(_instance);
    }

    public void Dispose()
    {
        _device.Dispose();
        _instance.Dispose();
    }

    [RequiresVulkanFact]
    public void Growing_gives_every_image_a_semaphore_and_releases_the_old_set()
    {
        using var semaphores = new PerImageSemaphores(_device, imageCount: 2);
        VulkanSemaphore[] old = { semaphores[0], semaphores[1] };

        semaphores.Resize(3);

        semaphores.Count.Should().Be(3);
        new[] { semaphores[0].Handle, semaphores[1].Handle, semaphores[2].Handle }
            .Should().OnlyHaveUniqueItems().And.NotContain(IntPtr.Zero);
        old.Should().OnlyContain(semaphore => semaphore.Handle == IntPtr.Zero, "the old set is disposed");
    }

    [RequiresVulkanFact]
    public void Shrinking_matches_the_new_count()
    {
        using var semaphores = new PerImageSemaphores(_device, imageCount: 4);

        semaphores.Resize(3);

        semaphores.Count.Should().Be(3);
    }

    [RequiresVulkanFact]
    public void An_unchanged_count_keeps_the_set()
    {
        using var semaphores = new PerImageSemaphores(_device, imageCount: 3);
        VulkanSemaphore first = semaphores[0];

        semaphores.Resize(3);

        semaphores[0].Should().BeSameAs(first);
        first.Handle.Should().NotBe(IntPtr.Zero);
    }

    [RequiresVulkanFact]
    public void A_refused_resize_leaves_the_old_set()
    {
        using var semaphores = new PerImageSemaphores(_device, imageCount: 2);
        VulkanSemaphore first = semaphores[0];

        Action act = () => semaphores.Resize(0);

        act.Should().Throw<ArgumentOutOfRangeException>();
        semaphores.Count.Should().Be(2);
        semaphores[0].Should().BeSameAs(first);
        first.Handle.Should().NotBe(IntPtr.Zero);
    }
}
