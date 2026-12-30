using Microsoft.CodeAnalysis;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Skua.Core;

/// <summary>
/// Compiles C# scripts in a short-lived helper process (--compile-worker).
/// Loading Roslyn costs a client process 150-200 MB of permanent Gen2 heap; the helper pays it
/// and exits after 10 seconds idle, freeing all compiler memory back to macOS.
/// </summary>
public static class CompilerWorker
{
    public const string Argument = "--compile-worker";

    private static readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan _compileTimeout = TimeSpan.FromMinutes(2);
    private static readonly object _lock = new();
    private static Session? _session;
    private static int _helperResults;

    /// <summary>Executable that invokes <see cref="RunServer"/> when passed <see cref="Argument"/>, or null for in-process fallback.</summary>
    public static string? ExecutablePath { get; set; }

    public static int HelperResults => Volatile.Read(ref _helperResults);

    public sealed record Request(int Id, string Source, string OutputPath, bool Debug, string[] References);
    public sealed record Result(int Id, string? Error);

    internal static Result? TryCompile(string source, string outputPath, bool debug, IReadOnlyCollection<string> references)
    {
        if (ExecutablePath is not { } executable || !File.Exists(executable))
            return null;

        string attemptPath = Path.Combine(
            Path.GetDirectoryName(outputPath) ?? string.Empty,
            $"{Guid.NewGuid():N}-{Path.GetFileNameWithoutExtension(outputPath)}.tmp");
        Session? session = null;
        try
        {
            lock (_lock)
            {
                if (_session is not { IsUsable: true })
                    _session = new Session(executable);
                session = _session;
                session.Enter();
            }

            Result result = session.Compile(source, attemptPath, debug, references);
            if (result.Error is null)
                File.Move(attemptPath, outputPath, overwrite: true);
            Interlocked.Increment(ref _helperResults);
            return result;
        }
        catch (Exception e)
        {
            Trace.WriteLine($"Compiler helper failed, falling back to in-process compile: {e.GetType().Name}: {e.Message}");
            session?.Close();
            DeleteAttempt(attemptPath);
            return null;
        }
        finally
        {
            session?.Leave();
        }
    }

    private static void DeleteAttempt(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Compiler helper temp output not deleted: {e.Message}");
        }
    }

    public static void RunServer(Stream input, Stream output)
    {
        using StreamReader reader = new(input, new UTF8Encoding(false));
        using StreamWriter writer = new(output, new UTF8Encoding(false)) { AutoFlush = true };
        ConcurrentDictionary<string, Lazy<PortableExecutableReference>> references = new(StringComparer.OrdinalIgnoreCase);
        List<Task> running = [];

        while (reader.ReadLine() is { } line)
        {
            Request? request = JsonSerializer.Deserialize<Request>(line);
            if (request is null)
                continue;

            running.RemoveAll(task => task.IsCompleted);
            running.Add(Task.Run(() =>
            {
                string? error;
                try
                {
                    error = ScriptEmitter.Emit(
                        request.Source,
                        request.OutputPath,
                        request.Debug,
                        ScriptEmitter.LoadReferences(request.References, references));
                }
                catch (Exception e)
                {
                    Trace.WriteLine(e);
                    error = $"Compiler helper error: {e.GetType().Name}: {e.Message}";
                }

                string result = JsonSerializer.Serialize(new Result(request.Id, error));
                lock (writer)
                    writer.WriteLine(result);
            }));
        }

        Task.WaitAll([.. running]);
    }

    public static ProcessStartInfo CreateHelperStart(string executable)
    {
        ProcessStartInfo start = new(executable, Argument)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            WorkingDirectory = AppContext.BaseDirectory
        };
        // Avoid inheriting client GC throttling so one-shot Roslyn compilation finishes fast.
        start.Environment.Remove("DOTNET_GCConserveMemory");
        return start;
    }

    private sealed class Session
    {
        private readonly Process _process;
        private readonly Timer _idleTimer;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<Result>> _pending = new();
        private readonly object _writeLock = new();
        private int _lastId;
        private int _active;
        private bool _closed;

        public Session(string executable)
        {
            _process = Process.Start(CreateHelperStart(executable))
                ?? throw new InvalidOperationException("The compiler helper did not start.");
            _idleTimer = new Timer(_ => CloseIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            new Thread(ReadResults) { IsBackground = true, Name = "Compiler helper results" }.Start();
        }

        public bool IsUsable => !Volatile.Read(ref _closed);

        public void Enter()
        {
            _active++;
            if (IsUsable)
            {
                try { _idleTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); }
                catch (ObjectDisposedException) { }
            }
        }

        public void Leave()
        {
            lock (_lock)
            {
                if (--_active == 0 && IsUsable)
                {
                    try { _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan); }
                    catch (ObjectDisposedException) { }
                }
            }
        }

        public Result Compile(string source, string outputPath, bool debug, IReadOnlyCollection<string> references)
        {
            int id = Interlocked.Increment(ref _lastId);
            TaskCompletionSource<Result> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = completion;
            try
            {
                string request = JsonSerializer.Serialize(new Request(id, source, outputPath, debug, [.. references]));
                lock (_writeLock)
                {
                    _process.StandardInput.WriteLine(request);
                    _process.StandardInput.Flush();
                }

                if (!IsUsable)
                    throw new IOException("The compiler helper ended.");

                return completion.Task.WaitAsync(_compileTimeout).GetAwaiter().GetResult();
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, true))
                return;

            foreach (TaskCompletionSource<Result> completion in _pending.Values)
                completion.TrySetException(new IOException("The compiler helper ended."));

            lock (_lock)
            {
                try { _idleTimer.Dispose(); } catch { }
            }

            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill();
                    _process.WaitForExit(3000);
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine($"Compiler helper did not close: {e.Message}");
            }
        }

        private void CloseIfIdle()
        {
            lock (_lock)
            {
                if (_active > 0)
                    return;
                if (ReferenceEquals(_session, this))
                    _session = null;
            }
            Close();
        }

        private void ReadResults()
        {
            try
            {
                while (_process.StandardOutput.ReadLine() is { } line)
                {
                    if (JsonSerializer.Deserialize<Result>(line) is { } result &&
                        _pending.TryGetValue(result.Id, out TaskCompletionSource<Result>? completion))
                    {
                        completion.TrySetResult(result);
                    }
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine($"Compiler helper output failed: {e.Message}");
            }
            Close();
            _process.Dispose();
        }
    }
}
