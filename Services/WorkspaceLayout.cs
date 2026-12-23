using System.Collections.Generic;

namespace NovelAgent.Services;

/// <summary>创作台三栏宽度（百分比）的布局状态与持久化。</summary>
public sealed class WorkspaceLayout
{
    readonly AppConfigStore _config;
    readonly double[] _sizes = { 13d, 51d, 36d };
    bool _dragging;

    public WorkspaceLayout(AppConfigStore config)
    {
        _config = config;
        var saved = config.Config.WorkspaceSizes;
        if (saved is { Count: 3 })
        {
            for (int i = 0; i < 3; i++) _sizes[i] = saved[i];
        }
    }

    public double SidebarSize => _sizes[0];
    public double MiddleSize => _sizes[1];
    public double ChatSize => _sizes[2];

    public void Resize(int index, double size)
    {
        if (index < 0 || index >= _sizes.Length || size <= 0) return;
        _sizes[index] = size;
        if (!_dragging) Save();
    }

    public void SetDragging(bool dragging)
    {
        _dragging = dragging;
        if (!dragging) Save();
    }

    void Save() => _config.Update(c => c.WorkspaceSizes = new List<double>(_sizes));
}
