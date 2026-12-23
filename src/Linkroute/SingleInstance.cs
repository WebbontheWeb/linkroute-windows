using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace Linkroute;

/// <summary>A batch of links handed from a short-lived launch to the running tray app.</summary>
/// <param name="Links">Raw strings as Windows passed them; validated by the receiver.</param>
/// <param name="Picker">Whether the picker modifier was held when the link was clicked.</param>
internal sealed record LinkMessage(string[] Links, bool Picker);

/// <summary>
/// Windows starts a new Linkroute process for every link clicked. The first one becomes the tray app;
/// later ones pass their link to it over a named pipe and exit.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    // Per user, so two people signed in to the same PC each get their own Linkroute.
    private static readonly string DefaultName = "Linkroute-" + (WindowsIdentity.GetCurrent().User?.Value ?? "user");

    private readonly string _name;
    private readonly Mutex? _mutex;
    private readonly CancellationTokenSource _stop = new();

    public bool IsPrimary { get; }

    /// <param name="name">Overridden in tests, to stay clear of a real Linkroute.</param>
    public SingleInstance(string? name = null)
    {
        _name = name ?? DefaultName;
        try
        {
            _mutex = new Mutex(initiallyOwned: true, @"Local\" + _name, out var created);
            IsPrimary = created;
        }
        catch (UnauthorizedAccessException)
        {
            // It exists but belongs to an elevated Linkroute.
        }
    }

    /// <summary>Sends links to the tray app. Returns false if it couldn't be reached.</summary>
    public static bool Forward(LinkMessage message, string? name = null)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name ?? DefaultName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeout: 3000);

            // This process may take the foreground because the user just clicked; the tray app may not.
            // Pass the right on so the picker, and then the browser, can come to the front.
            if (NativeMethods.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid))
            {
                NativeMethods.AllowSetForegroundWindow(serverPid);
            }

            JsonSerializer.Serialize(pipe, message);
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't reach the running Linkroute: {e.Message}");
            return false;
        }
    }

    /// <summary>Accepts forwarded links on a background thread; <paramref name="onMessage"/> must marshal to the UI.</summary>
    public void Listen(Action<LinkMessage> onMessage)
    {
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(_name, PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(_stop.Token);
                    var message = await JsonSerializer.DeserializeAsync<LinkMessage>(server, cancellationToken: _stop.Token);
                    if (message is { Links.Length: > 0 }) onMessage(message);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (JsonException e)
                {
                    Log.Error($"Bad message from another Linkroute process: {e.Message}");
                }
                catch (Exception e)
                {
                    // Whatever went wrong, keep listening: if this loop ends, forwarded links go nowhere.
                    Log.Error($"Receiving a link failed: {e.Message}");
                    // Don't spin if the pipe can't be created. Senders retry for longer than this.
                    await Task.Delay(200);
                }
            }
        });
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (IsPrimary) _mutex?.ReleaseMutex();
        _mutex?.Dispose();
    }
}
