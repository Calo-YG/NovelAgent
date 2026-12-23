using System;
using System.Linq;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.Shadcn;
using Microsoft.Extensions.DependencyInjection;
using NovelAgent.Components;
using NovelAgent.Services;

namespace NovelAgent;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
            return SelfTest.RunAsync().GetAwaiter().GetResult();
        if (args.Contains("--fulltest", StringComparer.OrdinalIgnoreCase))
            return FullFlowTest.RunAsync().GetAwaiter().GetResult();

        using var provider = StudioServiceCollectionExtensions.BuildStudioProvider();
        var state = provider.GetRequiredService<StudioState>();

        return AwAppBuilder.Create()
#if DEBUG
            .UseDevToolsPanel()
#endif
            .UseShadcnTheme()
            .Run(args, _ => new MainPage(state), window =>
            {
                window.Title = "墨语 · Novel Studio";
                window.Size = new Size(1440, 900);
                window.Icon = TrayIconArt.Create(64);
                // 去掉系统标题栏：窗口顶部由应用自绘的 TopBar 承担标题栏与窗口按钮。
                window.Decorations = WindowDecorations.ExtendClientArea;
            });
    }
}