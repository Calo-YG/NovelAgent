using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>使用 camelCase 命名的泛型字符串枚举转换器（AOT 友好）。</summary>
public sealed class CamelCaseEnumConverter<TEnum> : JsonStringEnumConverter<TEnum> where TEnum : struct, Enum
{
    public CamelCaseEnumConverter() : base(JsonNamingPolicy.CamelCase)
    {
    }
}

public static class JsonUtil
{
    public static readonly JsonSerializerOptions Options;
    public static readonly JsonSerializerOptions CompactOptions;
    static readonly NovelJsonContext FullContext;
    static readonly NovelJsonContext CompactContext;

    static JsonUtil()
    {
        FullContext = CreateContext(writeIndented: true, out Options);
        CompactContext = CreateContext(writeIndented: false, out CompactOptions);
    }

    static NovelJsonContext CreateContext(bool writeIndented, out JsonSerializerOptions options)
    {
        var opts = new JsonSerializerOptions
        {
            WriteIndented = writeIndented,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        opts.Converters.Add(new CamelCaseEnumConverter<LlmProvider>());
        opts.Converters.Add(new CamelCaseEnumConverter<ChapterStatus>());
        opts.Converters.Add(new CamelCaseEnumConverter<AuditSeverity>());
        opts.Converters.Add(new CamelCaseEnumConverter<CharacterRole>());
        opts.Converters.Add(new CamelCaseEnumConverter<CharacterStatus>());
        opts.Converters.Add(new CamelCaseEnumConverter<ArcType>());
        opts.Converters.Add(new CamelCaseEnumConverter<GrowthType>());
        opts.Converters.Add(new CamelCaseEnumConverter<ChatRole>());
        opts.Converters.Add(new CamelCaseEnumConverter<MemoryType>());
        opts.Converters.Add(new CamelCaseEnumConverter<MemoryImportance>());
        opts.Converters.Add(new CamelCaseEnumConverter<ForeshadowingStatus>());
        opts.Converters.Add(new CamelCaseEnumConverter<SubplotStatus>());
        opts.Converters.Add(new CamelCaseEnumConverter<SkillSource>());
        options = opts;
        return new NovelJsonContext(opts);
    }

    static JsonTypeInfo<T> TypeInfo<T>(NovelJsonContext context)
        => context.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
            ?? throw new NotSupportedException($"类型 {typeof(T).Name} 未注册到 NovelJsonContext。");

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, TypeInfo<T>(FullContext));

    public static string SerializeCompact<T>(T value) => JsonSerializer.Serialize(value, TypeInfo<T>(CompactContext));

    public static T? Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;
        try { return JsonSerializer.Deserialize(json, TypeInfo<T>(FullContext)); }
        catch { return default; }
    }

    public static T? ReadFile<T>(string path)
    {
        if (!File.Exists(path)) return default;
        try { return JsonSerializer.Deserialize(File.ReadAllText(path, Encoding.UTF8), TypeInfo<T>(FullContext)); }
        catch { return default; }
    }

    public static void WriteFile<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(value, TypeInfo<T>(FullContext)), new UTF8Encoding(false));
    }

    public static string ExtractJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string s = text.Trim();

        int fenceStart = s.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart >= 0)
        {
            int fenceEnd = s.IndexOf("```", fenceStart + 3, StringComparison.Ordinal);
            if (fenceEnd > fenceStart)
                s = s.Substring(fenceStart + 3, fenceEnd - fenceStart - 3).Trim();
        }

        int open = s.IndexOfAny(new[] { '{', '[' });
        if (open < 0) return s;
        int close = s.LastIndexOfAny(new[] { '}', ']' });
        if (close <= open) return s;
        return s.Substring(open, close - open + 1);
    }

    public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

    public static string NewId(string prefix = "id") => prefix + "_" + Guid.NewGuid().ToString("N").Substring(0, 10);
}
