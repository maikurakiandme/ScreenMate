using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 接缝裁剪执行器：把**系统光标槽位**里的位图换成「接缝侧已裁透明」的变体。
///
/// <para><b>为什么裁位图</b>：硬件光标平面（MPO）画在哪应用管不了，但它画什么
/// 由系统光标位图决定 —— 位图在接缝侧透明，平面无内容可画，碎片物理上不存在
/// （docs/design/21）。不用隐藏系统光标、不用自绘、不用抢输入。</para>
///
/// <para><b>四个真机踩出来的坑</b>：
/// ① <c>SetSystemCursor</c> 会**销毁传入的句柄** → 保存原始光标必须先复制（<c>CopyIcon</c>；
///    注意 <c>CopyCursor</c> 在 user32.dll 里**没有导出**，调了就抛异常——历史实验全毁在这上面）；
/// ② 每次 <c>CopyIcon</c>/<c>CreateIconIndirect</c> 都是新句柄 → 用完该销毁的销毁，
///    否则反复进出接缝会泄漏句柄 → 资源耗尽崩溃；
/// ③ 替换**可能不生效**（GPU 硬件平面 / 系统槽位语义因机器而异）→ 每次替换后
///    **读回校验**（重新读槽位位图、核对墨迹深度），校验不过就报 <see cref="SeamClipResult.Failed"/>，
///    调用方退回保守模式 —— 绝不「以为换好了」而裸奔；
/// ④ 替换到硬件平面有**传播延迟**（帧级）→ <see cref="SafeDepth"/> 在传播窗口内
///    按「可能还在画的那几张图」取最大，位置兜底内缩盖住整个窗口。</para>
///
/// <para><b>崩溃安全</b>：全局光标资源被换掉后进程崩溃 = 用户光标永久残缺。
/// 所以第一次替换之前必须拉起 <see cref="CursorGuard"/> 看门狗
/// （它在主进程死后用 <c>SPI_SETCURSORS</c> 一键重置全部系统光标）。</para>
/// </summary>
public sealed class CursorSlotSwapper : ISeamClipper, IDisposable
{
    /// <summary>标准系统光标在 96 DPI 下的边长（箭头 32×32）。</summary>
    private const int StandardCursorSize = 32;

    /// <summary>
    /// 替换传播窗口：替换后这么多毫秒内，屏幕上可能还画着旧图。
    /// 2 帧（60Hz）：硬件平面的光标图像更新是帧级的；窗口内按「取最大墨迹」兜底。
    /// </summary>
    private static readonly TimeSpan PropagationWindow = TimeSpan.FromMilliseconds(32);

    private readonly Action<string>? _log;
    private readonly object _gate = new();

    /// <summary>槽位原始光标句柄（快照；还原时拷贝一份交给 SetSystemCursor）。</summary>
    private readonly Dictionary<uint, IntPtr> _originals = new();

    /// <summary>共享句柄 → 槽位 id 的反查表（快照时建好，tick 里不再逐个 LoadCursor）。</summary>
    private readonly Dictionary<IntPtr, uint> _slotByHandle = new();

    /// <summary>传播窗口内「可能还在画」的旧图墨迹（换图前的深度）。</summary>
    private readonly Queue<(DateTime Time, CursorClipDepth Before)> _recentSwaps = new();

    private bool _snapshotted;
    private bool _guardReady;
    private bool _disposed;
    private int _primaryDpi = CursorBoundary.DefaultDpi;

    // 当前替换状态（任意时刻至多一个槽位被换成变体，形状一变就先还原）。
    private bool _clipping;
    private uint _appliedSlot;
    private IntPtr _appliedHandle;

    /// <summary>
    /// 替换后**系统槽位里挂着的那个句柄**（系统自己的副本）。
    ///
    /// <para><b>为什么必须记住它</b>（2026-12-06 真机日志抓到的 bug）：
    /// 我们把裁剪变体装进系统槽位后，系统对外返回的光标句柄就变成了**我们这个变体的副本**
    /// —— 它是个私有 HCURSOR，**不在系统槽位表里**。若把它当成「形状变了」→ 下一 tick 就
    /// <c>RestoreCore()</c> 还原 → 再装 → **每 16ms 自我撤销一次**：裁剪只在一半时间里生效，
    /// 另一半时间引擎认为「裁不动」→ 退回保守内缩 → 接缝处出现「一个鼠标宽」的死区。</para>
    /// </summary>
    private IntPtr _appliedSystemHandle;
    private CursorClipDepth _appliedDepth = CursorClipDepth.None;

    // 位图缓存：光标句柄的图是不可变的，同句柄换深度时不用重读。
    private IntPtr _cachedHandle;
    private CursorImage? _cachedImage;

    public CursorSlotSwapper(Action<string>? log = null) => _log = log;

    /// <inheritdoc />
    public bool IsSupported { get; private set; }

    /// <inheritdoc />
    public bool IsClipping
    {
        get { lock (_gate) { return _clipping; } }
    }

    /// <inheritdoc />
    public CursorClipDepth SafeDepth
    {
        get
        {
            lock (_gate)
            {
                // 当前正在画的图 + 传播窗口内还没换完的旧图，取最大（-1 = 原图 = 全墨迹）。
                var safe = _clipping ? _appliedDepth : CursorClipDepth.None;
                var now = DateTime.UtcNow;
                foreach (var (time, before) in _recentSwaps)
                {
                    if (now - time < PropagationWindow)
                    {
                        safe = MaxDepth(safe, before);
                    }
                }

                return safe;
            }
        }
    }

    /// <inheritdoc />
    public void Prepare(int primaryDpi)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _primaryDpi = primaryDpi > 0 ? primaryDpi : CursorBoundary.DefaultDpi;

            // 看门狗必须在**第一次替换之前**就位：全局光标被换掉后进程崩了，
            // 没人恢复 = 用户光标永久残缺。拉子进程要几十毫秒，放在接管路径上会迟到。
            if (!_guardReady)
            {
                _guardReady = CursorGuard.Start(Environment.ProcessId, _log);
                if (!_guardReady)
                {
                    _log?.Invoke("光标看门狗拉不起来 → 不替换系统光标（退回保守模式）。");
                    IsSupported = false;
                    return;
                }
            }

            if (!SnapshotOriginals())
            {
                IsSupported = false;
                return;
            }

            IsSupported = true;
        }
    }

    /// <inheritdoc />
    public SeamClipResult TryApply(CursorClipDepth depth)
    {
        lock (_gate)
        {
            if (_disposed || !IsSupported)
            {
                return SeamClipResult.Failed;
            }

            var handle = SystemCursorReader.GetCurrentHandle();

            // **我们自己的裁剪变体**在系统里也是一个「私有句柄」（不在槽位表里）。
            // 必须先认出它，否则会被当成「形状变了」→ 每 tick 自我撤销 → 裁剪只剩一半生效。
            var isOwnVariant = _clipping
                && handle != IntPtr.Zero
                && handle == _appliedSystemHandle;

            // 形状变了：先把旧槽还原（任意时刻至多一个槽位持有变体，状态永远清晰）。
            if (_clipping && !isOwnVariant && handle != _appliedHandle)
            {
                RestoreCore();
            }

            if (depth.IsNone)
            {
                if (_clipping)
                {
                    RestoreCore();
                    return SeamClipResult.Applied;
                }

                return SeamClipResult.Unchanged;
            }

            uint slotId;

            // 不是系统槽位的光标（应用自定义光标 / 我们自己装的变体）→ 裁不了，
            // 调用方按全墨迹内缩（局部退化为保守）。
            if (isOwnVariant)
            {
                // 还是我们装着变体的那个槽位 → 继续用它（只是深度变了）。
                slotId = _appliedSlot;
            }
            else if (!_slotByHandle.TryGetValue(handle, out slotId))
            {
                RefreshSlotMap();
                if (!_slotByHandle.TryGetValue(handle, out slotId))
                {
                    return SeamClipResult.ShapeNotClippable;
                }
            }

            if (_clipping && depth.Equals(_appliedDepth) && slotId == _appliedSlot)
            {
                return SeamClipResult.Unchanged;
            }

            // 位图来源：**必须是未裁剪的原始图**。
            // 当前句柄可能已经是「我们自己的裁剪变体」→ 拿它当源会越裁越小 ✗。
            var sourceHandle = isOwnVariant && _originals.TryGetValue(_appliedSlot, out var original)
                ? original
                : handle;

            if (!TryGetImage(sourceHandle, out var image))
            {
                return SeamClipResult.Failed;
            }

            if (!TryBuildVariant(image, depth, out var variant, out var depthRes))
            {
                return SeamClipResult.Failed;
            }

            // SetSystemCursor 会销毁传入句柄：变体句柄交给它消费（失败才自己销毁）。
            var previousDepth = _clipping ? _appliedDepth : CursorClipDepth.None;
            if (!NativeMethods.SetSystemCursor(variant, slotId))
            {
                NativeMethods.DestroyCursor(variant);
                return SeamClipResult.Failed;
            }

            // 读回校验：槽位里必须是我们这张裁过的图（SetSystemCursor 可能静默不生效）。
            if (!Verify(slotId, depthRes))
            {
                _log?.Invoke("接缝裁剪：替换后读回校验失败（槽位里不是裁剪变体）。");
                RestoreCore();
                return SeamClipResult.Failed;
            }

            _clipping = true;
            _appliedSlot = slotId;
            _appliedHandle = handle;
            _appliedDepth = depth;

            // 记下「系统槽位里现在挂着哪个句柄」→ 下一 tick 认得出这是我们自己的变体。
            try
            {
                _appliedSystemHandle = NativeMethods.LoadCursor(IntPtr.Zero, (IntPtr)slotId);
            }
            catch (Exception)
            {
                _appliedSystemHandle = IntPtr.Zero;
            }

            _recentSwaps.Enqueue((DateTime.UtcNow, previousDepth));
            while (_recentSwaps.Count > 8)
            {
                _recentSwaps.Dequeue();
            }

            return SeamClipResult.Applied;
        }
    }

    /// <inheritdoc />
    public void Restore()
    {
        lock (_gate)
        {
            RestoreCore();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            RestoreCore();

            foreach (var handle in _originals.Values)
            {
                if (handle != IntPtr.Zero)
                {
                    NativeMethods.DestroyCursor(handle);
                }
            }

            _originals.Clear();
            _cachedHandle = IntPtr.Zero;
            _cachedImage = null;
            _disposed = true;
        }
    }

    /// <summary>还原被替换的槽位（持有锁的调用方）。</summary>
    private void RestoreCore()
    {
        if (!_clipping)
        {
            return;
        }

        try
        {
            if (_originals.TryGetValue(_appliedSlot, out var original) && original != IntPtr.Zero)
            {
                // SetSystemCursor 消费拷贝，快照本身留着（退出时统一销毁）。
                var copy = NativeMethods.CopyIcon(original);
                if (copy != IntPtr.Zero && !NativeMethods.SetSystemCursor(copy, _appliedSlot))
                {
                    NativeMethods.DestroyCursor(copy);
                }
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"还原系统光标槽位 0x{_appliedSlot:X} 失败：{ex.Message}");
        }

        _clipping = false;
        _appliedHandle = IntPtr.Zero;
        _appliedSystemHandle = IntPtr.Zero;
        _appliedDepth = CursorClipDepth.None;
    }

    /// <summary>快照 12 个系统槽位的原始光标（只做一次；SetSystemCursor 会销毁共享句柄）。</summary>
    private bool SnapshotOriginals()
    {
        if (_snapshotted)
        {
            return true;
        }

        foreach (var id in NativeMethods.SystemCursorIds)
        {
            try
            {
                var shared = NativeMethods.LoadCursor(IntPtr.Zero, (IntPtr)id);
                if (shared == IntPtr.Zero)
                {
                    continue;
                }

                var copy = NativeMethods.CopyIcon(shared);
                if (copy != IntPtr.Zero)
                {
                    _originals[id] = copy;
                    _slotByHandle[shared] = id;
                }
            }
            catch (Exception ex)
            {
                _log?.Invoke($"快照系统光标 0x{id:X} 失败：{ex.Message}");
            }
        }

        if (_originals.Count == 0)
        {
            _log?.Invoke("读不到任何系统光标槽位 → 接缝裁剪不可用（退回保守模式）。");
            return false;
        }

        _snapshotted = true;
        return true;
    }

    /// <summary>重扫共享句柄 → 槽位反查表（SetSystemCursor 后句柄值如果变了，这里跟上）。</summary>
    private void RefreshSlotMap()
    {
        foreach (var id in NativeMethods.SystemCursorIds)
        {
            var shared = NativeMethods.LoadCursor(IntPtr.Zero, (IntPtr)id);
            if (shared != IntPtr.Zero)
            {
                _slotByHandle[shared] = id;
            }
        }
    }

    /// <summary>读光标位图（同句柄走缓存；光标句柄的图不可变）。</summary>
    private bool TryGetImage(IntPtr handle, out CursorImage image)
    {
        image = null!;
        if (handle == _cachedHandle && _cachedImage is not null)
        {
            image = _cachedImage;
            return true;
        }

        CursorImage? read;
        try
        {
            read = SystemCursorReader.Read(handle);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"读取光标位图异常：{ex.Message}");
            return false;
        }

        if (read is null || read.Width <= 0 || read.Height <= 0)
        {
            return false;
        }

        _cachedHandle = handle;
        _cachedImage = read;
        image = read;
        return true;
    }

    /// <summary>
    /// 把裁剪后的像素造成 HCURSOR。
    /// 深度是物理像素；位图可能是 96dpi 资源（画的时候才按屏 DPI 放大）→ 先换算到资源像素，
    /// 保证「画出来的墨迹 ≤ 目标深度 + 1」（取整朝安全方向）。
    /// </summary>
    private bool TryBuildVariant(CursorImage image, CursorClipDepth depth, out IntPtr variant, out CursorClipDepth depthRes)
    {
        variant = IntPtr.Zero;
        depthRes = CursorClipDepth.None;

        var standardSize = StandardCursorSize * _primaryDpi / CursorBoundary.DefaultDpi;
        var alreadyScaled = image.Width >= standardSize;
        var scale = alreadyScaled ? 1 : Math.Max(1, _primaryDpi / CursorBoundary.DefaultDpi);

        depthRes = new CursorClipDepth(
            ToResourceDepth(depth.Right, scale),
            ToResourceDepth(depth.Left, scale),
            ToResourceDepth(depth.Top, scale),
            ToResourceDepth(depth.Bottom, scale));

        if (!CursorBitmapOps.TryClipExtent(
                image.Pixels, image.Width, image.Height, image.HotspotX, image.HotspotY, depthRes, out var clipped))
        {
            return false;
        }

        return TryCreateCursor(clipped, image.Width, image.Height, image.HotspotX, image.HotspotY, out variant);
    }

    /// <summary>物理深度 → 资源像素深度（drawn = ceil((r+1)×scale)−1 ≤ depth+1，取整朝安全方向）。</summary>
    private static int ToResourceDepth(int depth, int scale)
    {
        if (depth < 0)
        {
            return -1;
        }

        if (scale <= 1)
        {
            return depth;
        }

        return Math.Max(0, ((depth + 1) / scale) - 1);
    }

    /// <summary>32bpp 预乘 BGRA 像素 → HCURSOR（AND 掩码 1=透明 + 颜色 DIB）。</summary>
    private static bool TryCreateCursor(byte[] pixels, int width, int height, int hotX, int hotY, out IntPtr cursor)
    {
        cursor = IntPtr.Zero;
        IntPtr maskDib = IntPtr.Zero;
        IntPtr colorDib = IntPtr.Zero;

        try
        {
            var screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                maskDib = CreateDib(screenDc, width, height, 1, out var maskBits);
                colorDib = CreateDib(screenDc, width, height, 32, out var colorBits);
                if (maskDib == IntPtr.Zero || colorDib == IntPtr.Zero || maskBits == IntPtr.Zero || colorBits == IntPtr.Zero)
                {
                    return false;
                }

                // 颜色位图 = 预乘 BGRA（icon 内部存储就是预乘格式）。
                Marshal.Copy(pixels, 0, colorBits, width * height * 4);

                // AND 掩码：1 = 透明（alpha=0 的像素），MSB 优先。
                var stride = ((width + 31) / 32) * 4;
                var mask = new byte[stride * height];
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        if (pixels[(((y * width) + x) * 4) + 3] == 0)
                        {
                            mask[(y * stride) + (x >> 3)] |= (byte)(1 << (7 - (x & 7)));
                        }
                    }
                }

                Marshal.Copy(mask, 0, maskBits, mask.Length);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }

            var iconInfo = new NativeMethods.ICONINFO
            {
                fIcon = false,
                xHotspot = hotX,
                yHotspot = hotY,
                hbmMask = maskDib,
                hbmColor = colorDib,
            };

            cursor = NativeMethods.CreateIconIndirect(ref iconInfo);
            return cursor != IntPtr.Zero;
        }
        catch (Exception)
        {
            // 野句柄/野数据交给 GDI 会吃 AccessViolationException（catch 不住）——
            // 所以这里的失败路径以「句柄先校验、缓冲按尺寸分配」为前提，异常兜底只是最后一道。
            return false;
        }
        finally
        {
            if (maskDib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(maskDib);
            }

            if (colorDib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(colorDib);
            }
        }
    }

    private static IntPtr CreateDib(IntPtr dc, int width, int height, short bitCount, out IntPtr bits)
    {
        var info = new NativeMethods.BITMAPINFO();
        info.bmiHeader.biSize = 40;
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height; // 负数 = 自上而下
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = bitCount;
        info.bmiHeader.biCompression = 0;

        return NativeMethods.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
    }

    /// <summary>读回校验：槽位里的位图墨迹必须 ≤ 我们裁的深度（说明替换真的生效了）。</summary>
    private bool Verify(uint slot, CursorClipDepth depthRes)
    {
        try
        {
            var handle = NativeMethods.LoadCursor(IntPtr.Zero, (IntPtr)slot);
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var image = SystemCursorReader.Read(handle);
            if (image is null)
            {
                return false;
            }

            return WithinDepth(image.InkRight, depthRes.Right)
                && WithinDepth(image.InkLeft, depthRes.Left)
                && WithinDepth(image.InkUp, depthRes.Top)
                && WithinDepth(image.InkDown, depthRes.Bottom);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>墨迹在深度内（-1 = 该方向没裁，不校验；量测有 ±1 噪声，放 1px 容差）。</summary>
    private static bool WithinDepth(int inkExtent, int depth)
        => depth < 0 || inkExtent <= depth + 1;

    /// <summary>两个深度取最大（-1 = 原图 = 全墨迹，是最大值）。</summary>
    private static CursorClipDepth MaxDepth(CursorClipDepth a, CursorClipDepth b)
    {
        if (a.IsNone || b.IsNone)
        {
            return CursorClipDepth.None;
        }

        return new CursorClipDepth(
            Math.Max(a.Right, b.Right),
            Math.Max(a.Left, b.Left),
            Math.Max(a.Top, b.Top),
            Math.Max(a.Bottom, b.Bottom));
    }
}
