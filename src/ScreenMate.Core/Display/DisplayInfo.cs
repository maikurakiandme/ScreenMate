namespace ScreenMate.Core.Display;

/// <summary>
/// 一块显示器的身份信息。
/// Id = Win32 设备名（如 \\.\DISPLAY2），跨分辨率变化稳定；Name = 友好描述（显示器型号）。
/// </summary>
/// <param name="Dpi">该显示器的缩放 DPI（默认 96 = 100%）；算光标图像尺寸时要用。</param>
public sealed record DisplayInfo(string Id, string Name, ScreenRect Rect, bool IsPrimary, int Dpi = 96)
{
    /// <summary>给人看的名称（描述为空时回退到 id）。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;

    /// <summary>下拉框里的文本：名称 + 分辨率。id 作为 Tag 用。</summary>
    public string Label => $"{DisplayName}（{Rect.Width}x{Rect.Height}）";
}
