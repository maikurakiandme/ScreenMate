namespace ScreenMate.Core.Themes;

/// <summary>窗口材质。</summary>
public enum WindowBackdropKind
{
    /// <summary>无材质（实心表面）。</summary>
    None,

    /// <summary>Mica（主窗口材质：桌面壁纸的模糊 + 主题色着色）。</summary>
    Mica,

    /// <summary>Acrylic（弹出层材质，更透、更模糊）。</summary>
    Acrylic,
}

/// <summary>
/// 窗口材质的应用计划（纯逻辑，可单测）。
///
/// <para><b>为什么要有计划这一层</b>：「能不能用 Mica」「用哪种材质」「要不要把表面变半透明」
/// 是三个独立的判断，第一个取决于系统版本（Win11 22H2 才有）、后两个取决于主题。
/// 写成纯函数 → 版本判断与降级路径有回归网，而不是散在 UI 代码里的 if。</para>
/// </summary>
/// <param name="Kind">材质类型。</param>
/// <param name="DwmBackdropValue">传给 <c>DWMWA_SYSTEMBACKDROP_TYPE</c> 的值。</param>
/// <param name="CornerPreference">传给 <c>DWMWA_WINDOW_CORNER_PREFERENCE</c> 的值。</param>
/// <param name="UseImmersiveDarkMode">是否把标题栏切成深色。</param>
/// <param name="TranslucentSurface">是否把窗口表面变半透明（材质要透出来才看得见）。</param>
public sealed record WindowBackdropPlan(
    WindowBackdropKind Kind,
    int DwmBackdropValue,
    int CornerPreference,
    bool UseImmersiveDarkMode,
    bool TranslucentSurface);

/// <summary>窗口材质的计划与常量（docs/design/38 §七）。</summary>
public static class ThemeBackdrop
{
    /// <summary>支持 DWM backdrop 的最低系统版本（Win11 22H2）。</summary>
    public const int MinimumBuild = 22621;

    /// <summary><c>DWMWA_USE_IMMERSIVE_DARK_MODE</c>。</summary>
    public const int DwmUseImmersiveDarkMode = 20;

    /// <summary><c>DWMWA_WINDOW_CORNER_PREFERENCE</c>。</summary>
    public const int DwmWindowCornerPreference = 33;

    /// <summary><c>DWMWA_SYSTEMBACKDROP_TYPE</c>。</summary>
    public const int DwmSystemBackdropType = 38;

    /// <summary>材质：自动（交给系统决定）。</summary>
    public const int BackdropAuto = 0;

    /// <summary>材质：无。</summary>
    public const int BackdropNone = 1;

    /// <summary>材质：Mica（主窗口）。</summary>
    public const int BackdropMica = 2;

    /// <summary>材质：Acrylic（弹出层）。</summary>
    public const int BackdropAcrylic = 3;

    /// <summary>圆角：默认。</summary>
    public const int CornerDefault = 0;

    /// <summary>圆角：不要圆角。</summary>
    public const int CornerDoNotRound = 1;

    /// <summary>圆角：偏好圆角（Win11 默认的小圆角）。</summary>
    public const int CornerPreferRounded = 2;

    /// <summary>圆角：偏好大圆角（贴靠屏幕时用）。</summary>
    public const int CornerPreferRound = 3;

    /// <summary>系统是不是支持 DWM backdrop。</summary>
    /// <param name="osBuild">系统版本号（build）。</param>
    /// <returns>支不支持。</returns>
    public static bool IsSupported(int osBuild) => osBuild >= MinimumBuild;

    /// <summary>
    /// 算出窗口材质的应用计划。
    /// </summary>
    /// <param name="osBuild">系统版本号（build）。</param>
    /// <param name="dark">当前是不是深色主题（决定标题栏要不要切成深色）。</param>
    /// <param name="kind">想要的材质（默认 Mica）。</param>
    /// <returns>计划。</returns>
    public static WindowBackdropPlan Plan(int osBuild, bool dark, WindowBackdropKind kind = WindowBackdropKind.Mica)
    {
        if (!IsSupported(osBuild))
        {
            // 老系统：实心表面 + 系统默认圆角。
            // **不要**把表面变半透明 —— 没有 backdrop 时半透明只会露出一片灰底。
            return new WindowBackdropPlan(WindowBackdropKind.None, BackdropNone, CornerDefault, dark, false);
        }

        var value = kind switch
        {
            WindowBackdropKind.Acrylic => BackdropAcrylic,
            WindowBackdropKind.None => BackdropNone,
            _ => BackdropMica,
        };

        return new WindowBackdropPlan(
            kind,
            value,
            CornerPreferRounded,
            dark,
            kind != WindowBackdropKind.None);
    }
}
