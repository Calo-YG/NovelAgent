using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pi.Ai.Types;

namespace NovelAgent.Services;

/// <summary>
/// 结构化输出辅助：把 JSON Schema 转成 Pi.NET 需要的字典结构，
/// 并为审校结果、记忆抽取结果提供强制工具调用所需的 Schema。
/// </summary>
public static class StructuredOutput
{
    public static IReadOnlyDictionary<string, object?> ToSchemaDictionary(JsonObject schema)
        => (IReadOnlyDictionary<string, object?>)ConvertNode(schema)!;

    static object? ConvertNode(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var dict = new Dictionary<string, object?>();
                foreach (var kv in obj) dict[kv.Key] = ConvertNode(kv.Value);
                return dict;
            case JsonArray arr:
                var list = new List<object?>();
                foreach (var item in arr) list.Add(ConvertNode(item));
                return list;
            case JsonValue val:
                // 按原始 JSON 类型转换：程序化创建的 JsonValue<int> 不能被误转成字符串，
                // 否则 schema 里的 minimum/maximum 等数值会变成 "0"，导致提供方 400。
                using (var doc = JsonDocument.Parse(val.ToJsonString()))
                {
                    var root = doc.RootElement;
                    switch (root.ValueKind)
                    {
                        case JsonValueKind.String:
                            return root.GetString();
                        case JsonValueKind.Number:
                            if (root.TryGetInt32(out int i)) return i;
                            if (root.TryGetInt64(out long l)) return l;
                            if (root.TryGetDecimal(out decimal m)) return m;
                            if (root.TryGetDouble(out double d)) return d;
                            return root.GetRawText();
                        case JsonValueKind.True:
                            return true;
                        case JsonValueKind.False:
                            return false;
                        case JsonValueKind.Null:
                            return null;
                        default:
                            return root.Clone();
                    }
                }
            default:
                return node.ToString();
        }
    }

    public static JsonNode? BuildToolChoice(string? api, string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName)) return null;
        if (string.Equals(api, "anthropic-messages", StringComparison.OrdinalIgnoreCase))
        {
            return new JsonObject
            {
                ["type"] = "tool",
                ["name"] = toolName,
            };
        }
        if (string.Equals(api, "openai-completions", StringComparison.OrdinalIgnoreCase)
            || string.Equals(api, "openai-responses", StringComparison.OrdinalIgnoreCase)
            || string.Equals(api, "azure-openai-responses", StringComparison.OrdinalIgnoreCase))
        {
            return new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = toolName },
            };
        }
        // 其他提供方无法可靠强制工具选择，交给模型自行决定是否调用。
        return null;
    }

    public static string? ArgumentsToJson(object? args)
    {
        if (args is null) return null;
        switch (args)
        {
            case JsonNode node:
                return node.ToJsonString();
            case string s:
                return s;
            case JsonElement el:
                return el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();
            default:
                return ToJsonNode(args)?.ToJsonString() ?? args.ToString();
        }
    }

    /// <summary>不依赖反射地把工具调用参数转换为 JsonObject（AOT 友好）。</summary>
    public static JsonObject ToJsonObject(object? args)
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
                if (el.ValueKind == JsonValueKind.Object)
                    return JsonNode.Parse(el.GetRawText()) as JsonObject ?? new JsonObject();
                if (el.ValueKind == JsonValueKind.String)
                    return JsonNode.Parse(string.IsNullOrWhiteSpace(el.GetString()) ? "{}" : el.GetString()!) as JsonObject ?? new JsonObject();
                return new JsonObject();
            default:
                return ToJsonNode(args) as JsonObject ?? new JsonObject();
        }
    }

    static JsonNode? ToJsonNode(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonNode node:
                return node.DeepClone();
            case JsonElement el:
                return JsonNode.Parse(el.GetRawText());
            case string s:
                return JsonValue.Create(s);
            case bool b:
                return JsonValue.Create(b);
            case int i:
                return JsonValue.Create(i);
            case long l:
                return JsonValue.Create(l);
            case double d:
                return JsonValue.Create(d);
            case decimal m:
                return JsonValue.Create(m);
            case float f:
                return JsonValue.Create((double)f);
            case IEnumerable<KeyValuePair<string, object?>> dict:
                var obj = new JsonObject();
                foreach (var kv in dict) obj[kv.Key] = ToJsonNode(kv.Value);
                return obj;
            case System.Collections.IDictionary map:
                var mapObj = new JsonObject();
                foreach (System.Collections.DictionaryEntry entry in map)
                    if (entry.Key is not null) mapObj[entry.Key.ToString() ?? ""] = ToJsonNode(entry.Value);
                return mapObj;
            case System.Collections.IEnumerable list:
                var arr = new JsonArray();
                foreach (var item in list) arr.Add(ToJsonNode(item));
                return arr;
            default:
                return JsonValue.Create(value.ToString());
        }
    }

    public static JsonObject AuditSchema => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["score"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 100, ["description"] = "综合评分 0-100" },
            ["summary"] = new JsonObject { ["type"] = "string", ["description"] = "一句话总评" },
            ["issues"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["dimension"] = new JsonObject { ["type"] = "string" },
                        ["severity"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("critical", "major", "minor", "info") },
                        ["description"] = new JsonObject { ["type"] = "string" },
                        ["suggestion"] = new JsonObject { ["type"] = "string" },
                        ["excerpt"] = new JsonObject { ["type"] = "string" },
                    },
                    ["required"] = new JsonArray("dimension", "severity", "description", "suggestion"),
                },
            },
        },
        ["required"] = new JsonArray("score", "summary", "issues"),
    };

    public static JsonObject MemorySchema => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["summary"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["summary"] = new JsonObject { ["type"] = "string" },
                    ["keyEvents"] = StringArray(),
                    ["characters"] = StringArray(),
                    ["foreshadowing"] = StringArray(),
                    ["endingHook"] = new JsonObject { ["type"] = "string" },
                },
                ["required"] = new JsonArray("summary", "keyEvents", "characters", "foreshadowing", "endingHook"),
            },
            ["characterStates"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["characterName"] = new JsonObject { ["type"] = "string" },
                        ["location"] = new JsonObject { ["type"] = "string" },
                        ["physicalState"] = new JsonObject { ["type"] = "string" },
                        ["mentalState"] = new JsonObject { ["type"] = "string" },
                        ["powerLevel"] = new JsonObject { ["type"] = "string" },
                        ["possessions"] = new JsonObject { ["type"] = "string" },
                        ["relationships"] = new JsonObject { ["type"] = "string" },
                        ["notes"] = new JsonObject { ["type"] = "string" },
                    },
                    ["required"] = new JsonArray("characterName", "location", "physicalState", "mentalState", "powerLevel", "possessions", "relationships", "notes"),
                },
            },
            ["arcMilestones"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["characterName"] = new JsonObject { ["type"] = "string" },
                        ["event"] = new JsonObject { ["type"] = "string" },
                        ["change"] = new JsonObject { ["type"] = "string" },
                    },
                    ["required"] = new JsonArray("characterName", "event", "change"),
                },
            },
            ["characterGrowth"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["characterName"] = new JsonObject { ["type"] = "string" },
                        ["chapterNumber"] = new JsonObject { ["type"] = "integer" },
                        ["type"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("personality", "speech", "behavior", "relationship", "worldview") },
                        ["before"] = new JsonObject { ["type"] = "string" },
                        ["after"] = new JsonObject { ["type"] = "string" },
                        ["evidence"] = new JsonObject { ["type"] = "string" },
                        ["trigger"] = new JsonObject { ["type"] = "string" },
                        ["importance"] = new JsonObject { ["type"] = "integer" },
                    },
                    ["required"] = new JsonArray("characterName", "type", "before", "after", "evidence", "trigger"),
                },
            },
            ["memories"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["type"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("plot", "character", "world", "relationship", "item", "secret", "other") },
                        ["title"] = new JsonObject { ["type"] = "string" },
                        ["content"] = new JsonObject { ["type"] = "string" },
                        ["importance"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("low", "normal", "high", "critical") },
                        ["characters"] = StringArray(),
                        ["tags"] = StringArray(),
                    },
                    ["required"] = new JsonArray("type", "title", "content", "importance", "characters", "tags"),
                },
            },
            ["foreshadowing"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["title"] = new JsonObject { ["type"] = "string" },
                        ["description"] = new JsonObject { ["type"] = "string" },
                        ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("plant", "resolve", "hint") },
                        ["payoff"] = new JsonObject { ["type"] = "string" },
                    },
                    ["required"] = new JsonArray("title", "description", "action", "payoff"),
                },
            },
            ["subplots"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["title"] = new JsonObject { ["type"] = "string" },
                        ["description"] = new JsonObject { ["type"] = "string" },
                        ["line"] = new JsonObject { ["type"] = "string" },
                        ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("start", "advance", "resolve") },
                        ["characters"] = StringArray(),
                    },
                    ["required"] = new JsonArray("title", "description", "line", "action", "characters"),
                },
            },
            ["timeline"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["time"] = new JsonObject { ["type"] = "string" },
                        ["title"] = new JsonObject { ["type"] = "string" },
                        ["description"] = new JsonObject { ["type"] = "string" },
                        ["location"] = new JsonObject { ["type"] = "string" },
                        ["characters"] = StringArray(),
                    },
                    ["required"] = new JsonArray("time", "title", "description", "location", "characters"),
                },
            },
        },
        ["required"] = new JsonArray("summary", "characterStates", "arcMilestones", "memories", "foreshadowing", "subplots", "timeline"),
    };

    static JsonObject StringArray() => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } };

    /// <summary>把工具调用参数解析为字符串（供 UI 卡片显示）。</summary>
    public static string ToolArgumentsText(object? args)
    {
        string? json = ArgumentsToJson(args);
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            var node = JsonNode.Parse(json);
            if (node is JsonObject obj)
            {
                var parts = new List<string>();
                foreach (var kv in obj)
                {
                    string val = kv.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : (kv.Value?.ToJsonString() ?? "");
                    if (val.Length > 60) val = val.Substring(0, 60) + "…";
                    parts.Add($"{kv.Key}={val}");
                    if (parts.Count >= 3) break;
                }
                if (parts.Count > 0) return string.Join(" · ", parts);
            }
        }
        catch
        {
        }
        return json.Length > 120 ? json.Substring(0, 120) + "…" : json;
    }
}
