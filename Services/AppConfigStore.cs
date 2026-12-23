using System;
using System.IO;
using System.Linq;
using NovelAgent.Models;

namespace NovelAgent.Services;

public sealed class AppConfigStore
{
    readonly string _path;
    AppConfig _config = new();

    public AppConfigStore(string? path = null)
    {
        _path = path ?? AppPaths.ConfigFile;
        Load();
    }

    public AppConfig Config => _config;

    public void Load()
    {
        var loaded = JsonUtil.ReadFile<AppConfig>(_path);
        _config = loaded ?? new AppConfig();
        _config.Normalize();
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        JsonUtil.WriteFile(_path, _config);
    }

    public void Update(Action<AppConfig> mutate)
    {
        mutate(_config);
        Save();
    }

    /// <summary>启用指定配置档案并持久化，返回生效的配置。</summary>
    public LlmConfig ActivateProfile(string id)
    {
        var profile = _config.Profiles.FirstOrDefault(p => p.Id == id);
        if (profile is null) return _config.ActiveLlm;
        _config.ActiveProfileId = profile.Id;
        _config.Llm = profile;
        Save();
        return profile;
    }
}
