using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace ProjectExporter.Services;

/// <summary>
/// Single-instance coordinator using a named Mutex + Named Pipe.
/// If another instance is already running, forwards command-line args to it and exits.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = "Local\\ProjectExporter_SingleInstance_Mutex_v2";
    private const string PipeName = "ProjectExporter_SingleInstance_Pipe_v2";

    private Mutex? _mutex;
    private CancellationTokenSource? _serverCts;

    public bool IsFirstInstance { get; private set; }

    public bool TryAcquirePrimary()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        IsFirstInstance = createdNew;
        return createdNew;
    }

    public static bool SendArgsToPrimary(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeout: 1500);
            var payload = JsonSerializer.Serialize(args);
            var bytes = Encoding.UTF8.GetBytes(payload);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartListening(Action<string[]> onArgsReceived)
    {
        _serverCts = new CancellationTokenSource();
        var token = _serverCts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);

                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var json = await reader.ReadToEndAsync(token);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var args = JsonSerializer.Deserialize<string[]>(json);
                        if (args is { Length: > 0 })
                        {
                            onArgsReceived(args);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(200, token).ContinueWith(_ => { });
                }
            }
        }, token);
    }

    public void Dispose()
    {
        _serverCts?.Cancel();
        _serverCts?.Dispose();
        if (IsFirstInstance)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
        }
        _mutex?.Dispose();
    }
}
