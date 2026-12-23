using System.Collections.Generic;

namespace NovelAgent.Models;

/// <summary>外部 MCP 服务配置（stdio 启动子进程，或 streamable-http 连接远端服务）。</summary>
public sealed class McpServerConfig
{
    public string Name { get; set; } = "";
    /// <summary>传输方式：stdio 或 http。</summary>
    public string Transport { get; set; } = "stdio";
    public string Command { get; set; } = "";
    public List<string> Args { get; set; } = new();
    public string Cwd { get; set; } = "";
    public Dictionary<string, string> Env { get; set; } = new();
    public string Url { get; set; } = "";
    public Dictionary<string, string> Headers { get; set; } = new();
    public bool Enabled { get; set; } = true;
}

/// <summary>一个已发现的 MCP 工具。</summary>
public sealed record McpToolInfo(string Server, string Name, string QualifiedName, string Description, System.Text.Json.Nodes.JsonObject InputSchema);
