namespace ScreenMate.Core.Takeover;

/// <summary>副屏输入模式（见 docs/design/01-v1-architecture.md「过界手势」）。</summary>
public enum InputMode
{
    /// <summary>锁定：光标在主屏，副屏收不到指针事件。</summary>
    Locked,

    /// <summary>解锁：过界手势生效期间，光标可到副屏，插件可交互。</summary>
    Unlocked,
}
