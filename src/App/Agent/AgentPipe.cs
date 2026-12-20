using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// The app's end of the MCP relay (src/Mcp/Program.cs): a named pipe the relay opens once per request - a line of JSON in ({"op":"list"} or {"op":"call",
/// "tool", "args"}), a line of JSON back ({"tools":[...]} or {"text", "isError"}). The tools are <see cref="AgentToolRegistry"/>'s.
/// CLAUDE-CHOICE(pipe-current-user): the pipe is made with PipeOptions.CurrentUserOnly (only this Windows user can open it, and the relay only opens a pipe
/// whose server is this user) and a name new at every app start, with a random part, that only Claude Code's MCP config is given | IMPLIES: another
/// Windows user on the PC cannot call the app's tools; a program of his own user that learns the name could (as it could read the app's files anyway).
/// THREADS: the pipe runs on the thread pool; each request is answered on its own task.
/// </summary>
public sealed class AgentPipe : IDisposable
{
    /// <summary>CLAUDE-CHOICE(pipe-instances): up to 8 requests at once | IMPLIES: Claude Code calling several tools in one step is answered in parallel, and
    /// a call that comes while others run to their 45 s deadline finds a free place.</summary>
    const int Instances = 8;

    readonly AgentToolRegistry _tools;
    readonly System.Windows.Threading.Dispatcher? _ui;
    readonly CancellationTokenSource _stop = new();
    readonly List<Task> _loops = [];

    /// <param name="ui">The window's thread, for the timing line's "page drawn" step (agent-tool-timing); null: that step is not timed.</param>
    public AgentPipe(AgentToolRegistry tools, System.Windows.Threading.Dispatcher? ui = null)
    {
        _tools = tools;
        _ui = ui;
        Name = $"PoE2PriceTool.Agent.{Environment.ProcessId}.{Guid.NewGuid():N}";
    }

    /// <summary>The pipe's name (the relay's "--pipe" argument).</summary>
    public string Name { get; }

    public bool Running => _loops.Count > 0 && !_stop.IsCancellationRequested;

    public void Start()
    {
        if (_loops.Count > 0) return;
        for (var i = 0; i < Instances; i++) _loops.Add(Task.Run(() => ServeAsync(_stop.Token)));
    }

    public void Dispose()
    {
        try { _stop.Cancel(); } catch (ObjectDisposedException) { }
    }

    async Task ServeAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(Name, PipeDirection.InOut, Instances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                await AnswerAsync(server, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                Log.Error("agent", "a request from Claude Code's tool relay was not answered", ex);
                try { await Task.Delay(250, ct); } catch (OperationCanceledException) { return; }
            }
        }
    }

    async Task AnswerAsync(Stream stream, CancellationToken ct)
    {
        var utf8 = new UTF8Encoding(false);
        using var reader = new StreamReader(stream, utf8, false, leaveOpen: true);
        // CLAUDE-CHOICE(pipe-request-limits): a request is one line of at most 1 MB that comes within 10 s of the connection | IMPLIES: a program that
        // opens the pipe and sends nothing, or sends without end, cannot hold one of its 4 places or the app's memory.
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(TimeSpan.FromSeconds(10));
        var line = await ReadLineAsync(reader, 1 << 20, wait.Token);
        if (line is null) return;
        var came = System.Diagnostics.Stopwatch.GetTimestamp();
        long answered = 0;
        string? called = null;
        var waitedFor = TimeSpan.Zero;
        JsonObject reply;
        try
        {
            var request = JsonNode.Parse(line) as JsonObject ?? [];
            reply = (string?)request["op"] switch
            {
                "list" => new JsonObject { ["tools"] = _tools.ListJson() },
                "call" => Waited(request) is { } waited
                    ? await TimedCallAsync((string?)request["tool"] ?? "", request["args"] as JsonObject ?? [], waited, ct)
                    : new JsonObject { ["text"] = "the request's \"waited\" is not a number of milliseconds from 0 to 60000", ["isError"] = true },
                var other => new JsonObject { ["text"] = $"unknown request \"{other}\"", ["isError"] = true },
            };
        }
        catch (System.Text.Json.JsonException ex)
        {
            reply = new JsonObject { ["text"] = "the request was not JSON: " + ex.Message, ["isError"] = true };
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            // A request of the wrong shape (a field of the wrong kind) is answered with an error, never left unanswered.
            reply = new JsonObject { ["text"] = "the request was not one the app reads: " + ex.Message, ["isError"] = true };
        }
        var writer = new StreamWriter(stream, utf8, leaveOpen: true) { NewLine = "\n" };
        await writer.WriteLineAsync(reply.ToJsonString().AsMemory(), ct);
        await writer.FlushAsync(ct);
        if (called is not null) AgentToolTiming.Log(called, waitedFor, came, answered, System.Diagnostics.Stopwatch.GetTimestamp(), _ui);

        async Task<JsonObject> TimedCallAsync(string tool, JsonObject args, TimeSpan waited, CancellationToken token)
        {
            (called, waitedFor) = (tool, waited);
            var answer = await CallAsync(tool, args, waited, token);
            answered = System.Diagnostics.Stopwatch.GetTimestamp();
            return answer;
        }
    }

    /// <summary>One line (without its end), or null when the stream ends first, the line is longer than <paramref name="max"/> characters or the time is up.</summary>
    static async Task<string?> ReadLineAsync(StreamReader reader, int max, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var one = new char[1];
        try
        {
            while (sb.Length <= max)
            {
                if (await reader.ReadAsync(one.AsMemory(), ct) == 0) return null;
                if (one[0] == '\n') return sb.ToString().TrimEnd('\r');
                sb.Append(one[0]);
            }
        }
        catch (OperationCanceledException) { } // the 10 s are up, or the app is closing
        return null;
    }

    /// <summary>The relay's "waited" (how long the call waited before it reached the pipe, ms): zero when not sent, null when it is not a number of
    /// milliseconds from 0 to 60000 (the request is then answered with an error).</summary>
    static TimeSpan? Waited(JsonObject request) => request["waited"] switch
    {
        null => TimeSpan.Zero,
        JsonValue v when v.TryGetValue<long>(out var ms) && ms is >= 0 and <= 60_000 => TimeSpan.FromMilliseconds(ms),
        JsonValue v when v.TryGetValue<double>(out var d) && d is >= 0 and <= 60_000 => TimeSpan.FromMilliseconds(d),
        _ => null,
    };

    async Task<JsonObject> CallAsync(string tool, JsonObject args, TimeSpan waited, CancellationToken ct)
    {
        // The deadline counts from when Claude Code made the call: the relay's "waited" plus the time from here.
        var (text, error) = await _tools.CallAsync(tool, args, ct, waited);
        return new JsonObject { ["text"] = text, ["isError"] = error };
    }
}
