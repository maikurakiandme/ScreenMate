namespace ScreenMate.Core.Settings;

/// <summary>网格密度档位（<see cref="LayoutEditorPrefs.Density" /> 的取值，与前端 DENSITY_PRESETS 一一对应）。</summary>
public static class LayoutGridDensities
{
    /// <summary>稀：12 列 × 6 行。</summary>
    public const string Coarse = "coarse";

    /// <summary>标准：24 列 × 12 行（默认）。</summary>
    public const string Normal = "normal";

    /// <summary>密：48 列 × 24 行。</summary>
    public const string Fine = "fine";
}

/// <summary>
/// 布局编辑器辅助偏好：网格底纹显隐 / 吸附开关 / 网格密度
/// （docs/design/23-layout-editor-grid-snap.md）。
///
/// <para>只是编辑期的辅助开关，不进布局数据（<see cref="AppSettings.Layout" /> 仍是比例矩形）。</para>
/// </summary>
public sealed class LayoutEditorPrefs
{
    /// <summary>显示网格底纹（网格线吸附随显隐一起开关）。</summary>
    public bool GridVisible { get; set; } = true;

    /// <summary>吸附总开关（拖动时按住 Shift 可临时关闭）。</summary>
    public bool SnapEnabled { get; set; } = true;

    /// <summary>网格密度档位，取值见 <see cref="LayoutGridDensities" />。</summary>
    public string Density { get; set; } = LayoutGridDensities.Normal;

    /// <summary>密度只认三档，其它值（含空）一律回退标准档。</summary>
    public static string NormalizeDensity(string? value) =>
        value is LayoutGridDensities.Coarse or LayoutGridDensities.Fine
            ? value
            : LayoutGridDensities.Normal;
}
