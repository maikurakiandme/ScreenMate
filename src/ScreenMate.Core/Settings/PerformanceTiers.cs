namespace ScreenMate.Core.Settings;

/// <summary>
/// 副屏渲染的性能档位（docs/research/10-scale-to-100-plugins.md）。
///
/// <para>档位决定：同时运行的动画卡片数上限、是否启用光效层、是否烘焙背景模糊。
/// 定档之后由页面自己执行预算（宿主只把档位推给页面）。</para>
/// </summary>
public static class PerformanceTiers
{
    /// <summary>性能优先：更多动画卡片同时运行（上限 16），光效与模糊都开。</summary>
    public const string Performance = "performance";

    /// <summary>平衡（默认）：同时动画卡片上限 6，光效与模糊都开。</summary>
    public const string Balanced = "balanced";

    /// <summary>省电：暂停全部动画与光效，关闭背景模糊（半透明纯色）。</summary>
    public const string Saver = "saver";

    /// <summary>全部档位（按设置页显示顺序）。</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Performance, Balanced, Saver };

    /// <summary>归一化：未知值（手改 settings.json 写坏）一律回落到平衡。</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Balanced;
        }

        var lowered = value.Trim().ToLowerInvariant();
        return All.Contains(lowered) ? lowered : Balanced;
    }
}
