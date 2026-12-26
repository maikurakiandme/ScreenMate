using System.Text.Json;

namespace ScreenMate.Core.Settings;

/// <summary>settings.json 读写。原子写入（临时文件 + 替换），损坏时回退默认值。</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = SettingsJson.Options;

    private readonly string _path;

    /// <summary>
    /// 写入串行化的锁。
    /// 为什么需要：设置可能被两个线程同时写——UI 线程（设置窗口保存）与后台定时器
    /// （场景调度）都调 Save。两个线程写同一个 .tmp 会交错 → 设置文件损坏（docs/design/15 §P1-3）。
    /// </summary>
    private readonly object _gate = new();

    public SettingsStore(string path)
    {
        _path = path;
    }

    public AppSettings Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path))
                {
                    return new AppSettings();
                }

                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), JsonOptions) ?? new AppSettings();
                // 月历并入「时间」后的旧设置迁移（layout / 顺序 / 场景里的 calendar → clock；幂等）。
                LegacyPluginMigration.Apply(loaded);
                return loaded;
            }
            catch (JsonException)
            {
                // 配置损坏不让应用起不来，回退默认值（损坏文件保留在原处供排查）
                return new AppSettings();
            }
            catch (IOException)
            {
                // 文件被占用 / 临时不可读：同样不让应用起不来。
                return new AppSettings();
            }
        }
    }

    public void Save(AppSettings settings)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tmp, _path, overwrite: true);
        }
    }
}
