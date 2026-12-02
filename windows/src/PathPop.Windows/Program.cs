using System.IO.Pipes;
using System.Text;

namespace PathPop.Windows;

internal static class Program
{
    internal const string SingleInstanceMutexName = @"Local\PathPop_Windows_SingleInstance";
    internal const string IpcPipeName = "PathPop_Windows_IPC_v1";

    [STAThread]
    private static void Main(string[] args)
    {
        var revealUrl = args.FirstOrDefault(a =>
            a.StartsWith("pathpop://", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            if (!string.IsNullOrWhiteSpace(revealUrl))
            {
                ForwardRevealUrlToRunningInstance(revealUrl);
            }

            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new PathPopApplicationContext(revealUrl));
    }

    private static void ForwardRevealUrlToRunningInstance(string url)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", IpcPipeName, PipeDirection.Out);
            client.Connect(timeout: 1500);
            using var writer = new StreamWriter(client, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true
            };
            writer.WriteLine(url);
        }
        catch
        {
            // Running instance may be exiting; ignore silently.
        }
    }
}
