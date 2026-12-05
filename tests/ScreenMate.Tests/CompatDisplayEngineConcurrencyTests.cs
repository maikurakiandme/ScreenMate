using System.Collections.Concurrent;
using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.Tests;

/// <summary>
/// 兼容引擎的并发回归网（2026-12-04）。
///
/// <para><b>为什么单独一个文件</b>：这个引擎同时被四个线程调（16ms 硬约束 / 250ms 看门狗 /
/// 过界手势 30ms 轮询 / UI 线程），而它有二十来个可变字段。2026-12-04 之前一个锁都没有 ——
/// 后果类别是「布局编辑或过界手势解锁期间，16ms 循环按旧状态把光标裁回主屏」。
/// 这类问题在真机上极难复现（要刚好撞上那几毫秒），所以用压力测试把「不许发生」钉住。</para>
///
/// <para><b>这三个测试各自钉一件事</b>：
/// ① 并发下写进系统的矩形永远在主屏内、且不抛异常；
/// ② 挂起（解锁 / 编辑布局）期间，任何线程都不会再裁光标 —— 这是用户能感知的那个 bug；
/// ③ 篡改上报在锁外发（回调里重入引擎不会死锁）—— 防止以后有人图省事把回调挪进锁里。</para>
/// </summary>
public class CompatDisplayEngineConcurrencyTests
{
    private static readonly ScreenRect Primary = new(0, 0, 2880, 1800);
    private static readonly ScreenRect Secondary = new(2880, 381, 2560, 1080);

    /// <summary>线程安全的假裁剪器：记录每一次写进系统的矩形，并发下可断言。</summary>
    private sealed class ConcurrentClipper : ICursorClipper
    {
        private readonly object _gate = new();
        private ScreenRect? _current;
        private int _cursorX = 100;
        private int _cursorY = 100;
        private int _clipCalls;
        private int _releaseCalls;
        private int _getCalls;

        /// <summary>模拟「Windows 切前台窗口时把裁剪清掉」：每隔几次读回就返回 null。</summary>
        public bool SimulateExternalClear { get; set; }

        public ConcurrentBag<ScreenRect> Applied { get; } = new();

        public int ClipCalls => Volatile.Read(ref _clipCalls);

        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

        public ScreenRect? Current
        {
            get { lock (_gate) { return _current; } }
        }

        public bool ClipTo(ScreenRect rect)
        {
            Interlocked.Increment(ref _clipCalls);
            Applied.Add(rect);
            lock (_gate)
            {
                _current = rect;
            }

            return true;
        }

        public void Release()
        {
            Interlocked.Increment(ref _releaseCalls);
            lock (_gate)
            {
                _current = null;
            }
        }

        public ScreenRect? GetCurrentClip()
        {
            if (SimulateExternalClear && Interlocked.Increment(ref _getCalls) % 3 == 0)
            {
                // 外部把裁剪清掉了（不回写内部状态，模拟「系统里的裁剪真的没了」）。
                return null;
            }

            lock (_gate)
            {
                return _current;
            }
        }

        public bool TryGetCursorPosition(out int x, out int y)
        {
            lock (_gate)
            {
                x = _cursorX;
                y = _cursorY;
            }

            return true;
        }

        public bool MoveCursorTo(int x, int y)
        {
            lock (_gate)
            {
                _cursorX = x;
                _cursorY = y;
            }

            return true;
        }

        /// <summary>把光标摆到指定位置（模拟用户把鼠标甩到副屏上）。</summary>
        public void PlaceCursor(int x, int y)
        {
            lock (_gate)
            {
                _cursorX = x;
                _cursorY = y;
            }
        }
    }

    private sealed class FakeSurface : ITakeoverSurface
    {
        public Task ShowAsync(ScreenRect target, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task HideAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static CompatDisplayEngine Create(
        ConcurrentClipper clipper,
        Action<string>? onTampered = null,
        List<string>? logs = null)
        => new(
            clipper,
            new FakeSurface(),
            message => logs?.Add(message),
            onTampered);

    private static TakeoverContext Context()
        => new(Primary, Secondary, new[] { new MonitorBounds(Primary, 96), new MonitorBounds(Secondary, 96) }, 96);

    /// <summary>① 并发压力：不抛异常，且写进系统的每个矩形都在主屏内。</summary>
    [Fact]
    public async Task ConcurrentCalls_NeverEscapePrimaryAndNeverThrow()
    {
        var clipper = new ConcurrentClipper { SimulateExternalClear = true };
        var failures = new ConcurrentBag<Exception>();
        var engine = Create(clipper, _ => { }, new List<string>());

        await engine.EnterTakeoverAsync(Context());

        // 四个「线程角色」各跑各的：16ms 硬约束 / 看门狗 / 挂起切换 / 模式切换。
        var workers = new Task[]
        {
            Task.Run(() => RunVoid(4000, () => engine.ContainCursor())),
            Task.Run(() => RunVoid(2000, () => engine.ReassertCursorClip())),
            Task.Run(() => RunIndexed(500, i => engine.SetCursorClipSuspended(i % 2 == 0))),
            Task.Run(() => RunIndexed(200, i => engine.SetConservativeBoundary(i % 2 == 0))),
        };

        await Task.WhenAll(workers);

        Assert.Empty(failures);
        Assert.NotEmpty(clipper.Applied);
        foreach (var rect in clipper.Applied)
        {
            // 主屏内的矩形：裁剪永远不该超出主屏（保守/智能模式下是主屏的子集）。
            Assert.True(
                rect.X >= Primary.X && rect.Y >= Primary.Y
                && rect.Right <= Primary.Right && rect.Bottom <= Primary.Bottom,
                $"裁剪矩形跑出主屏：{rect}（主屏 {Primary}）");
        }

        void RunVoid(int count, Action action)
        {
            for (var i = 0; i < count; i++)
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
            }
        }

        void RunIndexed(int count, Action<int> action)
        {
            for (var i = 0; i < count; i++)
            {
                try
                {
                    action(i);
                }
                catch (Exception ex)
                {
                    failures.Add(ex);
                }
            }
        }
    }

    /// <summary>
    /// ② 挂起期间任何线程都不再裁光标 —— 用户能感知的那个 bug（编辑布局 / 过界手势时鼠标被拉回主屏）。
    /// 这个断言是确定性的：挂起之后没有任何线程会去解除挂起。
    /// </summary>
    [Fact]
    public async Task WhileSuspended_NoThreadReClipsCursor()
    {
        var clipper = new ConcurrentClipper();
        var engine = Create(clipper);

        await engine.EnterTakeoverAsync(Context());
        engine.SetCursorClipSuspended(true);

        var clipCallsBefore = clipper.ClipCalls;
        var releaseCallsBefore = clipper.ReleaseCalls;

        // 光标已经被用户移到副屏上（解锁状态下这是合法的）。
        clipper.PlaceCursor(Secondary.X + 100, Secondary.Y + 100);

        Parallel.For(0, 4000, _ =>
        {
            engine.ContainCursor();
            engine.ReassertCursorClip();
        });

        Assert.Equal(clipCallsBefore, clipper.ClipCalls);
        Assert.Equal(releaseCallsBefore, clipper.ReleaseCalls);
        Assert.Null(clipper.Current);
    }

    /// <summary>解除挂起后，下一轮必须立刻把裁剪补回来（不能等看门狗）。</summary>
    [Fact]
    public async Task AfterResume_ClipIsRestoredImmediately()
    {
        var clipper = new ConcurrentClipper();
        var engine = Create(clipper);

        await engine.EnterTakeoverAsync(Context());
        engine.SetCursorClipSuspended(true);
        Assert.Null(clipper.Current);

        engine.SetCursorClipSuspended(false);

        Assert.NotNull(clipper.Current);
        Assert.True(clipper.Current!.Value.X >= Primary.X && clipper.Current.Value.Right <= Primary.Right);
    }

    /// <summary>
    /// ③ 篡改上报必须在锁外发：回调里**跨线程**重入引擎不能死锁。
    ///
    /// <para>为什么必须跨线程：<c>lock</c>（Monitor）对**同一个线程**是可重入的，
    /// 所以「回调里直接调引擎」根本不会死锁 —— 那种写法测不出问题。
    /// 真实场景是宿主那边 <c>_onTampered</c> 会 <c>Dispatcher.Invoke</c> 把活交给 **UI 线程**并等它做完：
    /// 持锁发回调 = 「ThreadPool 持锁等 UI、UI 等锁」的死锁。</para>
    /// </summary>
    [Fact]
    public async Task TamperCallback_CrossThreadReentry_DoesNotDeadlock()
    {
        var clipper = new ConcurrentClipper { SimulateExternalClear = true };
        var reentered = 0;
        var reenteredOnce = 0;
        CompatDisplayEngine? engine = null;

        engine = Create(clipper, _ =>
        {
            Interlocked.Increment(ref reentered);
            if (Interlocked.Exchange(ref reenteredOnce, 1) == 0)
            {
                // 模拟宿主回调的 Dispatcher.Invoke：把活交给另一个线程并等它做完。
                var ui = Task.Run(() => engine!.ReassertCursorClip());
                if (!ui.Wait(TimeSpan.FromSeconds(3)))
                {
                    throw new TimeoutException(
                        "篡改回调里跨线程重入引擎发生了死锁 —— 回调必须在锁外发（见 CompatDisplayEngine._gate 的说明）。");
                }
            }
        });

        await engine.EnterTakeoverAsync(Context());

        var work = Task.Run(() =>
        {
            for (var i = 0; i < 50; i++)
            {
                engine.ContainCursor();
            }
        });

        var finished = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(10))) == work;
        Assert.True(finished, "引擎在并发调用下卡住了。");

        // 必须 await：回调里抛的异常（死锁超时）存在这个 Task 里，不 await 就成了未观察异常 → 测试假绿。
        await work;

        Assert.True(Volatile.Read(ref reentered) > 0, "没触发篡改上报，测试没测到东西。");
    }
}
