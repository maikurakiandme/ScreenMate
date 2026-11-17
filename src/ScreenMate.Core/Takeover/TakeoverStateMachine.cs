namespace ScreenMate.Core.Takeover;

/// <summary>
/// 纯状态转换器：只做状态迁移，不做任何副作用。
/// 副作用（裁剪光标、上容器、起看门狗等）由控制器按状态进出顺序执行。
/// </summary>
public sealed class TakeoverStateMachine
{
    public TakeoverState State { get; private set; } = TakeoverState.Normal;

    /// <summary>尝试触发事件；发生状态迁移返回 true，事件被忽略返回 false。</summary>
    public bool TryFire(TakeoverEvent ev)
    {
        var next = (State, ev) switch
        {
            (TakeoverState.Normal, TakeoverEvent.UserToggle) => TakeoverState.TakeoverActive,
            (TakeoverState.TakeoverActive, TakeoverEvent.UserToggle) => TakeoverState.Normal,
            (TakeoverState.TakeoverDegraded, TakeoverEvent.UserToggle) => TakeoverState.Normal,
            (TakeoverState.TakeoverActive, TakeoverEvent.DisplayLost) => TakeoverState.TakeoverDegraded,
            (TakeoverState.TakeoverDegraded, TakeoverEvent.DisplayRestored) => TakeoverState.TakeoverActive,
            (TakeoverState.TakeoverDegraded, TakeoverEvent.RecoveryFailed) => TakeoverState.Normal,
            (_, TakeoverEvent.EmergencyReset) when State is not TakeoverState.Normal => TakeoverState.Normal,
            _ => State,
        };

        if (next == State)
        {
            return false;
        }

        State = next;
        return true;
    }
}
