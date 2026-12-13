using System;
using System.Windows;

namespace ScreenMate.App.Windows;

/// <summary>
/// 环境类错误（如 WebView2 缺失）的人话提示弹窗（2026-12-13 从组合根抽出）。
/// 「只弹一次」的节流留在组合根（App.ShowEnvironmentError）。
/// </summary>
public static class EnvironmentErrorDialog
{
    /// <param name="detail">错误细节。</param>
    /// <param name="logDirectory">日志目录（告诉用户去哪看详情）。</param>
    public static void Show(string detail, string? logDirectory)
    {
        if (detail.Contains("WebView2", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                "副屏内容需要 Microsoft Edge WebView2 运行时，本机似乎没有安装。\n\n"
                + "请到官方下载页安装后重新打开 ScreenMate：\n"
                + "https://developer.microsoft.com/microsoft-edge/webview2/",
                "ScreenMate：缺少运行时",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        MessageBox.Show(
            $"ScreenMate 启动失败：\n{detail}\n\n日志目录：{logDirectory}",
            "ScreenMate",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }
}
