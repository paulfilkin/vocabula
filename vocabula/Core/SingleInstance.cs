using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace Vocabula.Core;

/// <summary>
/// One vocabula per user (TDD 4, #55).  The first to start holds a named mutex and listens on a named pipe; a later
/// start (a termbase double-clicked while vocabula is open) sends it the files to open and exits.  A start that finds
/// vocabula closing (it holds the mutex but no longer listens) waits for it to let go and runs as the first.  Both
/// names carry the user's SID, and the pipe takes only the same user.  No WPF and no interface text, so the tests
/// compile it in.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    /// <summary>The first line of a hand-over, so a message from anything else is ignored.</summary>
    public const string Header = "vocabula-open 1";

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private bool _owned;

    private SingleInstance(Mutex mutex, string pipeName, bool owned)
    {
        _mutex = mutex;
        _pipeName = pipeName;
        _owned = owned;
    }

    /// <summary>The names for this user, or for <paramref name="scope"/> (the tests use their own).</summary>
    public static (string Mutex, string Pipe) Names(string? scope = null)
    {
        var id = scope ?? WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        return ($@"Local\vocabula-{id}", $"vocabula-open-{id}");
    }

    /// <summary>
    /// Becomes the first vocabula, or hands <paramref name="files"/> to the one already running.  Returns the instance
    /// to keep (call <see cref="Listen"/> on it) when this is the first, or null when the files were handed over and
    /// this start should end.  <paramref name="beforeSend"/> runs just before sending (to let the other window come to
    /// the front).
    /// </summary>
    public static SingleInstance? Start(IReadOnlyList<string> files, string? scope = null, Action? beforeSend = null, int waitMs = 5000)
    {
        var (mutexName, pipeName) = Names(scope);
        var mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        if (createdNew) return new SingleInstance(mutex, pipeName, owned: true);
        // The name exists but nobody holds it (a vocabula that has let go to restart): this start is the first.
        try
        {
            if (mutex.WaitOne(0)) return new SingleInstance(mutex, pipeName, owned: true);
        }
        catch (AbandonedMutexException)
        {
            return new SingleInstance(mutex, pipeName, owned: true);
        }

        beforeSend?.Invoke();
        if (Send(pipeName, files, timeoutMs: 2000))
        {
            mutex.Dispose();
            return null;
        }
        // Held but not listening: a vocabula closing (or restarting in another language).  Wait for it.
        try
        {
            if (mutex.WaitOne(waitMs)) return new SingleInstance(mutex, pipeName, owned: true);
        }
        catch (AbandonedMutexException)
        {
            // The other ended without letting go: the mutex is ours now.
            return new SingleInstance(mutex, pipeName, owned: true);
        }
        // Still held: run anyway rather than not at all.
        return new SingleInstance(mutex, pipeName, owned: false);
    }

    /// <summary>Told of a hand-over that failed, for the log.</summary>
    public Action<string>? Problem { get; set; }

    /// <summary>
    /// Listens for later starts on a background thread; <paramref name="received"/> gets the files of each (possibly
    /// none, when vocabula was started again without any), on that thread.
    /// </summary>
    public void Listen(Action<IReadOnlyList<string>> received)
    {
        var token = _stop.Token;
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var text = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                    if (Decode(text) is { } files) received(files);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (IOException ex)
                {
                    // A start that went away mid-message: listen again.
                    Problem?.Invoke("A hand-over from another start failed: " + ex.Message);
                }
            }
        }, token);
    }

    private static bool Send(string pipeName, IReadOnlyList<string> files, int timeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(Encode(files));
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The message: the header, then one file path a line.</summary>
    public static string Encode(IEnumerable<string> files) =>
        Header + "\n" + string.Concat(files.Where(f => f.Length > 0 && !f.Contains('\n')).Select(f => f + "\n"));

    /// <summary>The files in a message, or null when it isn't one.</summary>
    public static IReadOnlyList<string>? Decode(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length == 0 || lines[0] != Header) return null;
        return lines.Skip(1).Where(l => l.Length > 0).ToList();
    }

    /// <summary>Stops listening and lets go, so another start can be the first (before restarting).</summary>
    public void Release()
    {
        _stop.Cancel();
        if (_owned)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
            _owned = false;
        }
    }

    public void Dispose()
    {
        Release();
        _mutex.Dispose();
        _stop.Dispose();
    }
}
