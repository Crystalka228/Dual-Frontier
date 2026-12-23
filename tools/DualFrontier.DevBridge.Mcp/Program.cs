using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DualFrontier.DevBridge.Client;
using DualFrontier.DevBridge.Client.Runs;
using DualFrontier.DevBridge.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// Standard output belongs to the protocol: take its stream first, then send every other write of this
// process to standard error. What the engine prints goes to its log file (the keeper redirects it).
Stream output = Console.OpenStandardOutput();
Console.SetOut(Console.Error);
Console.SetIn(TextReader.Null);

ServerSettings settings;
EngineHost host;
try
{
    settings = ServerSettings.Parse(args, Environment.CurrentDirectory, RunStore.DefaultDirectory());
    host = new EngineHost(settings);
}
catch (UsageException ex)
{
    Console.Error.WriteLine($"df-devbridge: {ex.Message}");
    return 2;
}

using CancellationTokenSource ended = new();
using PosixSignalRegistration terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, End);
using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, End);

// The end of standard input is the client going away. It is watched here, under the protocol library, so
// that a call still waiting for the engine is cancelled and does not hold the server.
await using EndOfInputStream input = new(Console.OpenStandardInput(), ended);

McpServerOptions options = new()
{
    ServerInfo = new Implementation { Name = "df-devbridge", Version = "1.0" },
    ServerInstructions =
        "Runs the Dual Frontier game on a virtual display and looks at it. Call game_start first; it returns " +
        "a session that every other tool takes. Every answer about a run begins with a verdict: AS INTENDED, " +
        "EXPECTED FAILURE or BREAKAGE. Finish with game_stop.",
};
options.Handlers.ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = ToolCatalog.Tools });
options.Handlers.CallToolHandler = async (request, cancellation) =>
{
    using CancellationTokenSource call = CancellationTokenSource.CreateLinkedTokenSource(cancellation, ended.Token);
    return await host.CallAsync(request.Params!.Name, request.Params.Arguments, call.Token).ConfigureAwait(false);
};

try
{
    await using McpServer server = McpServer.Create(
        new StreamServerTransport(input, output, "df-devbridge", null), options);
    await server.RunAsync(ended.Token).ConfigureAwait(false);
}
catch (OperationCanceledException) when (ended.IsCancellationRequested)
{
    // A signal, or the client left while a call was running.
}
finally
{
    ended.Cancel();
    await host.ShutDownAsync().ConfigureAwait(false);
}

return 0;

void End(PosixSignalContext context)
{
    context.Cancel = true;
    ended.Cancel();
}
