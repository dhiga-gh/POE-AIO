using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace PoE2PriceTool.Mcp;

/// <summary>
/// The agent's MCP relay. Dillon 12-06 17:33: "So maybe a bit like an MCP. And then also it can like make changes to itself"; T20 (a), 17:50 UTC: "you might as
/// well just run it on your own plan" - Claude Code, run by the app (src/App/Agent/ClaudeAgent.cs), starts this program over stdio with "--pipe NAME"; every
/// tools/list and tools/call it gets is forwarded to the running app over that named pipe (src/App/Agent/AgentPipe.cs), one connection per request.
/// CLAUDE-CHOICE(mcp-relay): a relay program, not a server inside the app - Claude Code starts its MCP servers itself, over stdio, so the app's own
/// process cannot be one; the SDK's other way in (an HTTP server) needs ASP.NET Core, which is not among the approved packages | IMPLIES: one more small
/// program beside the app's (PoE2PriceTool.Mcp.exe, built with it into the same folder); it holds no tool of its own, so the tools are all in the app.
/// Stdout is the MCP protocol's: nothing else is ever written to it; problems go to stderr (Claude Code's log of the server).
/// </summary>
public static class Program
{
    /// <summary>
    /// CLAUDE-CHOICE(relay-call-timeout): a tool call the app has not answered in 60 s is answered as an error | IMPLIES: a slow tool (part 2's crawler)
    /// must answer at once with "started" and report later, not hold the call.
    /// </summary>
    static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);

    public static async Task<int> Main(string[] args)
    {
        var pipe = "";
        for (var i = 0; i < args.Length - 1; i++)
            if (args[i] == "--pipe") pipe = args[i + 1];
        if (pipe.Length == 0)
        {
            await Console.Error.WriteLineAsync("PoE2PriceTool.Mcp: --pipe <name> is needed (the price tool starts this program itself).");
            return 2;
        }

        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "poe2pt", Version = "0.1" },
            Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = async (_, ct) =>
                {
                    var reply = await AskAppAsync(pipe, new JsonObject { ["op"] = "list" }, ct);
                    var tools = new List<Tool>();
                    if (reply?["tools"] is JsonArray list)
                        foreach (var t in list.OfType<JsonObject>())
                            tools.Add(new Tool
                            {
                                Name = (string?)t["name"] ?? "",
                                Description = (string?)t["description"] ?? "",
                                InputSchema = JsonSerializer.SerializeToElement(t["inputSchema"] ?? new JsonObject { ["type"] = "object" }),
                            });
                    return new ListToolsResult { Tools = tools };
                },
                CallToolHandler = async (request, ct) =>
                {
                    // How long the call has waited, sent to the app with it ("waited", ms on a Stopwatch - no time of day, so a clock change cannot
                    // move it): the app's 45 s answer deadline counts from when the call came, so a call that waited for a free place on the app's pipe
                    // still answers inside this relay's 60 s (the fresh check of part 2, F6).
                    var waiting = System.Diagnostics.Stopwatch.StartNew();
                    var name = request.Params?.Name ?? "";
                    var callArgs = new JsonObject();
                    if (request.Params?.Arguments is { } given)
                        foreach (var (key, value) in given)
                            callArgs[key] = JsonNode.Parse(value.GetRawText());
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(CallTimeout);
                    JsonObject? reply;
                    try { reply = await AskAppAsync(pipe, new JsonObject { ["op"] = "call", ["tool"] = name, ["args"] = callArgs }, timeout.Token, CallConnectWait, waiting); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        reply = new JsonObject { ["text"] = $"The price tool did not answer {name} within {CallTimeout.TotalSeconds:0} s.", ["isError"] = true };
                    }
                    reply ??= new JsonObject { ["text"] = "The price tool is not running, so its tools cannot be used.", ["isError"] = true };
                    return new CallToolResult
                    {
                        Content = [new TextContentBlock { Text = (string?)reply["text"] ?? "" }],
                        IsError = (bool?)reply["isError"] ?? false,
                    };
                },
            },
        };

        try
        {
            await using var transport = new StdioServerTransport("poe2pt");
            await using var server = McpServer.Create(transport, options);
            await server.RunAsync();
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync("PoE2PriceTool.Mcp stopped: " + ex);
            return 1;
        }
    }

    /// <summary>
    /// How long a call waits for a free place on the app's pipe (it answers 8 calls at once). CLAUDE-CHOICE(relay-call-connect-wait): 40 s for a call,
    /// 3 s for the tool list | IMPLIES: a ninth call at once waits for a place instead of reading "not running"; the app's deadline counts its wait.
    /// </summary>
    static readonly int CallConnectWait = 40_000;

    /// <summary>One request to the app over its pipe: a line of JSON out, a line of JSON back. Null when the app's pipe is not there (the app closed).
    /// CurrentUserOnly: the pipe is only opened when its server runs as this same Windows user. `waiting`: a call's own Stopwatch - its time so far is
    /// put in the request as "waited" once a place on the pipe is free.</summary>
    static async Task<JsonObject?> AskAppAsync(string pipe, JsonObject request, CancellationToken ct, int connectWait = 3000,
        System.Diagnostics.Stopwatch? waiting = null)
    {
        try
        {
            await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            // The app's pipe not there (the app closed): no wait. There but every place busy: wait up to connectWait for one.
            if (!File.Exists(@"\\.\pipe\" + pipe)) return null;
            try { await client.ConnectAsync(connectWait, ct); }
            catch (TimeoutException)
            {
                return new JsonObject { ["text"] = $"The price tool's places for calls stayed busy for {connectWait / 1000} s: ask again in a moment.", ["isError"] = true };
            }
            if (waiting is not null) request["waited"] = waiting.ElapsedMilliseconds;
            var utf8 = new UTF8Encoding(false);
            var writer = new StreamWriter(client, utf8, leaveOpen: true) { NewLine = "\n" };
            await writer.WriteLineAsync(request.ToJsonString().AsMemory(), ct);
            await writer.FlushAsync(ct);
            using var reader = new StreamReader(client, utf8, false, leaveOpen: true);
            var line = await reader.ReadLineAsync(ct);
            return line is null ? null : JsonNode.Parse(line) as JsonObject;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or JsonException)
        {
            await Console.Error.WriteLineAsync($"PoE2PriceTool.Mcp: the app's pipe did not answer ({ex.GetType().Name}: {ex.Message})");
            return null;
        }
    }
}
