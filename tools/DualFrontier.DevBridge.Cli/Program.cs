using DualFrontier.DevBridge.Cli;

// The command line of the development bridge; --help explains it.
return await CliApp.RunAsync(args, CliContext.FromEnvironment());
