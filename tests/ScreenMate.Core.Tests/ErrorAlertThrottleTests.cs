using ScreenMate.Core.Diagnostics;
using Xunit;

namespace ScreenMate.Core.Tests;

public sealed class ErrorAlertThrottleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void 第一次错误_提醒且无抑制记录()
    {
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(10));

        var decision = throttle.Register("k", T0);

        Assert.True(decision.ShouldAlert);
        Assert.True(decision.IsNewBurst);
        Assert.Equal(0, decision.SuppressedSinceLastAlert);
    }

    [Fact]
    public void 窗口内重复错误_只计数不提醒()
    {
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(10));
        throttle.Register("k", T0);

        var second = throttle.Register("k", T0.AddSeconds(3));
        var third = throttle.Register("k", T0.AddSeconds(6));

        Assert.False(second.ShouldAlert);
        Assert.False(second.IsNewBurst);
        Assert.False(third.ShouldAlert);
    }

    [Fact]
    public void 窗口过期后_再次提醒并汇总被抑制次数()
    {
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(10));
        throttle.Register("k", T0);
        throttle.Register("k", T0.AddSeconds(3));
        throttle.Register("k", T0.AddMinutes(2));

        var decision = throttle.Register("k", T0.AddMinutes(11));

        Assert.True(decision.ShouldAlert);
        Assert.True(decision.IsNewBurst);
        Assert.Equal(2, decision.SuppressedSinceLastAlert);
    }

    [Fact]
    public void 不同错误指纹_各自独立提醒()
    {
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(10));
        throttle.Register("k1", T0);

        var decision = throttle.Register("k2", T0.AddSeconds(1));

        Assert.True(decision.ShouldAlert);
        Assert.True(decision.IsNewBurst);
        Assert.Equal(0, decision.SuppressedSinceLastAlert);
    }

    [Fact]
    public void 换错误再换回来_视为新爆发重新提醒()
    {
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(10));
        throttle.Register("k1", T0);
        throttle.Register("k2", T0.AddSeconds(1));

        var decision = throttle.Register("k1", T0.AddSeconds(2));

        Assert.True(decision.ShouldAlert);
        Assert.True(decision.IsNewBurst);
    }

    [Fact]
    public void 同一错误跨窗口被抑制的次数_只在下一次提醒时汇总一次()
    {
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(10));
        throttle.Register("k", T0);
        throttle.Register("k", T0.AddMinutes(1));

        var alert2 = throttle.Register("k", T0.AddMinutes(11));
        Assert.Equal(1, alert2.SuppressedSinceLastAlert);

        throttle.Register("k", T0.AddMinutes(12));
        var alert3 = throttle.Register("k", T0.AddMinutes(22));
        Assert.Equal(1, alert3.SuppressedSinceLastAlert);
    }

    [Fact]
    public void KeyOf_同源异常指纹相同_不同类型不同()
    {
        var ex1 = CreateWithSameOrigin();
        var ex2 = CreateWithSameOrigin();

        Assert.Equal(ErrorAlertThrottle.KeyOf(ex1), ErrorAlertThrottle.KeyOf(ex2));
        Assert.NotEqual(
            ErrorAlertThrottle.KeyOf(ex1),
            ErrorAlertThrottle.KeyOf(new InvalidOperationException("x")));
    }

    [Fact]
    public void 非法参数_拒绝()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorAlertThrottle(TimeSpan.Zero));
        var throttle = new ErrorAlertThrottle(TimeSpan.FromMinutes(1));
        Assert.Throws<ArgumentException>(() => throttle.Register("", T0));
        Assert.Throws<ArgumentNullException>(() => ErrorAlertThrottle.KeyOf(null!));
    }

    /// <summary>从同一行抛两次 → 堆栈首帧相同 → 指纹相同。</summary>
    private static Exception CreateWithSameOrigin()
    {
        try
        {
            throw new OutOfMemoryException("same origin");
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
