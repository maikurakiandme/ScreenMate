namespace ScreenMate.Core.Takeover;

/// <summary>接管状态机状态（见 docs/design/01-v1-architecture.md「接管状态机」）。</summary>
public enum TakeoverState
{
    Normal,
    TakeoverActive,
    TakeoverDegraded,
}

/// <summary>驱动状态机的事件。</summary>
public enum TakeoverEvent
{
    /// <summary>托盘左键 / 快捷键切换。</summary>
    UserToggle,

    /// <summary>副屏拔除等导致接管环境丢失。</summary>
    DisplayLost,

    /// <summary>接管环境恢复（显示器重新可用）。</summary>
    DisplayRestored,

    /// <summary>自动恢复重试耗尽。</summary>
    RecoveryFailed,

    /// <summary>Ctrl+Alt+M 紧急恢复。</summary>
    EmergencyReset,
}
