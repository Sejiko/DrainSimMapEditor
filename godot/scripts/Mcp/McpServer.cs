using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Godot;

namespace DrainSimMapEditor.Mcp;

/// <summary>
/// `--mcp`: the editor without its window, as an MCP server on stdin / stdout (Model Context Protocol), so that an AI can
/// build levels with it (LevelTools has the tools). One JSON message per line. Both kinds of clients are served: the
/// 2026-07-28 revision (no handshake, the protocol version comes with every request) and the ones before it (`initialize`).
/// Started by mcp.sh, or by the released program with `--headless --no-header -- --mcp`.
/// </summary>
public partial class McpServer : Node
{
    const string Modern = "2026-07-28";
    static readonly string[] Older = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
    const string Meta = "io.modelcontextprotocol/";

    readonly App _app;
    readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    readonly HashSet<string> _cancelled = new();
    Stream _out;
    LevelTools _tools;

    public McpServer(App app) => _app = app;
    McpServer() { }

    public override void _Ready()
    {
        _out = TakeStdout();
        Engine.MaxFps = 60;
        _tools = new LevelTools(_app) { Name = "Tools" };
        AddChild(_tools);
        new System.Threading.Thread(Read) { IsBackground = true, Name = "mcp stdin" }.Start();
        Serve();
        GD.PrintErr($"DrainSim Map Editor, MCP server: levels in {_app.Settings.EffectiveProjectsDir}");
    }

    // ---------------------------------------------------------------- the streams
    /// <summary>Only protocol messages may go to stdout: it is kept for them, and what Godot or the editor print goes to
    /// stderr from here on.</summary>
    static Stream TakeStdout()
    {
        try
        {   // the client's pipe under a handle of our own (.NET's console stream went along to stderr when stdout is a socket)
            IntPtr mine;
            if (OperatingSystem.IsWindows()) { mine = GetStdHandle(-11); SetStdHandle(-11, GetStdHandle(-12)); }
            else { mine = dup(1); dup2(2, 1); }
            return new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(mine, ownsHandle: false), System.IO.FileAccess.Write, 0);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or IOException or ArgumentException)
        { GD.PrintErr("stdout stays shared: " + e.Message); return Console.OpenStandardOutput(); }
    }
    [DllImport("libc")] static extern int dup(int fd);
    [DllImport("libc")] static extern int dup2(int from, int to);
    [DllImport("kernel32")] static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32")] static extern bool SetStdHandle(int which, IntPtr handle);

    void Read()
    {
        try
        {
            using var r = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            while (r.ReadLine() is string line)
            {
                if (line.Trim().Length == 0) continue;
                if (line.Contains("notifications/cancelled")) NoteCancelled(line);   // read ahead: the request it is about may be running
                _lines.Writer.TryWrite(line);
            }
        }
        catch (Exception e) { GD.PrintErr("stdin: " + e.Message); }
        _lines.Writer.TryComplete();   // the client closed the pipe: the end
    }

    void NoteCancelled(string line)
    {
        try { if (JsonNode.Parse(line)?["params"]?["requestId"] is JsonNode id) lock (_cancelled) _cancelled.Add(id.ToJsonString()); } catch (JsonException) { }
    }

    static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    void Send(JsonObject m)
    {
        try { _out.Write(Encoding.UTF8.GetBytes(m.ToJsonString(Plain) + "\n")); _out.Flush(); }
        catch (IOException) { GetTree().Quit(); }   // nobody reads any more
    }

    /// <summary>One request after the other, in order, on the main thread.</summary>
    async void Serve()
    {
        while (await _lines.Reader.WaitToReadAsync())
            while (_lines.Reader.TryRead(out string line))
            {
                JsonNode id = null;
                try
                {
                    JsonNode m;
                    try { m = JsonNode.Parse(line); } catch (JsonException e) { Send(Error(null, -32700, "Not JSON: " + e.Message)); continue; }
                    if (m is not JsonObject o || o["method"]?.GetValueKind() != JsonValueKind.String) { if (m is not JsonObject { } a || a["result"] == null && a["error"] == null) Send(Error((m as JsonObject)?["id"], -32600, "Not a request.")); continue; }
                    id = o["id"];
                    var answer = await Answer((string)o["method"], o["params"] as JsonObject ?? new JsonObject(), id);
                    if (id == null || answer == null) continue;   // a notification
                    lock (_cancelled) if (_cancelled.Remove(id.ToJsonString())) continue;
                    Send(answer);
                }
                catch (Exception e) { GD.PrintErr(e.ToString()); if (id != null) Send(Error(id, -32603, e.Message)); }
            }
        GetTree().Quit();
    }

    // ---------------------------------------------------------------- the methods
    static JsonObject Error(JsonNode id, int code, string message, JsonObject data = null)
    {
        var e = new JsonObject { ["code"] = code, ["message"] = message };
        if (data != null) e["data"] = data;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = e };
    }

    JsonObject ServerInfo() => new() { ["name"] = "drainsim-map-editor", ["title"] = "DrainSim Map Editor", ["version"] = _app.Version };

    async System.Threading.Tasks.Task<JsonObject> Answer(string method, JsonObject p, JsonNode id)
    {
        string version = (p["_meta"] as JsonObject)?[Meta + "protocolVersion"] is JsonValue v && v.TryGetValue(out string s) ? s : null;
        if (version != null && version != Modern)
            return Error(id, -32022, "Unsupported protocol version", new JsonObject { ["supported"] = new JsonArray(Modern), ["requested"] = version });
        bool modern = version != null;

        JsonObject Result(JsonObject r, bool keep = false)
        {
            if (modern)
            {
                r["resultType"] = "complete";
                r["_meta"] = new JsonObject { [Meta + "serverInfo"] = ServerInfo() };
                if (keep) { r["ttlMs"] = 3600000; r["cacheScope"] = "public"; }
            }
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = r };
        }

        switch (method)
        {
            case "server/discover":
                modern = true;
                return Result(new JsonObject { ["supportedVersions"] = new JsonArray(Modern), ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["instructions"] = LevelTools.Instructions }, keep: true);
            case "initialize":
            {
                string asked = (string)p["protocolVersion"];
                return Result(new JsonObject
                {
                    ["protocolVersion"] = Older.Contains(asked) ? asked : Older[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = ServerInfo(), ["instructions"] = LevelTools.Instructions,
                });
            }
            case "ping": return Result(new JsonObject());
            case "tools/list": return Result(new JsonObject { ["tools"] = LevelTools.Describe() }, keep: true);
            case "tools/call":
            {
                string name = (string)p["name"];
                if (!LevelTools.Has(name)) return Error(id, -32602, $"Unknown tool: {name}");
                JsonArray content; bool failed = false;
                try { content = await _tools.Call(name, p["arguments"] as JsonObject ?? new JsonObject()); }
                catch (Exception e)
                {   // said to the AI, not to the protocol: it can do something about it
                    failed = true;
                    if (e is not ToolError) GD.PrintErr(e.ToString());
                    content = new JsonArray(LevelTools.Text(e is ToolError ? e.Message : $"{name} failed: {e.Message}"));
                }
                var r = new JsonObject { ["content"] = content };
                if (failed) r["isError"] = true;
                return Result(r);
            }
        }
        return id == null ? null : Error(id, -32601, $"Unknown method: {method}");
    }
}

/// <summary>A tool could not do what was asked: the message says why and what to do instead.</summary>
public sealed class ToolError : Exception { public ToolError(string message) : base(message) { } }
