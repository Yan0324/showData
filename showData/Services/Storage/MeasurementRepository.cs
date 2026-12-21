using Microsoft.Data.Sqlite;
using showData.Models;
using showData.Services;

namespace showData.Services.Storage;

public sealed class MeasurementRepository
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public MeasurementRepository(AppConfigService config) : this(config.DatabasePath)
    {
    }

    public MeasurementRepository(string databasePath)
    {
        var path = databasePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public string DatabasePath => new SqliteConnectionStringBuilder(_connectionString).DataSource;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS TestSession (
                Id             INTEGER PRIMARY KEY AUTOINCREMENT,
                SensorId       INTEGER NOT NULL,
                StandardId     TEXT    NOT NULL,
                StartedAt      TEXT    NOT NULL,
                EndedAt        TEXT    NULL,
                PlannedCount   INTEGER NOT NULL,
                CompletedCount INTEGER NOT NULL DEFAULT 0,
                MeanMg         INTEGER NULL,
                StdMg          INTEGER NULL,
                RangeMg        INTEGER NULL,
                BiasMg         INTEGER NULL,
                Passed         INTEGER NULL
            );
            CREATE TABLE IF NOT EXISTS Measurement (
                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                SessionId    INTEGER NULL,
                SensorId     INTEGER NOT NULL,
                StandardId   TEXT    NULL,
                NominalMg    INTEGER NULL,
                WeightMg     INTEGER NOT NULL,
                DeviationMg  INTEGER NULL,
                MeasuredAt   TEXT    NOT NULL,
                StableMs     INTEGER NULL,
                SampleCount  INTEGER NULL,
                StableStdMg  INTEGER NULL,
                PeakMg       INTEGER NULL,
                MinMg        INTEGER NULL,
                Status       INTEGER NOT NULL DEFAULT 0,
                QualityFlags INTEGER NOT NULL DEFAULT 0,
                CreatedAt    TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS MeasurementCurve (
                MeasurementId    INTEGER PRIMARY KEY,
                SampleIntervalMs INTEGER NOT NULL,
                PointCount       INTEGER NOT NULL,
                DurationMs       INTEGER NOT NULL,
                Encoding         TEXT    NOT NULL,
                Data             BLOB    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Meas_Time   ON Measurement(MeasuredAt DESC);
            CREATE INDEX IF NOT EXISTS IX_Meas_Point  ON Measurement(SensorId, StandardId, MeasuredAt);
            CREATE INDEX IF NOT EXISTS IX_Meas_Status ON Measurement(Status, MeasuredAt);
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> CreateSessionAsync(int sensorId, string standardId, int planned, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO TestSession (SensorId, StandardId, StartedAt, PlannedCount, CompletedCount)
            VALUES ($sensor, $std, $start, $planned, 0);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$sensor", sensorId);
        cmd.Parameters.AddWithValue("$std", standardId);
        cmd.Parameters.AddWithValue("$start", DateTimeOffset.Now.ToString("O"));
        cmd.Parameters.AddWithValue("$planned", planned);
        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(result);
    }

    /// <summary>结束会话：只记录结束时刻与条数（不再写统计/判定字段）。</summary>
    public async Task CompleteSessionAsync(long sessionId, int completed, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE TestSession SET EndedAt=$end, CompletedCount=$completed
            WHERE Id=$id;
            """;
        cmd.Parameters.AddWithValue("$end", DateTimeOffset.Now.ToString("O"));
        cmd.Parameters.AddWithValue("$completed", completed);
        cmd.Parameters.AddWithValue("$id", sessionId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> InsertAsync(Measurement m, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var tx = conn.BeginTransaction();
            var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Measurement
                    (SessionId, SensorId, StandardId, NominalMg, WeightMg, DeviationMg, MeasuredAt,
                     StableMs, SampleCount, StableStdMg, PeakMg, MinMg, Status, QualityFlags, CreatedAt)
                VALUES
                    ($session, $sensor, $std, $nominal, $weight, $dev, $at,
                     $stable, $count, $stddev, $peak, $min, $status, $flags, $created);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$session", (object?)m.SessionId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sensor", m.SensorId);
            cmd.Parameters.AddWithValue("$std", (object?)m.StandardId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$nominal", (object?)m.NominalMg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$weight", m.WeightMg);
            cmd.Parameters.AddWithValue("$dev", (object?)m.DeviationMg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$at", m.MeasuredAt.ToString("O"));
            cmd.Parameters.AddWithValue("$stable", (object?)m.StableMs ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$count", (object?)m.SampleCount ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$stddev", (object?)m.StableStdMg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$peak", (object?)m.PeakMg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$min", (object?)m.MinMg ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$status", (int)m.Status);
            cmd.Parameters.AddWithValue("$flags", m.QualityFlags);
            cmd.Parameters.AddWithValue("$created", m.CreatedAt.ToString("O"));
            var id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
            m.Id = id;

            if (m.Curve.Count > 0)
            {
                var data = CurveCodec.Encode(m.Curve);
                var curve = conn.CreateCommand();
                curve.Transaction = tx;
                curve.CommandText = """
                    INSERT INTO MeasurementCurve
                        (MeasurementId, SampleIntervalMs, PointCount, DurationMs, Encoding, Data)
                    VALUES ($id, $interval, $count, $duration, $encoding, $data);
                    """;
                curve.Parameters.AddWithValue("$id", id);
                curve.Parameters.AddWithValue("$interval", 20);
                curve.Parameters.AddWithValue("$count", m.Curve.Count);
                curve.Parameters.AddWithValue("$duration", m.DurationMs ?? m.Curve[^1].OffsetMs);
                curve.Parameters.AddWithValue("$encoding", "delta-deflate-v1");
                curve.Parameters.AddWithValue("$data", data);
                await curve.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
            return id;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<Measurement>> GetRecentAsync(int limit = 200, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, SensorId, StandardId, NominalMg, WeightMg, DeviationMg, MeasuredAt,
                   StableMs, SampleCount, StableStdMg, PeakMg, MinMg, Status, QualityFlags, CreatedAt,
                   (SELECT DurationMs FROM MeasurementCurve WHERE MeasurementId = Measurement.Id) AS DurationMs
            FROM Measurement ORDER BY Id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(cmd, ct);
    }

    /// <summary>按产品、日期范围查询记录。toExclusive 为不含的上界（通常为结束日期 + 1 天）。</summary>
    public async Task<IReadOnlyList<Measurement>> QueryAsync(string? standardId, DateTimeOffset? from,
        DateTimeOffset? toExclusive, int limit = 500, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, SensorId, StandardId, NominalMg, WeightMg, DeviationMg, MeasuredAt,
                   StableMs, SampleCount, StableStdMg, PeakMg, MinMg, Status, QualityFlags, CreatedAt,
                   (SELECT DurationMs FROM MeasurementCurve WHERE MeasurementId = Measurement.Id) AS DurationMs
            FROM Measurement
            WHERE ($std IS NULL OR StandardId = $std)
              AND ($from IS NULL OR datetime(MeasuredAt) >= datetime($from))
              AND ($to IS NULL OR datetime(MeasuredAt) < datetime($to))
            ORDER BY datetime(MeasuredAt) DESC, Id DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$std", (object?)standardId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$from", from is { } f ? f.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$to", toExclusive is { } t ? t.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<Measurement>> GetValidForStandardAsync(string standardId, int sensorId = 1, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, SensorId, StandardId, NominalMg, WeightMg, DeviationMg, MeasuredAt,
                   StableMs, SampleCount, StableStdMg, PeakMg, MinMg, Status, QualityFlags, CreatedAt,
                   (SELECT DurationMs FROM MeasurementCurve WHERE MeasurementId = Measurement.Id) AS DurationMs
            FROM Measurement
            WHERE StandardId=$std AND SensorId=$sensor AND Status=0
            ORDER BY Id DESC;
            """;
        cmd.Parameters.AddWithValue("$std", standardId);
        cmd.Parameters.AddWithValue("$sensor", sensorId);
        return await ReadListAsync(cmd, ct);
    }

    /// <summary>
    /// 导出用：按产品与日期范围取**全部**记录（不分页），并一次性装载曲线。
    /// 与 <see cref="QueryAsync"/> 的区别是不设 LIMIT，且曲线批量装入而不是逐条查询。
    /// </summary>
    public async Task<IReadOnlyList<Measurement>> QueryAllWithCurvesAsync(string? standardId,
        DateTimeOffset? from, DateTimeOffset? toExclusive, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, SensorId, StandardId, NominalMg, WeightMg, DeviationMg, MeasuredAt,
                   StableMs, SampleCount, StableStdMg, PeakMg, MinMg, Status, QualityFlags, CreatedAt,
                   (SELECT DurationMs FROM MeasurementCurve WHERE MeasurementId = Measurement.Id) AS DurationMs
            FROM Measurement
            WHERE ($std IS NULL OR StandardId = $std)
              AND ($from IS NULL OR datetime(MeasuredAt) >= datetime($from))
              AND ($to IS NULL OR datetime(MeasuredAt) < datetime($to))
            ORDER BY datetime(MeasuredAt) ASC, Id ASC;
            """;
        cmd.Parameters.AddWithValue("$std", (object?)standardId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$from", from is { } f ? f.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$to", toExclusive is { } t ? t.ToString("O") : DBNull.Value);
        var list = await ReadListAsync(cmd, ct);
        if (list.Count == 0) return list;

        var curves = new Dictionary<long, byte[]>();
        var curveCmd = conn.CreateCommand();
        curveCmd.CommandText = "SELECT MeasurementId, Data FROM MeasurementCurve;";
        await using (var reader = await curveCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (!reader.IsDBNull(1) && reader.GetValue(1) is byte[] bytes) curves[reader.GetInt64(0)] = bytes;
            }
        }

        foreach (var m in list)
        {
            if (curves.TryGetValue(m.Id, out var bytes)) m.Curve = CurveCodec.Decode(bytes);
        }

        return list;
    }

    public async Task<Measurement?> GetAsync(long id, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, SensorId, StandardId, NominalMg, WeightMg, DeviationMg, MeasuredAt,
                   StableMs, SampleCount, StableStdMg, PeakMg, MinMg, Status, QualityFlags, CreatedAt,
                   (SELECT DurationMs FROM MeasurementCurve WHERE MeasurementId = Measurement.Id) AS DurationMs
            FROM Measurement WHERE Id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        var list = await ReadListAsync(cmd, ct);
        if (list.Count == 0) return null;

        var m = list[0];
        var curve = conn.CreateCommand();
        curve.CommandText = "SELECT Data FROM MeasurementCurve WHERE MeasurementId=$id;";
        curve.Parameters.AddWithValue("$id", id);
        var blob = await curve.ExecuteScalarAsync(ct);
        if (blob is byte[] bytes)
        {
            m.Curve = CurveCodec.Decode(bytes);
        }

        return m;
    }

    private static async Task<IReadOnlyList<Measurement>> ReadListAsync(SqliteCommand cmd, CancellationToken ct)
    {
        var list = new List<Measurement>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new Measurement
            {
                Id = reader.GetInt64(0),
                SessionId = reader.IsDBNull(1) ? null : reader.GetInt64(1),
                SensorId = reader.GetInt32(2),
                StandardId = reader.IsDBNull(3) ? null : reader.GetString(3),
                NominalMg = reader.IsDBNull(4) ? null : reader.GetInt32(4),
                WeightMg = reader.GetInt32(5),
                DeviationMg = reader.IsDBNull(6) ? null : reader.GetInt32(6),
                MeasuredAt = DateTimeOffset.Parse(reader.GetString(7)),
                StableMs = reader.IsDBNull(8) ? null : reader.GetInt32(8),
                SampleCount = reader.IsDBNull(9) ? null : reader.GetInt32(9),
                StableStdMg = reader.IsDBNull(10) ? null : reader.GetInt32(10),
                PeakMg = reader.IsDBNull(11) ? null : reader.GetInt32(11),
                MinMg = reader.IsDBNull(12) ? null : reader.GetInt32(12),
                Status = (MeasurementStatus)reader.GetInt32(13),
                QualityFlags = reader.GetInt32(14),
                CreatedAt = DateTimeOffset.Parse(reader.GetString(15)),
                DurationMs = reader.IsDBNull(16) ? null : reader.GetInt32(16)
            });
        }

        return list;
    }
}
