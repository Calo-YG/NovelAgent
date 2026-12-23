using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;
using Pi.Agent.Types;
using Pi.Ai.Types;
using Pi.Mcp;
using Pi.Mcp.Protocol;
using Pi.Mcp.Transports;

namespace NovelAgent.Services;

/// <summary>
/// 外部 MCP 工具接入：按配置连接 stdio / streamable-http 的 MCP 服务，
/// 把服务端工具转成 Pi.Agent 的 AgentTool 注入对话 Agent。
/// </summary>
public sealed class McpToolService
{
    readonly AppConfigStore _config;
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly Dictionary<string, ServerConnection> _connections = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> _diagnostics = new();

    sealed class ServerConnection
    {
        public required McpClient Client { get; init; }
        public required IMcpTransport Transport { get; init; }
        public required IReadOnlyList<McpTool> Tools { get; init; }
    }

    public McpToolService(AppConfigStore config)
    {
        _config = config;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { CloseAllAsync().Wait(1500); } catch { /* 进程退出时尽力关闭子进程 */ }
        };
    }

    /// <summary>测试/自定义传输注入点；为空时按配置创建 Stdio 或 StreamableHttp 传输。</summary>
    internal Func<McpServerConfig, IMcpTransport>? TransportFactory { get; set; }

    public IReadOnlyList<string> Diagnostics
    {
        get { lock (_diagnostics) return _diagnostics.ToList(); }
    }

    public bool HasEnabledServers =>
        (_config.Config.McpServers ?? new List<McpServerConfig>())
            .Any(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Name));

    public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken ct = default)
    {
        await EnsureConnectedAsync(ct).ConfigureAwait(false);
        var list = new List<McpToolInfo>();
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var kv in _connections)
            {
                foreach (var tool in kv.Value.Tools)
                {
                    list.Add(new McpToolInfo(
                        kv.Key,
                        tool.Name,
                        QualifiedName(kv.Key, tool.Name),
                        tool.Description ?? "",
                        tool.InputSchema ?? new JsonObject { ["type"] = "object" }));
                }
            }
        }
        finally { _gate.Release(); }
        return list;
    }

    public async Task<string> CallAsync(string qualifiedName, JsonObject? args, CancellationToken ct = default)
    {
        await EnsureConnectedAsync(ct).ConfigureAwait(false);
        ServerConnection? connection = null;
        string toolName = "";
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var kv in _connections)
            {
                var match = kv.Value.Tools.FirstOrDefault(t => QualifiedName(kv.Key, t.Name) == qualifiedName);
                if (match is not null)
                {
                    connection = kv.Value;
                    toolName = match.Name;
                    break;
                }
            }
        }
        finally { _gate.Release(); }
        if (connection is null)
            throw new InvalidOperationException($"未找到 MCP 工具：{qualifiedName}（服务可能未连接或已禁用）。");

        var result = await connection.Client.CallToolAsync(toolName, args ?? new JsonObject(), null, ct).ConfigureAwait(false);
        return FormatResult(result);
    }

    /// <summary>把全部已连接的 MCP 工具包装为对话 Agent 可调用的工具集合。</summary>
    public async Task<IReadOnlyList<AgentTool>> BuildAgentToolsAsync(CancellationToken ct = default)
    {
        if (!HasEnabledServers) return Array.Empty<AgentTool>();
        IReadOnlyList<McpToolInfo> infos;
        try { infos = await ListToolsAsync(ct).ConfigureAwait(false); }
        catch (Exception ex)
        {
            AddDiagnostic("MCP 工具加载失败：" + ex.Message);
            return Array.Empty<AgentTool>();
        }
        var tools = new List<AgentTool>();
        foreach (var info in infos)
        {
            var schema = new ToolSchema(StructuredOutput.ToSchemaDictionary(info.InputSchema));
            string description = $"[MCP:{info.Server}] {(string.IsNullOrWhiteSpace(info.Description) ? info.Name : info.Description)}";
            string qualified = info.QualifiedName;
            tools.Add(new AgentTool(
                qualified,
                description,
                schema,
                "MCP " + info.Name,
                async (callId, args, token, update) =>
                {
                    try
                    {
                        string text = await CallAsync(qualified, ToObject(args), token).ConfigureAwait(false);
                        return new AgentToolResult(new ContentBlock[] { new TextContent(text) });
                    }
                    catch (OperationCanceledException)
                    {
                        return AgentToolResult.FromError("操作已取消。");
                    }
                    catch (Exception ex)
                    {
                        return AgentToolResult.FromError(ex.Message);
                    }
                }));
        }
        return tools;
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await CloseAllAsync().ConfigureAwait(false);
        await EnsureConnectedAsync(ct).ConfigureAwait(false);
    }

    public async Task CloseAllAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var conns = _connections.Values.ToList();
            _connections.Clear();
            foreach (var conn in conns)
            {
                try { await conn.Client.CloseAsync().ConfigureAwait(false); } catch { }
                try { await conn.Transport.CloseAsync().ConfigureAwait(false); } catch { }
            }
        }
        finally { _gate.Release(); }
    }

    async Task EnsureConnectedAsync(CancellationToken ct)
    {
        if (!HasEnabledServers) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var servers = (_config.Config.McpServers ?? new List<McpServerConfig>())
                .Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            // 移除已删除或禁用的服务
            foreach (var name in _connections.Keys.ToList())
            {
                if (servers.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
                var conn = _connections[name];
                _connections.Remove(name);
                try { await conn.Client.CloseAsync().ConfigureAwait(false); } catch { }
                try { await conn.Transport.CloseAsync(ct).ConfigureAwait(false); } catch { }
            }

            foreach (var cfg in servers)
            {
                if (_connections.ContainsKey(cfg.Name)) continue;
                try
                {
                    var conn = await ConnectAsync(cfg, ct).ConfigureAwait(false);
                    _connections[cfg.Name] = conn;
                    AddDiagnostic($"{cfg.Name} 已连接，发现 {conn.Tools.Count} 个工具");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    AddDiagnostic($"{cfg.Name} 连接失败：{ex.Message}");
                }
            }
        }
        finally { _gate.Release(); }
    }

    async Task<ServerConnection> ConnectAsync(McpServerConfig cfg, CancellationToken ct)
    {
        var client = new McpClient(new McpClientOptions
        {
            Name = "novel-studio",
            Version = "1.0.0",
            RequestTimeoutMs = 30000,
        });
        IMcpTransport transport = TransportFactory is not null ? TransportFactory(cfg) : CreateTransport(cfg);
        try
        {
            await client.ConnectAsync(transport, ct).ConfigureAwait(false);
            var tools = await client.ListToolsAsync(null, ct).ConfigureAwait(false);
            return new ServerConnection { Client = client, Transport = transport, Tools = tools };
        }
        catch
        {
            try { await client.CloseAsync().ConfigureAwait(false); } catch { }
            try { await transport.CloseAsync(ct).ConfigureAwait(false); } catch { }
            throw;
        }
    }

    static IMcpTransport CreateTransport(McpServerConfig cfg)
    {
        string kind = (cfg.Transport ?? "stdio").Trim().ToLowerInvariant();
        if (kind is "http" or "streamable-http" or "streamable_http" or "sse")
        {
            if (string.IsNullOrWhiteSpace(cfg.Url)) throw new InvalidOperationException("MCP 服务缺少 Url。");
            return new StreamableHttpTransport(new StreamableHttpTransportOptions
            {
                Url = cfg.Url.Trim(),
                Headers = cfg.Headers is { Count: > 0 } ? cfg.Headers : null,
            });
        }
        if (string.IsNullOrWhiteSpace(cfg.Command)) throw new InvalidOperationException("MCP 服务缺少 Command。");
        string? cwd = !string.IsNullOrWhiteSpace(cfg.Cwd) && Directory.Exists(cfg.Cwd) ? cfg.Cwd : null;
        return new StdioTransport(new StdioTransportOptions
        {
            Command = cfg.Command.Trim(),
            Args = cfg.Args is { Count: > 0 } ? cfg.Args : null,
            Cwd = cwd,
            Env = cfg.Env is { Count: > 0 } ? cfg.Env : null,
        });
    }

    internal static string QualifiedName(string server, string tool)
    {
        var sb = new StringBuilder("mcp__");
        foreach (char ch in server)
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? char.ToLowerInvariant(ch) : '_');
        sb.Append("__");
        foreach (char ch in tool)
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
        string name = sb.ToString();
        return name.Length > 64 ? name.Substring(0, 64) : name;
    }

    static string FormatResult(CallToolResult result)
    {
        var parts = new List<string>();
        if (result.Content is not null)
        {
            foreach (var block in result.Content)
            {
                var raw = block.Raw;
                if (raw is null) continue;
                string type = raw["type"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : "";
                switch (type)
                {
                    case "text":
                        parts.Add(raw["text"] is JsonValue txt && txt.TryGetValue<string>(out var text) ? text : "");
                        break;
                    case "image":
                        parts.Add("[图片内容]");
                        break;
                    case "resource":
                        parts.Add(raw["resource"]?.ToJsonString() ?? raw.ToJsonString());
                        break;
                    default:
                        parts.Add(raw.ToJsonString());
                        break;
                }
            }
        }
        if (result.StructuredContent is not null) parts.Add(result.StructuredContent.ToJsonString());
        string joined = string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        if (joined.Length == 0) joined = "（无返回内容）";
        if (joined.Length > 8000) joined = joined.Substring(0, 8000) + "…（已截断）";
        return result.IsError ? "错误：" + joined : joined;
    }

    static JsonObject ToObject(object? args)
    {
        switch (args)
        {
            case null:
                return new JsonObject();
            case JsonObject obj:
                return obj;
            case JsonNode node:
                return node as JsonObject ?? new JsonObject();
            case string s:
                return JsonNode.Parse(string.IsNullOrWhiteSpace(s) ? "{}" : s) as JsonObject ?? new JsonObject();
            case JsonElement el:
                return JsonNode.Parse(el.GetRawText()) as JsonObject ?? new JsonObject();
            default:
                return JsonSerializer.SerializeToNode(args) as JsonObject ?? new JsonObject();
        }
    }

    void AddDiagnostic(string message)
    {
        lock (_diagnostics)
        {
            _diagnostics.Add(message);
            if (_diagnostics.Count > 100) _diagnostics.RemoveAt(0);
        }
    }
}
