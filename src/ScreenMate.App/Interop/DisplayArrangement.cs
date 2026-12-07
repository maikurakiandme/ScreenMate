using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Interop;

/// <summary>
/// 显示布局（CCD）服务：**把副屏在虚拟桌面上挪到与主屏不共享任何一条边**（docs/design/37）。
///
/// <para><b>为什么</b>：硬件光标平面按输出矩形绘制 → 主屏贴边时越过接缝的墨迹会被**副屏**画出来
/// （异缩放下就是「放大的鼠标」）。应用层只有「钳住热点（死区）」和「裁系统光标位图
/// （应用一 <c>SetCursor</c> 就失效）」两个杠杆 → 游戏用私有光标时永远是死区。
/// 接管模式下副屏只显示我们的仪表盘，**它在桌面上的位置没人看得见** →
/// 挪到不共享边的位置 → 碎片物理上不存在，且无需任何内缩（死区为零）。</para>
///
/// <para><b>安全设计</b>：</para>
/// <list type="bullet">
/// <item>应用时<b>不传</b> <c>SDC_SAVE_TO_DATABASE</c> → 属于「临时配置」，
///       用户原布局仍留在数据库里 → <b>重启即恢复</b>；</item>
/// <item>应用前先把原始 path/mode 字节写进还原记录 → 进程崩了也能按字节还原；</item>
/// <item>还原优先按记录，失败则回落到 <c>SDC_APPLY | SDC_USE_DATABASE_CURRENT</c>
///       （MSDN：<i>Return from a temporary mode to the last saved display configuration</i>）。</item>
/// </list>
///
/// <para><b>实现纪律</b>：CCD 的两个数组**一律按字节处理**，不用结构体往返。
/// 本机实测 <c>DISPLAYCONFIG_MODE_INFO</c> 的真实布局是 <b>stride = 64、union 在偏移 16</b>
/// （SDK 头文件是 56 / 8），<c>DISPLAYCONFIG_PATH_INFO</c> 的真实 stride 是 <b>72</b>
/// （结构体封送算出来是 68）。结构体往返会把 <c>position</c> 写到错位置 → 改错屏或直接失败。
/// 这里**自检出布局后只按字节改 position 的两个 int32**，其余原样保留。</para>
/// </summary>
public sealed class DisplayArrangement
{
    private const int ERROR_SUCCESS = 0;

    private static readonly int[] ModeStrideCandidates = { 56, 64, 72 };
    private static readonly int[] ModeUnionOffsetCandidates = { 4, 8, 16 };
    private static readonly int[] PathStrideCandidates = { 68, 72 };

    /// <summary>source 模式里 <c>position</c> 相对 union 的偏移（width/height/pixelFormat 各 4 字节）。</summary>
    private const int SourcePositionOffset = 12;

    private const string RestoreFileName = "seam-restore.bin";

    private readonly string _restorePath;

    public DisplayArrangement(string restoreDirectory)
    {
        _restorePath = Path.Combine(restoreDirectory, RestoreFileName);
    }

    /// <summary>还原记录路径（诊断 / 测试用）。</summary>
    public string RestoreRecordPath => _restorePath;

    /// <summary>是否存在未清理的还原记录（说明上次异常退出时布局还停在「无接缝」状态）。</summary>
    public bool HasRestoreRecord => File.Exists(_restorePath);

    // ---------------------------------------------------------------- 应用

    /// <summary>
    /// 把 <paramref name="secondaryId"/> 对应的那块屏挪到 <paramref name="target"/>。
    /// </summary>
    /// <param name="secondaryRect">该屏当前矩形（用于按位置找到它的 source 模式）。</param>
    /// <param name="target">目标矩形（只改 y；x 原样保留）。</param>
    /// <param name="applied">应用后系统实际的矩形（Windows 可能微调，例如把缝吸掉）。</param>
    /// <param name="log">日志回调。</param>
    /// <returns>是否成功。</returns>
    public bool TryMoveSource(
        ScreenRect secondaryRect,
        ScreenRect target,
        out ScreenRect applied,
        Action<string>? log = null)
    {
        applied = secondaryRect;

        using var snapshot = CcdSnapshot.Capture(log);
        if (snapshot is null)
        {
            log?.Invoke("[布局] 读不到当前显示配置 → 不做任何改动。");
            return false;
        }

        var mode = snapshot.SourceModes.FirstOrDefault(m => m.X == secondaryRect.X && m.Y == secondaryRect.Y);
        if (mode is null)
        {
            log?.Invoke($"[布局] 找不到与矩形 ({secondaryRect}) 对应的 source 模式 → 不做任何改动。");
            return false;
        }

        if (!SaveRestoreRecord(snapshot, log))
        {
            log?.Invoke("[布局] 写还原记录失败 → 不做任何改动（宁可不动也不能把用户布局弄丢）。");
            return false;
        }

        var work = snapshot.CloneModeBuffer();
        try
        {
            var offset = (mode.Index * snapshot.ModeStride) + snapshot.ModeUnionOffset + SourcePositionOffset;
            WriteInt32(work, offset, target.X);
            WriteInt32(work, offset + 4, target.Y);

            // 故意不传 SDC_SAVE_TO_DATABASE：临时配置 → 用户原布局仍在数据库里。
            var rc = SetDisplayConfigRaw(
                (uint)snapshot.PathCount,
                snapshot.PathBuffer,
                (uint)snapshot.ModeCount,
                work,
                NativeMethods.SDC_APPLY | NativeMethods.SDC_USE_SUPPLIED_DISPLAY_CONFIG);

            log?.Invoke($"[布局] 挪动 source 模式 idx={mode.Index}：({secondaryRect}) → ({target}) rc={rc}");
            if (rc != ERROR_SUCCESS)
            {
                return false;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(work);
        }

        applied = ReadActualRect(secondaryRect, target);
        return true;
    }

    /// <summary>应用后读回系统实际给出的矩形（Windows 可能把缝吸掉 → 与请求值不同）。</summary>
    private static ScreenRect ReadActualRect(ScreenRect before, ScreenRect requested)
    {
        var topology = new Win32DisplayTopology();
        var match = topology.Screens
            .Where(s => !s.IsPrimary && s.Rect.Width == before.Width && s.Rect.Height == before.Height)
            .OrderBy(s => Math.Abs(s.Rect.X - requested.X) + Math.Abs(s.Rect.Y - requested.Y))
            .FirstOrDefault();

        return match?.Rect ?? requested;
    }

    // ---------------------------------------------------------------- 还原

    /// <summary>
    /// 还原用户原本的显示布局。优先按还原记录（字节级），失败则回落到数据库。
    /// </summary>
    public bool Restore(Action<string>? log = null)
    {
        var ok = false;

        if (File.Exists(_restorePath))
        {
            ok = RestoreFromRecord(log);
        }

        if (!ok)
        {
            log?.Invoke("[布局] 回落到「数据库里最后一次保存的配置」（SDC_USE_DATABASE_CURRENT）。");
            var rc = SetDisplayConfigRaw(
                0,
                IntPtr.Zero,
                0,
                IntPtr.Zero,
                NativeMethods.SDC_APPLY | NativeMethods.SDC_USE_DATABASE_CURRENT);
            ok = rc == ERROR_SUCCESS;
            log?.Invoke($"[布局] 数据库还原 rc={rc}");
        }

        if (ok)
        {
            TryDeleteRecord();
        }

        return ok;
    }

    /// <summary>启动时调用：上次异常退出留下的还原记录 → 先还原再继续。</summary>
    public bool RestoreIfRecordExists(Action<string>? log = null)
    {
        if (!HasRestoreRecord)
        {
            return false;
        }

        log?.Invoke($"[布局] 发现上次遗留的还原记录（{_restorePath}）→ 先把显示布局还原。");
        return Restore(log);
    }

    private bool RestoreFromRecord(Action<string>? log)
    {
        try
        {
            var bytes = File.ReadAllBytes(_restorePath);
            if (bytes.Length < 16)
            {
                log?.Invoke("[布局] 还原记录损坏（太短）→ 回落数据库。");
                return false;
            }

            var pathCount = BitConverter.ToInt32(bytes, 0);
            var pathStride = BitConverter.ToInt32(bytes, 4);
            var modeCount = BitConverter.ToInt32(bytes, 8);
            var modeStride = BitConverter.ToInt32(bytes, 12);

            var expected = 16 + (pathCount * pathStride) + (modeCount * modeStride);
            if (bytes.Length != expected || pathCount <= 0 || modeCount <= 0)
            {
                log?.Invoke($"[布局] 还原记录长度不符（{bytes.Length} ≠ {expected}）→ 回落数据库。");
                return false;
            }

            var pathBuffer = Marshal.AllocHGlobal(pathCount * pathStride);
            var modeBuffer = Marshal.AllocHGlobal(modeCount * modeStride);
            try
            {
                Marshal.Copy(bytes, 16, pathBuffer, pathCount * pathStride);
                Marshal.Copy(bytes, 16 + (pathCount * pathStride), modeBuffer, modeCount * modeStride);

                var rc = SetDisplayConfigRaw(
                    (uint)pathCount,
                    pathBuffer,
                    (uint)modeCount,
                    modeBuffer,
                    NativeMethods.SDC_APPLY | NativeMethods.SDC_USE_SUPPLIED_DISPLAY_CONFIG);

                log?.Invoke($"[布局] 按还原记录应用 rc={rc}");
                return rc == ERROR_SUCCESS;
            }
            finally
            {
                Marshal.FreeHGlobal(pathBuffer);
                Marshal.FreeHGlobal(modeBuffer);
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[布局] 读还原记录失败：{ex.Message} → 回落数据库。");
            return false;
        }
    }

    private bool SaveRestoreRecord(CcdSnapshot snapshot, Action<string>? log)
    {
        try
        {
            var pathBytes = snapshot.PathCount * snapshot.PathStride;
            var modeBytes = snapshot.ModeCount * snapshot.ModeStride;
            var buffer = new byte[16 + pathBytes + modeBytes];

            BitConverter.GetBytes(snapshot.PathCount).CopyTo(buffer, 0);
            BitConverter.GetBytes(snapshot.PathStride).CopyTo(buffer, 4);
            BitConverter.GetBytes(snapshot.ModeCount).CopyTo(buffer, 8);
            BitConverter.GetBytes(snapshot.ModeStride).CopyTo(buffer, 12);

            Marshal.Copy(snapshot.PathBuffer, buffer, 16, pathBytes);
            Marshal.Copy(snapshot.ModeBuffer, buffer, 16 + pathBytes, modeBytes);

            Directory.CreateDirectory(Path.GetDirectoryName(_restorePath)!);
            File.WriteAllBytes(_restorePath, buffer);
            log?.Invoke($"[布局] 还原记录已写入：{_restorePath}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[布局] 写还原记录失败：{ex.Message}");
            return false;
        }
    }

    private void TryDeleteRecord()
    {
        try
        {
            if (File.Exists(_restorePath))
            {
                File.Delete(_restorePath);
            }
        }
        catch (Exception)
        {
            // 删不掉没关系：下次启动会再还原一次（内容相同，幂等）。
        }
    }

    // ---------------------------------------------------------------- 快照

    /// <summary>一次 CCD 读取的结果（原始字节 + 自检出来的布局）。</summary>
    internal sealed class CcdSnapshot : IDisposable
    {
        public IntPtr PathBuffer { get; private set; }

        public IntPtr ModeBuffer { get; private set; }

        public int PathCount { get; private set; }

        public int ModeCount { get; private set; }

        public int PathStride { get; private set; }

        public int ModeStride { get; private set; }

        public int ModeUnionOffset { get; private set; }

        public List<SourceModeInfo> SourceModes { get; private set; } = new();

        public static CcdSnapshot? Capture(Action<string>? log)
        {
            var rc = NativeMethods.GetDisplayConfigBufferSizes(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                out var pathCount,
                out var modeCount);

            if (rc != ERROR_SUCCESS)
            {
                log?.Invoke($"[布局] GetDisplayConfigBufferSizes 失败 rc={rc}");
                return null;
            }

            // 多分配一截：stride 未知时防止写越界。
            var pathBuffer = Marshal.AllocHGlobal((int)pathCount * 96);
            var modeBuffer = Marshal.AllocHGlobal((int)modeCount * 128);

            var snapshot = new CcdSnapshot
            {
                PathBuffer = pathBuffer,
                ModeBuffer = modeBuffer,
                PathCount = (int)pathCount,
                ModeCount = (int)modeCount,
            };

            var numPaths = pathCount;
            var numModes = modeCount;
            rc = QueryDisplayConfigRaw(
                NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                ref numPaths,
                pathBuffer,
                ref numModes,
                modeBuffer,
                IntPtr.Zero);

            if (rc != ERROR_SUCCESS)
            {
                log?.Invoke($"[布局] QueryDisplayConfig 失败 rc={rc}");
                snapshot.Dispose();
                return null;
            }

            snapshot.PathCount = (int)numPaths;
            snapshot.ModeCount = (int)numModes;

            if (!snapshot.DetectModeLayout(new Win32DisplayTopology(), log)
                || !snapshot.DetectPathStride(log))
            {
                snapshot.Dispose();
                return null;
            }

            return snapshot;
        }

        public IntPtr CloneModeBuffer()
        {
            var length = ModeCount * ModeStride;
            var clone = Marshal.AllocHGlobal(length);
            for (var i = 0; i < length; i++)
            {
                Marshal.WriteByte(clone, i, Marshal.ReadByte(ModeBuffer, i));
            }

            return clone;
        }

        /// <summary>
        /// 自检 <c>DISPLAYCONFIG_MODE_INFO</c> 的元素大小与 union 偏移。
        /// 判据：解析出的 source 模式集合 == <c>EnumDisplayMonitors</c> 的矩形集合（尺寸 + 位置），
        /// 且 target 模式的 activeSize 与某块显示器的尺寸一致。
        /// </summary>
        private bool DetectModeLayout(Win32DisplayTopology topology, Action<string>? log)
        {
            var expectedRects = topology.Screens
                .Select(s => (s.Rect.Width, s.Rect.Height, s.Rect.X, s.Rect.Y))
                .ToHashSet();

            var expectedSizes = topology.Screens
                .Select(s => (s.Rect.Width, s.Rect.Height))
                .ToHashSet();

            foreach (var stride in ModeStrideCandidates)
            {
                foreach (var unionOffset in ModeUnionOffsetCandidates)
                {
                    var parsed = ReadSourceModes(stride, unionOffset);
                    if (parsed.Count == 0)
                    {
                        continue;
                    }

                    var rects = parsed.Select(m => (m.Width, m.Height, m.X, m.Y)).ToHashSet();
                    if (!rects.SetEquals(expectedRects))
                    {
                        continue;
                    }

                    var activeSizes = ReadTargetActiveSizes(stride, unionOffset);
                    if (activeSizes.Count == 0 || !activeSizes.All(expectedSizes.Contains))
                    {
                        continue;
                    }

                    ModeStride = stride;
                    ModeUnionOffset = unionOffset;
                    SourceModes = parsed;
                    return true;
                }
            }

            log?.Invoke("[布局] ⚠ 无法确定 DISPLAYCONFIG_MODE_INFO 的布局（stride × unionOffset 全不匹配）。");
            return false;
        }

        /// <summary>
        /// 自检 <c>DISPLAYCONFIG_PATH_INFO</c> 的 stride。
        /// 判据：每条路径引用的 source 模式索引必须指向 SOURCE 类型、target 模式索引必须指向 TARGET 类型，
        /// 且被引用的 source 模式集合 == 全部 source 模式。
        /// </summary>
        private bool DetectPathStride(Action<string>? log)
        {
            foreach (var stride in PathStrideCandidates)
            {
                var referenced = new HashSet<int>();
                var ok = true;

                for (var i = 0; i < PathCount && ok; i++)
                {
                    var baseOffset = i * stride;
                    var sourceIdx = (int)(ReadUInt32(PathBuffer, baseOffset + 12) & 0xFFFF);
                    var targetIdx = (int)(ReadUInt32(PathBuffer, baseOffset + 32) >> 16);

                    if (sourceIdx >= ModeCount || targetIdx >= ModeCount)
                    {
                        ok = false;
                        break;
                    }

                    if (ReadUInt32(ModeBuffer, sourceIdx * ModeStride) != NativeMethods.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE
                        || ReadUInt32(ModeBuffer, targetIdx * ModeStride) != NativeMethods.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
                    {
                        ok = false;
                        break;
                    }

                    referenced.Add(sourceIdx);
                }

                if (ok && referenced.SetEquals(SourceModes.Select(m => m.Index)))
                {
                    PathStride = stride;
                    return true;
                }
            }

            log?.Invoke("[布局] ⚠ 无法确定 DISPLAYCONFIG_PATH_INFO 的 stride（68 / 72 都不自洽）。");
            return false;
        }

        private List<SourceModeInfo> ReadSourceModes(int stride, int unionOffset)
        {
            var result = new List<SourceModeInfo>();
            for (var i = 0; i < ModeCount; i++)
            {
                var baseOffset = i * stride;
                if (ReadUInt32(ModeBuffer, baseOffset) != NativeMethods.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                {
                    continue;
                }

                var union = baseOffset + unionOffset;
                result.Add(new SourceModeInfo(
                    i,
                    (int)ReadUInt32(ModeBuffer, union),
                    (int)ReadUInt32(ModeBuffer, union + 4),
                    ReadUInt32(ModeBuffer, union + 8),
                    ReadInt32(ModeBuffer, union + SourcePositionOffset),
                    ReadInt32(ModeBuffer, union + SourcePositionOffset + 4)));
            }

            return result;
        }

        private List<(int Width, int Height)> ReadTargetActiveSizes(int stride, int unionOffset)
        {
            var result = new List<(int, int)>();
            for (var i = 0; i < ModeCount; i++)
            {
                var baseOffset = i * stride;
                if (ReadUInt32(ModeBuffer, baseOffset) != NativeMethods.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
                {
                    continue;
                }

                // DISPLAYCONFIG_VIDEO_SIGNAL_INFO：pixelRate(8) hSync(8) vSync(8) activeSize(8) totalSize(8) …
                var union = baseOffset + unionOffset;
                result.Add(((int)ReadUInt32(ModeBuffer, union + 24), (int)ReadUInt32(ModeBuffer, union + 28)));
            }

            return result;
        }

        public void Dispose()
        {
            if (PathBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(PathBuffer);
                PathBuffer = IntPtr.Zero;
            }

            if (ModeBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(ModeBuffer);
                ModeBuffer = IntPtr.Zero;
            }
        }
    }

    internal sealed record SourceModeInfo(int Index, int Width, int Height, uint PixelFormat, int X, int Y);

    // ---------------------------------------------------------------- 字节工具

    internal static uint ReadUInt32(IntPtr buffer, int offset)
        => (uint)(Marshal.ReadByte(buffer, offset)
            | (Marshal.ReadByte(buffer, offset + 1) << 8)
            | (Marshal.ReadByte(buffer, offset + 2) << 16)
            | (Marshal.ReadByte(buffer, offset + 3) << 24));

    internal static int ReadInt32(IntPtr buffer, int offset) => unchecked((int)ReadUInt32(buffer, offset));

    internal static void WriteInt32(IntPtr buffer, int offset, int value)
    {
        Marshal.WriteByte(buffer, offset, (byte)value);
        Marshal.WriteByte(buffer, offset + 1, (byte)(value >> 8));
        Marshal.WriteByte(buffer, offset + 2, (byte)(value >> 16));
        Marshal.WriteByte(buffer, offset + 3, (byte)(value >> 24));
    }

    // ---------------------------------------------------------------- 原始入口

    [DllImport("user32.dll", EntryPoint = "QueryDisplayConfig")]
    private static extern int QueryDisplayConfigRaw(
        uint flags,
        ref uint numPathArrayElements,
        IntPtr pathArray,
        ref uint numModeInfoArrayElements,
        IntPtr modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll", EntryPoint = "SetDisplayConfig")]
    private static extern int SetDisplayConfigRaw(
        uint numPathArrayElements,
        IntPtr pathArray,
        uint numModeInfoArrayElements,
        IntPtr modeInfoArray,
        uint flags);
}
