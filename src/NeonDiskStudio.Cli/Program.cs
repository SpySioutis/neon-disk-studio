using System.Text;
using NeonDiskStudio.Cli;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Storage;

// Report text uses typographic punctuation (— ° “”); make the console speak UTF-8.
try { Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false); }
catch (IOException) { /* no console attached (e.g. some redirections) — keep the default */ }

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

// The CLI is read-only and keeps its log in memory: it never writes the app's activity files.
var log = new ActivityLog(logDirectory: null);
return await CliApp.RunAsync(args, Console.Out, Console.Error, () => DiscoveryFactory.Create(log), cts.Token);
