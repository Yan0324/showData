using System.Text.Encodings.Web;
using System.Text.Json;
using showData.Models;

namespace showData.Services;

public sealed class AppConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        // 中文保持可读（否则保存后 appsettings.json 里全是 \uXXXX）
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    private readonly object _gate = new();
    private AppConfig _config = new();

    public AppConfigService()
    {
        AppPaths.EnsureCreated();
        Load();
    }

    /// <summary>测试用：直接注入配置，不读写磁盘。</summary>
    public AppConfigService(AppConfig config)
    {
        _config = config;
    }

    public AppConfig Config
    {
        get { lock (_gate) return _config; }
    }

    public string DatabasePath
    {
        get
        {
            var p = Config.Storage.DatabasePath;
            if (string.IsNullOrWhiteSpace(p)) p = Path.Combine(AppPaths.DataDirectory, "weighsense.db");
            return Path.IsPathRooted(p) ? p : Path.Combine(AppContext.BaseDirectory, p);
        }
    }

    public void Reload() => Load();

    public void Save(AppConfig config)
    {
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(AppPaths.AppConfigFile, json);
        lock (_gate) _config = config;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(AppPaths.AppConfigFile))
            {
                var cfg = new AppConfig();
                cfg.Storage.DatabasePath = Path.Combine(AppPaths.DataDirectory, "weighsense.db");
                File.WriteAllText(AppPaths.AppConfigFile, JsonSerializer.Serialize(cfg, JsonOptions));
                lock (_gate) _config = cfg;
                return;
            }

            var loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.AppConfigFile), JsonOptions);
            if (loaded is not null) lock (_gate) _config = loaded;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"appsettings.json 加载失败：{ex.Message}");
        }
    }
}
