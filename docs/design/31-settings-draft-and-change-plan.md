# 31 设置保存：写时复制草稿 + 变更判定下沉（v1.9.2）

> 2026-12-03。承接「App 层（WPF）不写可测逻辑」这条约束（docs/design/01 M16）。
> 本文记的是**设置保存链路**的重构：把「保存」从 App 层的内联逻辑变成 Core 里可单测的规则。

## 结论

- **设置保存一律走「写时复制」**：界面改动先写到**草稿**（深拷贝），写盘成功后才提交为生效值。
  → 写盘失败（磁盘满 / 权限不足）时，**生效中的设置不会被污染**（用户看到的还是保存前的值）。
- **变更判定独立成纯逻辑**（`SettingsChangePlanner`）：「换副屏了 → 要重启接管」这条规则
  从 App 层的内联比较变成 Core 里的一个函数 + 单测。
- **提交用值拷贝、不换引用**（`AppSettingsClone.CopyInto`）：组合根启动时把生效设置的**引用**
  交给了别的组件（`PluginService`），换引用会让它们手里的对象与生效值分叉。

## 一、起因：两个真问题

### 1.1 换副屏后接管不迁移（判定静默失效）

设置窗口保存时走 `ApplySettings`，里面有一句内联判定：

```csharp
var screenChanged = !string.Equals(_appSettings.SecondaryScreenId, settings.SecondaryScreenId, ...);
```

**但 `_appSettings` 与 `settings` 是同一个对象** —— 设置窗口拿到的 `SettingsContext.Settings`
就是组合根持有的那一份（`Settings = _appSettings`），而保存时页面直接 `Capture(settings)` 改的就是它。
于是比较的是**同一个对象的同一个字段** → `screenChanged` 恒为 `false`
→ `RestartTakeoverForScreenChange()` 永远不执行。

症状：设置里选了另一块副屏并保存，**接管中的容器仍留在旧副屏上**（退出再接管才会过去）。
托盘里的「切换接管副屏」是另一条路径，它显式调用了重启接管 → 所以那条路是好的，只有设置窗口这条路坏。

> 这类 bug 的特征：**判定本身写得没错，错在它依赖了一个脆弱前提**
> ——「传进来的 before / after 是两个对象」。而这个前提没有任何测试保护。

### 1.2 写盘失败会污染内存里的设置

保存流程原来是「页面 `Capture` 直接改生效对象 → 写盘」。写盘失败时（磁盘满、权限不足），
内存里的设置**已经被改了**，但界面显示的、运行中的又是另一套 —— 用户以为没保存成功，
下次打开设置页看到的却是新值。

## 二、做法

### 2.1 草稿机制（`AppSettingsClone` + `SettingsSaveService`）

```
界面改动 ──capture──▶ 草稿（深拷贝）──写盘──▶ 成功 → 提交（值拷贝回生效对象）
                                        └──▶ 失败 → 草稿丢弃，生效对象原封不动
```

- `AppSettingsClone.Clone` 用 **JSON 往返**做深拷贝，不是手写字段拷贝。
  理由：手写拷贝漏掉新加的字段是**静默**的 —— 草稿与生效值共享同一个 `List`，
  改草稿等于改生效值，整套回滚机制当场失效。JSON 往返自动覆盖所有字段。
- `AppSettingsClone.CopyInto(source, target)`：把草稿的值**拷贝回**生效对象（反射逐属性），
  **不换引用**（见 2.3）。
- `SettingsSaveService.Save(current, capture)`：写时复制 + 写盘；写盘失败抛异常，生效值不变。
- `SettingsSaveService.SaveAndCommit(current, capture)`：写盘成功后直接提交（用于不需要副作用的操作）。

### 2.2 变更判定下沉（`SettingsChangePlanner`）

```csharp
var plan = SettingsChangePlanner.Compare(before, after);   // before 必须是「未被改动的旧值」
if (plan.RequiresTakeoverRestart) { RestartTakeoverForScreenChange(); }
```

规则本身没变，变的是**它不再依赖调用方传的是不是同一个引用**：
设置窗口现在传的是「生效对象（改前）」与「草稿（改后）」—— 天然是两个对象。

### 2.3 为什么提交要「拷值」而不是「换引用」

组合根启动时把 `_appSettings` 的**引用**传给了 `PluginService`：

```csharp
_pluginService = new PluginService(..., _appSettings, ...);
```

如果 `ApplySettings` 里写 `_appSettings = draft`（换引用），`PluginService` 手里的就成了一份
**永远不再更新的旧对象** → 插件服务读写的设置与生效的设置分叉。
所以提交必须是把值拷回原对象（`CopyInto`），引用不变，所有持有者自动看到新值。

## 三、改动清单

| 位置 | 改动 |
|---|---|
| `Core/Settings/SettingsJson.cs`（新） | 读写与深拷贝共用一份序列化选项 |
| `Core/Settings/AppSettingsClone.cs`（新） | `Clone`（深拷贝）/ `CopyInto`（拷值不换引用） |
| `Core/Settings/SettingsChangePlan.cs`（新） | 变更判定（纯逻辑） |
| `Core/Settings/SettingsSaveService.cs`（新） | 写时复制保存 / 保存并提交 |
| `Core/Settings/SettingsStore.cs` | 序列化选项改为共用 `SettingsJson.Options` |
| `App/SettingsWindow.xaml.cs` | 保存走草稿；`OnSaved` 改为 `(before, after)`；移除 `SettingsContext.Store` |
| `App/Settings/ScenesPage.xaml.cs` | 场景增删改与「应用场景」走草稿 |
| `App/Settings/SchedulePage.xaml.cs` | 定时规则增删改走草稿 |
| `App/App.xaml.cs` | `ApplySettings(before, after)`：先算 plan，再提交，再做副作用 |

## 四、测试（19 项新增）

- `AppSettingsCloneTests`（8 项）：标量 / 集合 / 嵌套对象都不共享引用；枚举保持语义；
  `CopyInto` 保持目标引用、内容更新、不与源共享集合；自己拷自己是无操作。
- `SettingsChangePlannerTests`（5 项）：换副屏 → 要重启接管；大小写不同 → 不算换；
  其它设置变了 → 不重启；**前后是同一个对象 → 判定不成立**（把旧 bug 的形态显式钉住）；
  写时复制保存 → 前后是两份不同对象 → 判定成立。
- `SettingsSaveServiceTests`（6 项）：改动只落在草稿上；集合不共享引用；
  写盘失败 → 生效值原样；采集抛异常 → 生效值原样且不写盘；
  `SaveAndCommit` 成功后生效值更新且引用不变；`SaveAndCommit` 写盘失败 → 生效值原样。

## 五、已知边界（不算 bug，记录在案）

- **`CaptureAll` 仍然直接写生效设置**：它的语义是「把界面上此刻看到的值同步进设置」
  （场景快照要用），属于显式的用户动作，不是保存动作。场景页建/更新快照时会先调它。
- **插件设置与主设置分两次写盘**（插件设置在主设置之后写）：两次写之间失败会出现
  「主设置已生效、插件设置没生效」的部分成功窗口。彻底解决要引入跨存储的事务，代价大；
  当前顺序选了「主设置先写」——主设置写失败则什么都不生效。
- **App/WPF 层仍无自动化测试**：本轮把「保存链路」的**规则**下沉到了 Core 并测了，
  但控件层的交互（点哪个按钮、页面加载顺序）仍靠真机冒烟（`tools/smoke/`）。
