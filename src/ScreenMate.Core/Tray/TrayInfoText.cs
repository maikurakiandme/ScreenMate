using System.Globalization;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 信息区的通用文案（纯逻辑）。
///
/// <para>百分比格式放在这里而不是「用量」命名空间里：托盘信息区是宿主能力，
/// 任何插件的进度条都要用同一套格式（"43%" / "—"），规则与插件 JS 的 Math.round 对齐。</para>
/// </summary>
public static class TrayInfoText
{
    /// <summary>百分比文本："43%" / "100%" / "—"（没有百分比时）。超过 100% 按 100% 显示。</summary>
    public static string FormatPercent(double? percent) =>
        percent is null
            ? "—"
            : Math.Round(Math.Clamp(percent.Value, 0, 100), MidpointRounding.AwayFromZero)
                .ToString("0", CultureInfo.InvariantCulture) + "%";
}
