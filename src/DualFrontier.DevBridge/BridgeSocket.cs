using System;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace DualFrontier.DevBridge;

/// <summary>
/// The place of the socket. Whoever reaches the socket steers the engine, and the file mode of the
/// socket itself is not honoured everywhere, so its directory has to be private.
/// </summary>
internal static class BridgeSocket
{
    // sun_path of the kernel, without its terminating zero.
    private const int MaxPathBytes = 107;

    private const UnixFileMode Private =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode Others =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>
    /// Why no socket can be made at <paramref name="path"/>, in one sentence, or null. It changes
    /// nothing, so the engine can ask before it builds anything.
    /// </summary>
    public static string? Refusal(string path)
    {
        if (OperatingSystem.IsWindows())
            return "the development bridge needs a system with Unix file modes.";

        string full = Path.GetFullPath(path);
        if (Encoding.UTF8.GetByteCount(full) > MaxPathBytes)
            return $"the path of the socket '{full}' is longer than the {MaxPathBytes} bytes the system allows.";
        if (Directory.Exists(full))
            return $"'{full}' is a directory and not a place for a socket.";

        string directory = Path.GetDirectoryName(full)!;
        if (!Directory.Exists(directory))
            return File.Exists(directory) ? $"'{directory}' is not a directory." : null;

        // Only the owner can make a file in a directory of mode 0700, so the owner needs no check.
        UnixFileMode mode = File.GetUnixFileMode(directory);
        if ((mode & Others) != 0)
        {
            return $"the directory '{directory}' is open to other users (mode " +
                   $"{Convert.ToString((int)mode, 8)}); make it private with chmod 700.";
        }

        return File.Exists(full) ? RefusalOfFile(full) : null;
    }

    /// <summary>
    /// Makes the directory when it is missing, replaces a socket that a dead engine left, and listens.
    /// Disposing the result removes the file.
    /// </summary>
    /// <exception cref="DevBridgeRefusedException">There is a <see cref="Refusal"/>.</exception>
    public static Socket Listen(string path)
    {
        if (Refusal(path) is { } refusal)
            throw new DevBridgeRefusedException(refusal);

        string full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows())
            Directory.CreateDirectory(Path.GetDirectoryName(full)!, Private);
        File.Delete(full);

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            listener.Bind(new UnixDomainSocketEndPoint(full));
            listener.Listen(backlog: 8);
            return listener;
        }
        catch
        {
            listener.Dispose();
            throw;
        }
    }

    private static string? RefusalOfFile(string path)
    {
        using (var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            try
            {
                probe.Connect(new UnixDomainSocketEndPoint(path));
                return $"another engine answers at '{path}'.";
            }
            catch (SocketException)
            {
                // Nobody listens. A plain file refuses a connection in the same way.
            }
        }

        try
        {
            using FileStream file = File.OpenRead(path);
            return $"'{path}' is a file and not a socket; it is not removed.";
        }
        catch (UnauthorizedAccessException)
        {
            return $"'{path}' cannot be read, so it is not known to be a socket; it is not removed.";
        }
        catch (IOException)
        {
            // A socket cannot be opened as a file: a dead engine left it.
            return null;
        }
    }
}

/// <summary>The bridge cannot open; the message says why in one sentence.</summary>
internal sealed class DevBridgeRefusedException : InvalidOperationException
{
    public DevBridgeRefusedException(string message) : base(message) { }
}
