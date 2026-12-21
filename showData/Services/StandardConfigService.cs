using System.Text.Encodings.Web;
using System.Text.Json;
using showData.Models;

namespace showData.Services;

public sealed class StandardConfigService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        // 中文保持可读（否则保存后 standards.json 里全是 \uXXXX）
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    private readonly object _gate = new();
    private readonly FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private StandardsDocument _doc = new();

    public event EventHandler? Changed;

    public StandardConfigService()
    {
        AppPaths.EnsureCreated();
        Load();
        try
        {
            _watcher = new FileSystemWatcher(AppPaths.ConfigDirectory, "standards.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
            };
            _watcher.Changed += OnFileChanged;
            _watcher.Created += OnFileChanged;
            _watcher.Renamed += OnFileChanged;
            _watcher.EnableRaisingEvents = true;
        }
        catch
        {
            // 文件监视在部分容器/文件系统上不可用，退化为手动重载。
        }
    }

    public CriteriaConfig Criteria
    {
        get { lock (_gate) return _doc.Criteria; }
    }

    public IReadOnlyList<TestStandard> Standards
    {
        get { lock (_gate) return _doc.Standards.Where(s => s.Enabled).OrderBy(s => s.NominalG).ToList(); }
    }

    public IReadOnlyList<TestStandard> AllStandards
    {
        get { lock (_gate) return _doc.Standards.ToList(); }
    }

    public void Reload() => Load();

    private void Load()
    {
        try
        {
            if (!File.Exists(AppPaths.StandardsFile))
            {
                var doc = CreateDefault();
                File.WriteAllText(AppPaths.StandardsFile, JsonSerializer.Serialize(doc, JsonOptions));
                lock (_gate) _doc = doc;
                return;
            }

            var json = File.ReadAllText(AppPaths.StandardsFile);
            var loaded = JsonSerializer.Deserialize<StandardsDocument>(json, JsonOptions);
            if (loaded is null) throw new InvalidDataException("配置文件为空");
            Validate(loaded);
            lock (_gate) _doc = loaded;
        }
        catch (Exception ex)
        {
            // 保留上一份有效配置
            System.Diagnostics.Debug.WriteLine($"standards.json 加载失败：{ex.Message}");
        }
    }

    public static void Validate(StandardsDocument doc)
    {
        if (doc.Standards.Count == 0) throw new InvalidDataException("至少需要一个标准重量");
        if (doc.Standards.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != doc.Standards.Count)
            throw new InvalidDataException("标准重量 id 重复");
        foreach (var s in doc.Standards)
        {
            if (string.IsNullOrWhiteSpace(s.Id)) throw new InvalidDataException("id 不能为空");
            if (s.NominalG <= 0) throw new InvalidDataException($"{s.Id}: nominalG 必须大于 0");
            if (s.ToleranceG < 0) throw new InvalidDataException($"{s.Id}: toleranceG 不能为负");
            if (s.RepeatCount is < 1 or > 999) throw new InvalidDataException($"{s.Id}: repeatCount 必须在 1—999");
        }

        if (!doc.Standards.Any(s => s.Enabled)) throw new InvalidDataException("至少需要一个启用的标准重量");
    }

    public async Task SaveAsync(IReadOnlyList<TestStandard> standards, CancellationToken ct = default)
    {
        var doc = new StandardsDocument
        {
            SchemaVersion = 1,
            Criteria = Criteria,
            Standards = standards.ToList()
        };
        Validate(doc);
        var json = JsonSerializer.Serialize(doc, JsonOptions);
        var tmp = AppPaths.StandardsFile + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, AppPaths.StandardsFile, overwrite: true);
        lock (_gate) _doc = doc;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>只更新“空转阈值/起秤重量”，保留其余判据与产品列表；采集进程读取即生效。</summary>
    public async Task SaveStartWeightAsync(int startWeightMg, CancellationToken ct = default)
    {
        var current = Criteria;
        var criteria = new CriteriaConfig
        {
            SigmaLimitG = current.SigmaLimitG,
            RangeLimitG = current.RangeLimitG,
            MinSamples = current.MinSamples,
            EmptyDetectMs = current.EmptyDetectMs,
            StableBandMg = current.StableBandMg,
            StableWindowMs = current.StableWindowMs,
            HoldAfterStableMs = current.HoldAfterStableMs,
            SlopeLimitMgS = current.SlopeLimitMgS,
            MaxMeasureMs = current.MaxMeasureMs,
            StartWeightMg = startWeightMg,
            MeasureTimeoutMs = current.MeasureTimeoutMs
        };
        await SaveCriteriaAsync(criteria, ct);
    }

    /// <summary>只更新判据与超时，保留现有产品列表。</summary>
    public async Task SaveCriteriaAsync(CriteriaConfig criteria, CancellationToken ct = default)
    {
        var doc = new StandardsDocument
        {
            SchemaVersion = 1,
            Criteria = criteria,
            Standards = AllStandards.ToList()
        };
        Validate(doc);
        var json = JsonSerializer.Serialize(doc, JsonOptions);
        var tmp = AppPaths.StandardsFile + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, AppPaths.StandardsFile, overwrite: true);
        lock (_gate) _doc = doc;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        _debounce?.Dispose();
        _debounce = new Timer(_ =>
        {
            Load();
            Changed?.Invoke(this, EventArgs.Empty);
        }, null, 500, Timeout.Infinite);
    }

    public static StandardsDocument CreateDefault()
    {
        var doc = new StandardsDocument();
        (string id, string name, double g, double tol)[] points =
        {
            ("P1", "产品 A", 5, 0.10),
            ("P2", "产品 B", 10, 0.20),
            ("P3", "产品 C", 100, 0.50)
        };
        foreach (var (id, name, g, tol) in points)
        {
            doc.Standards.Add(new TestStandard
            {
                Id = id,
                Name = name,
                NominalG = g,
                ToleranceG = tol,
                RepeatCount = 1,
                Enabled = true
            });
        }

        return doc;
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _debounce?.Dispose();
    }
}
