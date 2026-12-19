using System.Text.Json;
using Microsoft.Data.Sqlite;
using ReliableScheduler.Core;

namespace ReliableScheduler.Service;

/// <summary>
/// Durable journal: job definitions, run history and events in SQLite (WAL).
/// All access is serialized through a single connection + lock; traffic is low and
/// correctness beats concurrency here.
/// </summary>
public sealed class SqliteStore : IDisposable
{
    private readonly object _gate = new();
    private readonly SqliteConnection _conn;

    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ReliableScheduler");

    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public SqliteStore() : this(DataDirectory) { }

    public SqliteStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(Path.Combine(dataDirectory, "logs"));
        _conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, "scheduler.db"),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
        }.ToString());
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL");
        Exec("PRAGMA busy_timeout=5000");
        InitSchema();
    }

    private void InitSchema()
    {
        Exec("""
            CREATE TABLE IF NOT EXISTS jobs (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                enabled INTEGER NOT NULL,
                schedule_type TEXT NOT NULL,
                schedule_json TEXT NOT NULL,
                exe_path TEXT NOT NULL,
                arguments TEXT NOT NULL DEFAULT '',
                working_dir TEXT NOT NULL DEFAULT '',
                timeout_seconds INTEGER NOT NULL DEFAULT 3600,
                retry_attempts INTEGER NOT NULL DEFAULT 0,
                retry_delay_seconds INTEGER NOT NULL DEFAULT 60,
                catch_up TEXT NOT NULL DEFAULT 'RunOnce',
                interrupted_run TEXT NOT NULL DEFAULT 'RequireReview',
                next_run_utc TEXT,
                last_run_utc TEXT,
                last_status TEXT,
                created_utc TEXT NOT NULL
            );
            """);
        Exec("""
            CREATE TABLE IF NOT EXISTS runs (
                id TEXT PRIMARY KEY,
                job_id TEXT NOT NULL,
                scheduled_for_utc TEXT NOT NULL,
                started_utc TEXT,
                finished_utc TEXT,
                status TEXT NOT NULL,
                exit_code INTEGER,
                attempts INTEGER NOT NULL DEFAULT 1,
                log_file TEXT,
                detail TEXT
            );
            """);
        Exec("CREATE INDEX IF NOT EXISTS idx_runs_job_time ON runs(job_id, scheduled_for_utc DESC)");
        using (var check = _conn.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(jobs)";
            using var columns = check.ExecuteReader();
            var found = false;
            while (columns.Read()) if (columns.GetString(1) == "interrupted_run") found = true;
            columns.Close();
            if (!found) Exec("ALTER TABLE jobs ADD COLUMN interrupted_run TEXT NOT NULL DEFAULT 'RequireReview'");
        }
        Exec("""
            CREATE TABLE IF NOT EXISTS events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                utc TEXT NOT NULL,
                severity TEXT NOT NULL,
                job_id TEXT,
                message TEXT NOT NULL
            );
            """);
        Exec("CREATE TABLE IF NOT EXISTS state (key TEXT PRIMARY KEY, value TEXT NOT NULL)");
    }

    // ---- jobs ----

    public List<JobDefinition> ListJobs()
    {
        lock (_gate)
        {
            var jobs = new List<JobDefinition>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM jobs ORDER BY name COLLATE NOCASE";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) jobs.Add(ReadJob(reader));
            return jobs;
        }
    }

    public JobDefinition? GetJob(Guid id)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM jobs WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? ReadJob(reader) : null;
        }
    }

    public void SaveJob(JobDefinition job)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO jobs (id, name, enabled, schedule_type, schedule_json, exe_path, arguments,
                    working_dir, timeout_seconds, retry_attempts, retry_delay_seconds, catch_up, interrupted_run,
                    next_run_utc, last_run_utc, last_status, created_utc)
                VALUES ($id, $name, $enabled, $stype, $sjson, $exe, $args, $wdir, $timeout, $retries,
                    $delay, $catchup, $interrupted, $next, $lastrun, $laststatus, $created)
                ON CONFLICT(id) DO UPDATE SET
                    name = $name, enabled = $enabled, schedule_type = $stype, schedule_json = $sjson,
                    exe_path = $exe, arguments = $args, working_dir = $wdir, timeout_seconds = $timeout,
                    retry_attempts = $retries, retry_delay_seconds = $delay, catch_up = $catchup, interrupted_run = $interrupted,
                    next_run_utc = $next, last_run_utc = $lastrun, last_status = $laststatus
                """;
            cmd.Parameters.AddWithValue("$id", job.Id.ToString());
            cmd.Parameters.AddWithValue("$name", job.Name);
            cmd.Parameters.AddWithValue("$enabled", job.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$stype", job.Schedule.GetType().Name);
            cmd.Parameters.AddWithValue("$sjson", JsonSerializer.Serialize(job.Schedule, JsonDefaults.Options));
            cmd.Parameters.AddWithValue("$exe", job.ExePath);
            cmd.Parameters.AddWithValue("$args", job.Arguments);
            cmd.Parameters.AddWithValue("$wdir", job.WorkingDirectory);
            cmd.Parameters.AddWithValue("$timeout", job.TimeoutSeconds);
            cmd.Parameters.AddWithValue("$retries", job.RetryAttempts);
            cmd.Parameters.AddWithValue("$delay", job.RetryDelaySeconds);
            cmd.Parameters.AddWithValue("$catchup", job.CatchUp.ToString());
            cmd.Parameters.AddWithValue("$interrupted", job.InterruptedRun.ToString());
            cmd.Parameters.AddWithValue("$next", (object?)job.NextRunUtc?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$lastrun", (object?)job.LastRunUtc?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$laststatus", (object?)job.LastStatus?.ToString() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$created", job.CreatedUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteJob(Guid id)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM jobs WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    public void SetNextRun(Guid id, DateTimeOffset? nextRunUtc)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE jobs SET next_run_utc = $next WHERE id = $id";
            cmd.Parameters.AddWithValue("$next", (object?)nextRunUtc?.ToString("O") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Commit a run reservation and the next scheduled time together.</summary>
    public bool ReserveAndAdvance(JobDefinition job, DateTimeOffset due, DateTimeOffset? next, RunRecord run)
    {
        lock (_gate)
        {
            using var tx = _conn.BeginTransaction();
            using var check = _conn.CreateCommand();
            check.Transaction = tx;
            check.CommandText = "SELECT COUNT(*) FROM runs WHERE job_id=$job AND scheduled_for_utc=$due AND status != 'Skipped'";
            check.Parameters.AddWithValue("$job", job.Id.ToString());
            check.Parameters.AddWithValue("$due", due.ToString("O"));
            if (Convert.ToInt32(check.ExecuteScalar()) > 0) return false;
            using var insert = _conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = "INSERT INTO runs (id,job_id,scheduled_for_utc,started_utc,status,attempts) VALUES ($id,$job,$due,$started,'Running',1)";
            insert.Parameters.AddWithValue("$id", run.Id.ToString());
            insert.Parameters.AddWithValue("$job", job.Id.ToString());
            insert.Parameters.AddWithValue("$due", due.ToString("O"));
            insert.Parameters.AddWithValue("$started", run.StartedUtc!.Value.ToString("O"));
            insert.ExecuteNonQuery();
            using var advance = _conn.CreateCommand();
            advance.Transaction = tx;
            advance.CommandText = "UPDATE jobs SET next_run_utc=$next WHERE id=$job AND next_run_utc IS $expected";
            advance.Parameters.AddWithValue("$next", (object?)next?.ToString("O") ?? DBNull.Value);
            advance.Parameters.AddWithValue("$job", job.Id.ToString());
            advance.Parameters.AddWithValue("$expected", (object?)job.NextRunUtc?.ToString("O") ?? DBNull.Value);
            if (advance.ExecuteNonQuery() != 1) return false;
            tx.Commit();
            return true;
        }
    }

    public void SetEnabled(Guid id, bool enabled)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE jobs SET enabled = $en WHERE id = $id";
            cmd.Parameters.AddWithValue("$en", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    public void UpdateJobAfterRun(Guid id, RunStatus status, DateTimeOffset finishedUtc)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE jobs SET last_status = $st, last_run_utc = $lr WHERE id = $id";
            cmd.Parameters.AddWithValue("$st", status.ToString());
            cmd.Parameters.AddWithValue("$lr", finishedUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$id", id.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    public int CountJobs()
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM jobs";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    // ---- runs ----

    public void InsertRun(RunRecord run)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO runs (id, job_id, scheduled_for_utc, started_utc, finished_utc, status, exit_code, attempts, log_file, detail)
                VALUES ($id, $job, $sched, $started, $finished, $status, $exit, $attempts, $log, $detail)
                """;
            FillRun(cmd, run);
            cmd.ExecuteNonQuery();
        }
    }

    public void UpdateRun(RunRecord run)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                UPDATE runs SET started_utc = $started, finished_utc = $finished, status = $status,
                    exit_code = $exit, attempts = $attempts, log_file = $log, detail = $detail
                WHERE id = $id
                """;
            FillRun(cmd, run);
            cmd.ExecuteNonQuery();
        }
    }

    private static void FillRun(SqliteCommand cmd, RunRecord run)
    {
        cmd.Parameters.AddWithValue("$id", run.Id.ToString());
        cmd.Parameters.AddWithValue("$job", run.JobId.ToString());
        cmd.Parameters.AddWithValue("$sched", run.ScheduledForUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$started", (object?)run.StartedUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$finished", (object?)run.FinishedUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", run.Status.ToString());
        cmd.Parameters.AddWithValue("$exit", (object?)run.ExitCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$attempts", run.Attempts);
        cmd.Parameters.AddWithValue("$log", (object?)run.LogFilePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$detail", (object?)run.Detail ?? DBNull.Value);
    }

    public List<RunRecord> GetRuns(Guid jobId, int limit)
    {
        lock (_gate)
        {
            var runs = new List<RunRecord>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM runs WHERE job_id = $job ORDER BY scheduled_for_utc DESC, started_utc DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$job", jobId.ToString());
            cmd.Parameters.AddWithValue("$lim", limit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) runs.Add(ReadRun(reader));
            return runs;
        }
    }

    /// <summary>Runs still marked Running from a previous service instance (crashed mid-run).</summary>
    public List<RunRecord> GetUnfinishedRuns()
    {
        lock (_gate)
        {
            var runs = new List<RunRecord>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM runs WHERE status = 'Running'";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) runs.Add(ReadRun(reader));
            return runs;
        }
    }

    /// <summary>True if any non-Skipped run exists for this exact scheduled slot (crash-safe catch-up dedup).</summary>
    public bool HasRunForSlot(Guid jobId, DateTimeOffset scheduledForUtc)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM runs WHERE job_id = $job AND scheduled_for_utc = $sched AND status != 'Skipped'";
            cmd.Parameters.AddWithValue("$job", jobId.ToString());
            cmd.Parameters.AddWithValue("$sched", scheduledForUtc.ToString("O"));
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }
    }

    public int CountInterruptedForSlot(Guid jobId, DateTimeOffset scheduledForUtc)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM runs WHERE job_id = $job AND scheduled_for_utc = $sched AND status = 'Interrupted'";
            cmd.Parameters.AddWithValue("$job", jobId.ToString());
            cmd.Parameters.AddWithValue("$sched", scheduledForUtc.ToString("O"));
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    // ---- events ----

    public EventRecord InsertEvent(string severity, Guid? jobId, string message)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO events (utc, severity, job_id, message) VALUES ($utc, $sev, $job, $msg) RETURNING id";
            cmd.Parameters.AddWithValue("$utc", DateTimeOffset.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$sev", severity);
            cmd.Parameters.AddWithValue("$job", (object?)jobId?.ToString() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$msg", message);
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            return new EventRecord { Id = id, Utc = DateTimeOffset.UtcNow, Severity = severity, JobId = jobId, Message = message };
        }
    }

    public List<EventRecord> GetEventsSince(long lastEventId, int limit)
    {
        lock (_gate)
        {
            var events = new List<EventRecord>();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM events WHERE id > $since ORDER BY id ASC LIMIT $lim";
            cmd.Parameters.AddWithValue("$since", lastEventId);
            cmd.Parameters.AddWithValue("$lim", limit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                events.Add(new EventRecord
                {
                    Id = reader.GetInt64(reader.GetOrdinal("id")),
                    Utc = ParseDate(reader, "utc"),
                    Severity = reader.GetString(reader.GetOrdinal("severity")),
                    JobId = reader.IsDBNull(reader.GetOrdinal("job_id")) ? null : Guid.Parse(reader.GetString(reader.GetOrdinal("job_id"))),
                    Message = reader.GetString(reader.GetOrdinal("message")),
                });
            }
            return events;
        }
    }

    // ---- state (persisted across restarts) ----

    public string? GetState(string key)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM state WHERE key = $key";
            cmd.Parameters.AddWithValue("$key", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetState(string key, string value)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO state (key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = $value";
            cmd.Parameters.AddWithValue("$key", key);
            cmd.Parameters.AddWithValue("$value", value);
            cmd.ExecuteNonQuery();
        }
    }

    // ---- mapping helpers ----

    private static JobDefinition ReadJob(SqliteDataReader r)
    {
        return new JobDefinition
        {
            Id = Guid.Parse(r.GetString(r.GetOrdinal("id"))),
            Name = r.GetString(r.GetOrdinal("name")),
            Enabled = r.GetInt64(r.GetOrdinal("enabled")) != 0,
            Schedule = JsonSerializer.Deserialize<ScheduleSpec>(r.GetString(r.GetOrdinal("schedule_json")), JsonDefaults.Options)
                       ?? new IntervalSchedule(60),
            ExePath = r.GetString(r.GetOrdinal("exe_path")),
            Arguments = r.GetString(r.GetOrdinal("arguments")),
            WorkingDirectory = r.GetString(r.GetOrdinal("working_dir")),
            TimeoutSeconds = Convert.ToInt32(r.GetValue(r.GetOrdinal("timeout_seconds"))),
            RetryAttempts = Convert.ToInt32(r.GetValue(r.GetOrdinal("retry_attempts"))),
            RetryDelaySeconds = Convert.ToInt32(r.GetValue(r.GetOrdinal("retry_delay_seconds"))),
            CatchUp = Enum.TryParse<CatchUpPolicy>(r.GetString(r.GetOrdinal("catch_up")), out var cu) ? cu : CatchUpPolicy.RunOnce,
            InterruptedRun = Enum.TryParse<InterruptedRunPolicy>(r.GetString(r.GetOrdinal("interrupted_run")), out var ir) ? ir : InterruptedRunPolicy.RequireReview,
            NextRunUtc = r.IsDBNull(r.GetOrdinal("next_run_utc")) ? null : ParseDate(r, "next_run_utc"),
            LastRunUtc = r.IsDBNull(r.GetOrdinal("last_run_utc")) ? null : ParseDate(r, "last_run_utc"),
            LastStatus = r.IsDBNull(r.GetOrdinal("last_status")) ? null : Enum.Parse<RunStatus>(r.GetString(r.GetOrdinal("last_status"))),
            CreatedUtc = ParseDate(r, "created_utc"),
        };
    }

    private static RunRecord ReadRun(SqliteDataReader r)
    {
        return new RunRecord
        {
            Id = Guid.Parse(r.GetString(r.GetOrdinal("id"))),
            JobId = Guid.Parse(r.GetString(r.GetOrdinal("job_id"))),
            ScheduledForUtc = ParseDate(r, "scheduled_for_utc"),
            StartedUtc = r.IsDBNull(r.GetOrdinal("started_utc")) ? null : ParseDate(r, "started_utc"),
            FinishedUtc = r.IsDBNull(r.GetOrdinal("finished_utc")) ? null : ParseDate(r, "finished_utc"),
            Status = Enum.Parse<RunStatus>(r.GetString(r.GetOrdinal("status"))),
            ExitCode = r.IsDBNull(r.GetOrdinal("exit_code")) ? null : Convert.ToInt32(r.GetValue(r.GetOrdinal("exit_code"))),
            Attempts = Convert.ToInt32(r.GetValue(r.GetOrdinal("attempts"))),
            LogFilePath = r.IsDBNull(r.GetOrdinal("log_file")) ? null : r.GetString(r.GetOrdinal("log_file")),
            Detail = r.IsDBNull(r.GetOrdinal("detail")) ? null : r.GetString(r.GetOrdinal("detail")),
        };
    }

    private static DateTimeOffset ParseDate(SqliteDataReader r, string column)
        => DateTimeOffset.Parse(r.GetString(r.GetOrdinal(column)), styles: System.Globalization.DateTimeStyles.RoundtripKind);

    private void Exec(string sql)
    {
        lock (_gate)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_gate) _conn.Dispose();
    }
}
