// External test adapter only. Never reference this project from either application.
using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Hosting;

internal static class StartupHook
{
    public static void Initialize()
    {
        if (Assembly.GetEntryAssembly()?.GetName().Name == "AEIH_Functions")
            DiagnosticListener.AllListeners.Subscribe(new WorkerFixture());
    }

    private sealed class WorkerFixture : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.Extensions.Hosting")
                listener.Subscribe(this);
        }

        public void OnNext(KeyValuePair<string, object?> item)
        {
            if (item is { Key: "HostBuilding", Value: IHostBuilder builder })
                builder.ConfigureServices((_, services) =>
                    LocalFixture.ConfigureAsync(services).GetAwaiter().GetResult());
        }

        public void OnCompleted() { }
        public void OnError(Exception error) => throw error;
    }
}
