using System;
using System.Runtime.InteropServices;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 光标可见性探测：屏幕上此刻**有没有光标被画出来**。
///
/// <para><b>为什么需要</b>（docs/design/35）：接管模式里，光标裁剪矩形要按「会越过接缝的墨迹」
/// 内缩。以前内缩量取自**光标形状**——可「形状还在」≠「光标还在」：
/// 游戏 / Unity / 远程桌面这类接管鼠标的应用会隐藏系统光标、自己画十字，
/// 此时屏幕上一个光标像素都没有，却仍被内缩一个鼠标宽 → 主屏接缝处出现死区。</para>
///
/// <para><b>怎么判</b>：<c>GetCursorInfo</c> 的 <c>flags</c> 里 <c>CURSOR_SHOWING</c> 位
/// 表示光标当前可见（隐藏态下该位被清掉、<c>hCursor</c> 为空句柄）。
/// 读不到（API 失败 / 异常）→ <b>保守按可见处理</b>：宁可留死区，也不冒碎片的风险。</para>
///
/// <para>调用开销：一次 <c>GetCursorInfo</c>（微秒级），16ms 轮询里调完全没问题。</para>
/// </summary>
public sealed class CursorVisibilityProbe : ICursorVisibilityProvider
{
    /// <summary>GetCursorInfo 失败时的保守取值（视为可见）。</summary>
    public bool IsCursorVisible
    {
        get
        {
            try
            {
                var info = new NativeMethods.CURSORINFO
                {
                    cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>(),
                };

                if (!NativeMethods.GetCursorInfo(out info))
                {
                    return true;
                }

                return (info.flags & NativeMethods.CURSOR_SHOWING) != 0;
            }
            catch (Exception)
            {
                // 探测失败按「可见」处理：保守（宁可死区也不漏碎片）。
                return true;
            }
        }
    }
}
