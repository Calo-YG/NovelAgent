using System;
using AwAUI;
using AwAUI.Graphics;

namespace NovelAgent.Services;

/// <summary>托盘图标像素画：圆角渐变底 + 打开的书页。</summary>
public static class TrayIconArt
{
    public static Bitmap Create(int size = 32)
    {
        int S = Math.Clamp(size, 16, 256);
        var px = new byte[S * S * 4];
        for (int y = 0; y < S; y++)
        {
            for (int x = 0; x < S; x++)
            {
                float fx = (x + 0.5f) * 32f / S;
                float fy = (y + 0.5f) * 32f / S;
                float bg = InRoundedRect(fx, fy, 1f, 1f, 31f, 31f, 7.5f);
                if (bg <= 0f) continue;

                float t = (fy - 1f) / 30f;
                byte r = (byte)(99 + (67 - 99) * t);
                byte g = (byte)(102 + (56 - 102) * t);
                byte b = (byte)(241 + (202 - 241) * t);
                byte cr = r, cg = g, cb = b;

                float page = MathF.Max(
                    InRoundedRect(fx, fy, 6.5f, 9f, 15.2f, 24f, 1.6f),
                    InRoundedRect(fx, fy, 16.8f, 9f, 25.5f, 24f, 1.6f));
                if (page > 0f)
                {
                    cr = (byte)(cr + (255 - cr) * page);
                    cg = (byte)(cg + (255 - cg) * page);
                    cb = (byte)(cb + (255 - cb) * page);
                }

                bool line = InRect(fx, fy, 9f, 13f, 13f, 14.2f)
                    || InRect(fx, fy, 9f, 16.5f, 13f, 17.7f)
                    || InRect(fx, fy, 9f, 20f, 12.2f, 21.2f)
                    || InRect(fx, fy, 19f, 13f, 23f, 14.2f)
                    || InRect(fx, fy, 19f, 16.5f, 23f, 17.7f)
                    || InRect(fx, fy, 19f, 20f, 22.2f, 21.2f);
                if (line && page > 0.5f)
                {
                    cr = r;
                    cg = g;
                    cb = b;
                }

                int i = (y * S + x) * 4;
                px[i] = cr;
                px[i + 1] = cg;
                px[i + 2] = cb;
                px[i + 3] = (byte)(255f * bg);
            }
        }
        return Bitmap.FromRgbaUnpremultiplied(px, new PixelSize(S, S));
    }

    static float InRoundedRect(float x, float y, float x0, float y0, float x1, float y1, float radius)
    {
        float cx = Math.Clamp(x, x0 + radius, x1 - radius);
        float cy = Math.Clamp(y, y0 + radius, y1 - radius);
        float dx = x - cx;
        float dy = y - cy;
        return dx * dx + dy * dy <= radius * radius ? 1f : 0f;
    }

    static bool InRect(float x, float y, float x0, float y0, float x1, float y1)
        => x >= x0 && x <= x1 && y >= y0 && y <= y1;
}
