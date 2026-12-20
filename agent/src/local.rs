use crate::config::{log, AgentResult};
use crate::execution::{execute, stop_requested, Job};
use chrono::{
    DateTime, Datelike, Duration as ChronoDuration, Local, LocalResult, NaiveDate, NaiveTime,
    TimeZone, Utc,
};
use fs2::FileExt;
use rusqlite::{params, Connection, OptionalExtension, TransactionBehavior};
use serde::{Deserialize, Serialize};
use std::{
    fs,
    path::{Path, PathBuf},
    time::Duration,
};
use tokio::{sync::watch, task::JoinSet, time::sleep};
use uuid::Uuid;

pub fn now() -> i64 {
    Utc::now().timestamp()
}
pub fn local_time(timestamp: i64) -> String {
    DateTime::from_timestamp(timestamp, 0)
        .map(|time| {
            time.with_timezone(&Local)
                .format("%Y-%m-%d %H:%M:%S")
                .to_string()
        })
        .unwrap_or_else(|| "Invalid date".into())
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(tag = "type", rename_all = "snake_case")]
pub enum Schedule {
    Once {
        at: i64,
    },
    Interval {
        minutes: u32,
        first_at: i64,
    },
    Daily {
        minute_of_day: u32,
    },
    Weekly {
        minute_of_day: u32,
        weekdays: Vec<u8>,
    },
}

fn wall_slot(date: NaiveDate, minute: u32) -> Option<i64> {
    let time = NaiveTime::from_hms_opt(minute / 60, minute % 60, 0)?;
    let mut local = date.and_time(time);
    // Shift a nonexistent wall time forward through the daylight-saving gap.
    for _ in 0..1440 {
        match Local.from_local_datetime(&local) {
            LocalResult::Single(value) => return Some(value.timestamp()),
            LocalResult::Ambiguous(first, second) => {
                return Some(first.timestamp().min(second.timestamp()))
            }
            LocalResult::None => local = local.checked_add_signed(ChronoDuration::minutes(1))?,
        }
    }
    None
}

impl Schedule {
    pub fn next_after(&self, after: i64) -> Option<i64> {
        match self {
            Self::Once { at } => (*at > after).then_some(*at),
            Self::Interval { minutes, first_at } => {
                let step = i64::from(*minutes).checked_mul(60)?;
                if step == 0 {
                    return None;
                }
                if *first_at > after {
                    return Some(*first_at);
                }
                first_at.checked_add(
                    after
                        .checked_sub(*first_at)?
                        .checked_div(step)?
                        .checked_add(1)?
                        .checked_mul(step)?,
                )
            }
            Self::Daily { minute_of_day } | Self::Weekly { minute_of_day, .. } => {
                let date = DateTime::from_timestamp(after, 0)?
                    .with_timezone(&Local)
                    .date_naive();
                for offset in 0..=8 {
                    let day = date.checked_add_signed(ChronoDuration::days(offset))?;
                    if let Self::Weekly { weekdays, .. } = self {
                        if !weekdays.contains(&(day.weekday().num_days_from_sunday() as u8)) {
                            continue;
                        }
                    }
                    if let Some(slot) = wall_slot(day, *minute_of_day) {
                        if slot > after {
                            return Some(slot);
                        }
                    }
                }
                None
            }
        }
    }

    fn initial(&self, current: i64) -> Option<i64> {
        match self {
            Self::Once { at } => Some(*at),
            Self::Interval { first_at, .. } if *first_at >= current => Some(*first_at),
            _ => self.next_after(current),
        }
    }

    pub fn describe(&self) -> String {
        match self {
            Self::Once { at } => format!("Once · {}", local_time(*at)),
            Self::Interval { minutes, .. } => format!("Every {minutes} min"),
            Self::Daily { minute_of_day } => format!(
                "Daily · {:02}:{:02}",
                minute_of_day / 60,
                minute_of_day % 60
            ),
            Self::Weekly {
                minute_of_day,
                weekdays,
            } => {
                let days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
                let names = weekdays
                    .iter()
                    .filter_map(|day| days.get(*day as usize).copied())
                    .collect::<Vec<_>>()
                    .join(", ");
                format!(
                    "{names} · {:02}:{:02}",
                    minute_of_day / 60,
                    minute_of_day % 60
                )
            }
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub enum CatchUp {
    RunOnce,
    Skip,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub enum InterruptedPolicy {
    RequireReview,
    RetryOnRestart,
    Skip,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
pub struct LocalJob {
    pub id: String,
    #[serde(default)]
    pub created_at: Option<i64>,
    pub name: String,
    pub enabled: bool,
    pub schedule: Schedule,
    pub execution: Job,
    pub catch_up: CatchUp,
    pub interrupted: InterruptedPolicy,
}

impl Default for LocalJob {
    fn default() -> Self {
        Self {
            id: Uuid::new_v4().to_string(),
            created_at: Some(now()),
            name: String::new(),
            enabled: true,
            schedule: Schedule::Interval {
                minutes: 60,
                first_at: now() + 60,
            },
            execution: Job {
                command: String::new(),
                program: None,
                arguments: String::new(),
                working_dir: None,
                timeout_sec: 300,
                retries: 0,
                retry_delay_sec: 60,
            },
            catch_up: CatchUp::RunOnce,
            interrupted: InterruptedPolicy::RequireReview,
        }
    }
}

impl LocalJob {
    pub fn validate(&self) -> AgentResult<()> {
        self.validate_definition()?;
        if let Some(program) = &self.execution.program {
            if !Path::new(program).is_file() {
                return Err("Program file is missing or unavailable to the worker".into());
            }
        }
        if let Some(directory) = &self.execution.working_dir {
            if !Path::new(directory).is_dir() {
                return Err("Working directory is missing or unavailable to the worker".into());
            }
        }
        Ok(())
    }

    fn validate_definition(&self) -> AgentResult<()> {
        if self.name.trim().is_empty() || self.execution.command.trim().is_empty() {
            return Err("Name and command are required".into());
        }
        if let Some(program) = &self.execution.program {
            if !Path::new(program).is_absolute() {
                return Err("Program must be an absolute file path".into());
            }
        }
        if Uuid::parse_str(&self.id).is_err() {
            return Err("Invalid job ID".into());
        }
        if !(1..=86400).contains(&self.execution.timeout_sec)
            || self.execution.retries > 10
            || self.execution.retry_delay_sec > 86400
        {
            return Err(
                "Timeout must be 1–86400, retries 0–10, retry delay 0–86400 seconds".into(),
            );
        }
        if let Some(directory) = &self.execution.working_dir {
            if !Path::new(directory).is_absolute() {
                return Err("Working directory must be an absolute path".into());
            }
        }
        match &self.schedule {
            Schedule::Once { at } if DateTime::from_timestamp(*at, 0).is_none() => {
                Err("Invalid scheduled date".into())
            }
            Schedule::Interval { minutes, first_at }
                if *minutes == 0
                    || *minutes > 525600
                    || DateTime::from_timestamp(*first_at, 0).is_none() =>
            {
                Err("Interval must be 1–525600 minutes and have a valid first date".into())
            }
            Schedule::Daily { minute_of_day } if *minute_of_day >= 1440 => {
                Err("Invalid daily time".into())
            }
            Schedule::Weekly {
                minute_of_day,
                weekdays,
            } if *minute_of_day >= 1440
                || weekdays.is_empty()
                || weekdays.iter().any(|day| *day > 6) =>
            {
                Err("Select valid weekly days and time".into())
            }
            _ => Ok(()),
        }
    }
}

#[derive(Clone, Debug)]
pub struct JobSummary {
    pub definition: LocalJob,
    pub next_due: Option<i64>,
    pub last_status: Option<String>,
    pub active: bool,
    pub active_status: Option<String>,
    pub last_run_at: Option<i64>,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct HistoryEntry {
    pub id: String,
    pub job_name: String,
    pub job_id: String,
    pub scheduled_at: i64,
    pub trigger: String,
    pub status: String,
    pub attempts: u32,
    pub started_at: Option<i64>,
    pub finished_at: Option<i64>,
    pub exit_code: Option<i32>,
    pub stdout: String,
    pub stderr: String,
    pub detail: String,
}

#[derive(Clone, Debug)]
pub struct AttemptEntry {
    pub attempt: u32,
    pub status: String,
    pub started_at: i64,
    pub finished_at: Option<i64>,
    pub exit_code: Option<i32>,
    pub stdout: String,
    pub stderr: String,
}

#[derive(Serialize)]
pub struct ImportResult {
    pub added: usize,
    pub skipped: usize,
    pub issues: Vec<String>,
}

pub struct Store {
    connection: Connection,
}

fn deserialize<T: serde::de::DeserializeOwned>(json: String) -> rusqlite::Result<T> {
    serde_json::from_str(&json).map_err(|error| {
        rusqlite::Error::FromSqlConversionFailure(0, rusqlite::types::Type::Text, Box::new(error))
    })
}

#[derive(Debug)]
struct Claimed {
    id: String,
    job: LocalJob,
    attempt: u32,
}

impl Store {
    pub fn open(path: &Path) -> AgentResult<Self> {
        if let Some(parent) = path.parent() {
            fs::create_dir_all(parent)?;
        }
        let connection = Connection::open(path)?;
        connection.busy_timeout(Duration::from_secs(5))?;
        connection.execute_batch(
            "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;
             CREATE TABLE IF NOT EXISTS local_jobs (
                id TEXT PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                enabled INTEGER NOT NULL, definition TEXT NOT NULL, next_due INTEGER
             );
             CREATE TABLE IF NOT EXISTS local_runs (
                id TEXT PRIMARY KEY, job_id TEXT NOT NULL, job_name TEXT NOT NULL, definition TEXT NOT NULL,
                scheduled_at INTEGER NOT NULL, trigger TEXT NOT NULL, status TEXT NOT NULL,
                attempts INTEGER NOT NULL DEFAULT 0, recovery_count INTEGER NOT NULL DEFAULT 0,
                recovery_handled INTEGER NOT NULL DEFAULT 0, retry_at INTEGER,
                started_at INTEGER, finished_at INTEGER, exit_code INTEGER,
                stdout TEXT NOT NULL DEFAULT '', stderr TEXT NOT NULL DEFAULT '', detail TEXT NOT NULL DEFAULT ''
             );
             CREATE UNIQUE INDEX IF NOT EXISTS local_slot ON local_runs(job_id,scheduled_at)
                 WHERE trigger IN ('SCHEDULED','CATCH_UP');
             CREATE INDEX IF NOT EXISTS local_run_job ON local_runs(job_id, scheduled_at DESC);
             CREATE UNIQUE INDEX IF NOT EXISTS local_one_running ON local_runs(job_id) WHERE status='RUNNING';
             CREATE TABLE IF NOT EXISTS local_attempts (
                run_id TEXT NOT NULL REFERENCES local_runs(id), attempt INTEGER NOT NULL, status TEXT NOT NULL,
                started_at INTEGER NOT NULL, finished_at INTEGER, exit_code INTEGER,
                stdout TEXT NOT NULL DEFAULT '', stderr TEXT NOT NULL DEFAULT '',
                PRIMARY KEY(run_id, attempt)
             );
             CREATE TABLE IF NOT EXISTS local_state (key TEXT PRIMARY KEY, value TEXT NOT NULL);
             CREATE TABLE IF NOT EXISTS local_events (
                 id INTEGER PRIMARY KEY AUTOINCREMENT, utc INTEGER NOT NULL, severity TEXT NOT NULL, job_id TEXT, message TEXT NOT NULL
             );
             CREATE TRIGGER IF NOT EXISTS local_event_insert AFTER INSERT ON local_runs
             WHEN NEW.status IN ('FAILED','TIMEOUT','INTERRUPTED','SKIPPED')
             BEGIN INSERT INTO local_events(utc,severity,job_id,message) VALUES(COALESCE(NEW.finished_at,NEW.scheduled_at),CASE WHEN NEW.status IN ('FAILED','TIMEOUT') THEN 'Error' ELSE 'Warning' END,NEW.job_id,NEW.job_name || ': ' || NEW.status || ' ' || NEW.detail); END;
             CREATE TRIGGER IF NOT EXISTS local_event_update AFTER UPDATE OF status ON local_runs
             WHEN OLD.status<>NEW.status AND NEW.status IN ('FAILED','TIMEOUT','INTERRUPTED','SKIPPED')
             BEGIN INSERT INTO local_events(utc,severity,job_id,message) VALUES(COALESCE(NEW.finished_at,NEW.scheduled_at),CASE WHEN NEW.status IN ('FAILED','TIMEOUT') THEN 'Error' ELSE 'Warning' END,NEW.job_id,NEW.job_name || ': ' || NEW.status || ' ' || NEW.detail); END;
             CREATE TABLE IF NOT EXISTS local_reports (
                 run_id TEXT PRIMARY KEY REFERENCES local_runs(id), target TEXT NOT NULL, acknowledged INTEGER NOT NULL DEFAULT 0
             );"
        )?;
        connection.execute(
            "INSERT OR IGNORE INTO local_state(key,value) VALUES('client_id',?)",
            [Uuid::new_v4().to_string()],
        )?;
        Ok(Self { connection })
    }

    pub fn save(&mut self, job: &LocalJob, current: i64) -> AgentResult<()> {
        job.validate()?;
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let previous = tx
            .query_row(
                "SELECT definition,next_due FROM local_jobs WHERE id=?",
                [&job.id],
                |row| {
                    Ok((
                        deserialize::<LocalJob>(row.get(0)?)?,
                        row.get::<_, Option<i64>>(1)?,
                    ))
                },
            )
            .optional()?;
        let mut stored_job = job.clone();
        stored_job.created_at = previous
            .as_ref()
            .map_or(Some(current), |(old, _)| old.created_at);
        let next = match previous {
            Some((old, due)) if old.schedule == job.schedule => due,
            _ => job.schedule.initial(current),
        };
        tx.execute("INSERT INTO local_jobs(id,name,enabled,definition,next_due) VALUES(?,?,?,?,?)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,enabled=excluded.enabled,definition=excluded.definition,next_due=excluded.next_due",
            params![job.id, job.name.trim(), job.enabled, serde_json::to_string(&stored_job)?, next])?;
        tx.commit()?;
        Ok(())
    }

    pub fn jobs(&self) -> AgentResult<Vec<JobSummary>> {
        let mut query = self.connection.prepare("SELECT j.definition,j.next_due,
            (SELECT r.status FROM local_runs r WHERE r.job_id=j.id ORDER BY r.scheduled_at DESC,r.rowid DESC LIMIT 1),
            EXISTS(SELECT 1 FROM local_runs r WHERE r.job_id=j.id AND r.status IN ('QUEUED','RUNNING','RETRY_WAIT')),
            (SELECT r.status FROM local_runs r WHERE r.job_id=j.id AND r.status IN ('QUEUED','RUNNING','RETRY_WAIT') ORDER BY CASE r.status WHEN 'RUNNING' THEN 0 WHEN 'RETRY_WAIT' THEN 1 ELSE 2 END,r.scheduled_at LIMIT 1),
            (SELECT MAX(r.started_at) FROM local_runs r WHERE r.job_id=j.id)
            FROM local_jobs j ORDER BY name COLLATE NOCASE")?;
        let rows = query
            .query_map([], |row| {
                Ok(JobSummary {
                    definition: deserialize(row.get(0)?)?,
                    next_due: row.get(1)?,
                    last_status: row.get(2)?,
                    active: row.get(3)?,
                    active_status: row.get(4)?,
                    last_run_at: row.get(5)?,
                })
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        Ok(rows)
    }

    pub fn delete(&mut self, id: &str) -> AgentResult<()> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        if active(&tx, id)? {
            return Err("Wait for the active or queued run before deleting this job".into());
        }
        tx.execute("DELETE FROM local_jobs WHERE id=?", [id])?;
        tx.commit()?;
        Ok(())
    }

    pub fn queue_manual(&mut self, id: &str, current: i64) -> AgentResult<String> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let job = tx.query_row(
            "SELECT definition FROM local_jobs WHERE id=?",
            [id],
            |row| deserialize::<LocalJob>(row.get(0)?),
        )?;
        job.validate()?;
        if active(&tx, id)? {
            return Err("This job already has pending or active work".into());
        }
        let run_id = insert_run(&tx, &job, current, "MANUAL", "QUEUED", "", 0)?;
        tx.commit()?;
        Ok(run_id)
    }

    pub fn set_state(&self, key: &str, value: &str) -> AgentResult<()> {
        self.connection.execute("INSERT INTO local_state(key,value) VALUES(?,?) ON CONFLICT(key) DO UPDATE SET value=excluded.value", params![key,value])?;
        Ok(())
    }

    pub fn state(&self, key: &str) -> AgentResult<Option<String>> {
        Ok(self
            .connection
            .query_row("SELECT value FROM local_state WHERE key=?", [key], |row| {
                row.get(0)
            })
            .optional()?)
    }

    pub fn paused(&self) -> AgentResult<bool> {
        Ok(self.state("paused")?.as_deref() == Some("1"))
    }

    pub fn history(&self, job: Option<&str>, limit: usize) -> AgentResult<Vec<HistoryEntry>> {
        let mut query = self.connection.prepare("SELECT id,job_name,job_id,scheduled_at,trigger,status,attempts,started_at,finished_at,exit_code,stdout,stderr,detail
            FROM local_runs WHERE (?1 IS NULL OR job_id=?1) ORDER BY scheduled_at DESC,rowid DESC LIMIT ?2")?;
        let rows = query
            .query_map(params![job, limit.min(500)], |row| {
                Ok(HistoryEntry {
                    id: row.get(0)?,
                    job_name: row.get(1)?,
                    job_id: row.get(2)?,
                    scheduled_at: row.get(3)?,
                    trigger: row.get(4)?,
                    status: row.get(5)?,
                    attempts: row.get(6)?,
                    started_at: row.get(7)?,
                    finished_at: row.get(8)?,
                    exit_code: row.get(9)?,
                    stdout: row.get(10)?,
                    stderr: row.get(11)?,
                    detail: row.get(12)?,
                })
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        Ok(rows)
    }

    pub fn report_batch(&mut self, target: &str) -> AgentResult<(String, Vec<HistoryEntry>)> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        // Rebind unacknowledged outbox rows when the URL/workspace target changes so
        // queued results are not stranded behind an unreachable previous target.
        tx.execute("UPDATE local_reports SET target=? WHERE acknowledged=0 AND target<>?",[target,target])?;
        tx.execute("INSERT OR IGNORE INTO local_reports(run_id,target) SELECT id,? FROM local_runs WHERE status IN ('SUCCESS','FAILED','TIMEOUT','INTERRUPTED','SKIPPED')",[target])?;
        let client_id = tx.query_row(
            "SELECT value FROM local_state WHERE key='client_id'",
            [],
            |row| row.get::<_, String>(0),
        )?;
        let rows = {
            let mut query=tx.prepare("SELECT r.id,r.job_name,r.job_id,r.scheduled_at,r.trigger,r.status,r.attempts,r.started_at,r.finished_at,r.exit_code,r.stdout,r.stderr,r.detail FROM local_runs r JOIN local_reports q ON q.run_id=r.id WHERE q.target=? AND q.acknowledged=0 ORDER BY r.finished_at,r.rowid LIMIT 20")?;
            let rows = query
                .query_map([target], |row| {
                    Ok(HistoryEntry {
                        id: row.get(0)?,
                        job_name: row.get(1)?,
                        job_id: row.get(2)?,
                        scheduled_at: row.get(3)?,
                        trigger: row.get(4)?,
                        status: row.get(5)?,
                        attempts: row.get(6)?,
                        started_at: row.get(7)?,
                        finished_at: row.get(8)?,
                        exit_code: row.get(9)?,
                        stdout: row.get(10)?,
                        stderr: row.get(11)?,
                        detail: row.get(12)?,
                    })
                })?
                .collect::<rusqlite::Result<Vec<_>>>()?;
            rows
        };
        tx.commit()?;
        Ok((client_id, rows))
    }

    pub fn acknowledge_report(&self, id: &str, target: &str) -> AgentResult<()> {
        self.connection.execute(
            "UPDATE local_reports SET acknowledged=1 WHERE run_id=? AND target=?",
            params![id, target],
        )?;
        Ok(())
    }

    pub fn events(&self, after: i64) -> AgentResult<Vec<serde_json::Value>> {
        let mut query = self.connection.prepare("SELECT id,utc,severity,job_id,message FROM local_events WHERE id>? ORDER BY id LIMIT 50")?;
        let rows = query.query_map([after], |row| Ok(serde_json::json!({
            "id":row.get::<_,i64>(0)?, "utc":DateTime::from_timestamp(row.get(1)?,0), "severity":row.get::<_,String>(2)?, "jobId":row.get::<_,Option<String>>(3)?, "message":row.get::<_,String>(4)?
        })))?.collect::<rusqlite::Result<Vec<_>>>()?;
        Ok(rows)
    }

    pub fn pending_report_count(&self) -> AgentResult<u64> {
        Ok(self.connection.query_row("SELECT COUNT(*) FROM local_runs r LEFT JOIN local_reports q ON q.run_id=r.id WHERE r.status IN ('SUCCESS','FAILED','TIMEOUT','INTERRUPTED','SKIPPED') AND COALESCE(q.acknowledged,0)=0", [], |row| row.get(0))?)
    }

    pub fn retry_time(&self, run_id: &str) -> AgentResult<Option<i64>> {
        Ok(self
            .connection
            .query_row(
                "SELECT retry_at FROM local_runs WHERE id=?",
                [run_id],
                |row| row.get::<_, Option<i64>>(0),
            )
            .optional()?
            .flatten())
    }

    pub fn attempts(&self, run_id: &str) -> AgentResult<Vec<AttemptEntry>> {
        let mut statement = self.connection.prepare("SELECT attempt,status,started_at,finished_at,exit_code,stdout,stderr FROM local_attempts WHERE run_id=? ORDER BY attempt")?;
        let rows = statement
            .query_map([run_id], |row| {
                Ok(AttemptEntry {
                    attempt: row.get(0)?,
                    status: row.get(1)?,
                    started_at: row.get(2)?,
                    finished_at: row.get(3)?,
                    exit_code: row.get(4)?,
                    stdout: row.get(5)?,
                    stderr: row.get(6)?,
                })
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        Ok(rows)
    }

    pub fn import_legacy(&mut self, path: &Path) -> AgentResult<ImportResult> {
        let legacy = Connection::open_with_flags(path, rusqlite::OpenFlags::SQLITE_OPEN_READ_ONLY)?;
        legacy.busy_timeout(Duration::from_secs(5))?;
        let has_policy: bool = legacy.query_row(
            "SELECT EXISTS(SELECT 1 FROM pragma_table_info('jobs') WHERE name='interrupted_run')",
            [],
            |row| row.get(0),
        )?;
        let query=format!("SELECT id,name,schedule_json,exe_path,arguments,working_dir,timeout_seconds,retry_attempts,retry_delay_seconds,catch_up,{},created_utc FROM jobs",if has_policy{"interrupted_run"}else{"'RequireReview'"});
        let mut statement = legacy.prepare(&query)?;
        let mut rows = statement.query([])?;
        let mut imported = 0;
        let mut skipped = 0;
        let mut issues = Vec::new();
        while let Some(row) = rows.next()? {
            let result = (|| -> AgentResult<LocalJob> {
                let id: String = row.get(0)?;
                let name: String = row.get(1)?;
                let schedule: serde_json::Value = serde_json::from_str(&row.get::<_, String>(2)?)?;
                let timestamp = |value: &serde_json::Value| -> AgentResult<i64> {
                    Ok(DateTime::parse_from_rfc3339(
                        value.as_str().ok_or("Missing legacy timestamp")?,
                    )?
                    .timestamp())
                };
                let minute = || -> AgentResult<u32> {
                    use chrono::Timelike;
                    let time = NaiveTime::parse_from_str(
                        schedule["localTime"]
                            .as_str()
                            .ok_or("Missing legacy wall time")?,
                        "%H:%M:%S%.f",
                    )?;
                    Ok(time.hour() * 60 + time.minute())
                };
                let schedule = match schedule["$type"].as_str().unwrap_or("") {
                    "once" => Schedule::Once {
                        at: timestamp(&schedule["atUtc"])?,
                    },
                    "interval" => Schedule::Interval {
                        minutes: u32::try_from(
                            schedule["intervalMinutes"]
                                .as_u64()
                                .ok_or("Invalid interval")?,
                        )?,
                        first_at: if schedule["firstRunUtc"].is_null() {
                            DateTime::parse_from_rfc3339(&row.get::<_, String>(11)?)?.timestamp()
                        } else {
                            timestamp(&schedule["firstRunUtc"])?
                        },
                    },
                    "daily" => Schedule::Daily {
                        minute_of_day: minute()?,
                    },
                    "weekly" => Schedule::Weekly {
                        minute_of_day: minute()?,
                        weekdays: schedule["days"]
                            .as_array()
                            .ok_or("Invalid weekdays")?
                            .iter()
                            .map(|day| {
                                day.as_u64()
                                    .and_then(|day| u8::try_from(day).ok())
                                    .ok_or("Invalid weekday")
                            })
                            .collect::<Result<Vec<_>, _>>()?,
                    },
                    _ => return Err("Unknown legacy schedule".into()),
                };
                let executable: String = row.get(3)?;
                if !Path::new(&executable).is_absolute() || executable.contains('"') {
                    return Err("Invalid legacy executable".into());
                }
                let arguments: String = row.get(4)?;
                let directory: String = row.get(5)?;
                let job = LocalJob {
                    id,
                    created_at: DateTime::parse_from_rfc3339(&row.get::<_, String>(11)?)
                        .ok()
                        .map(|date| date.timestamp()),
                    name,
                    enabled: false,
                    schedule,
                    execution: Job {
                        command: format!("\"{executable}\" {arguments}"),
                        program: Some(executable),
                        arguments,
                        working_dir: (!directory.trim().is_empty()).then_some(directory),
                        timeout_sec: row.get(6)?,
                        retries: row.get(7)?,
                        retry_delay_sec: row.get(8)?,
                    },
                    catch_up: if row.get::<_, String>(9)? == "Skip" {
                        CatchUp::Skip
                    } else {
                        CatchUp::RunOnce
                    },
                    interrupted: match row.get::<_, String>(10)?.as_str() {
                        "RetryOnRestart" => InterruptedPolicy::RetryOnRestart,
                        "Skip" => InterruptedPolicy::Skip,
                        _ => InterruptedPolicy::RequireReview,
                    },
                };
                job.validate_definition()?;
                Ok(job)
            })();
            let job = match result {
                Ok(job) => job,
                Err(error) => {
                    skipped += 1;
                    issues.push(format!(
                        "Skipped {}: {error}",
                        row.get::<_, String>(1)
                            .unwrap_or_else(|_| "unknown job".into())
                    ));
                    continue;
                }
            };
            let tx = self
                .connection
                .transaction_with_behavior(TransactionBehavior::Immediate)?;
            let duplicate: bool = tx.query_row(
                "SELECT EXISTS(SELECT 1 FROM local_jobs WHERE id=? OR name=? COLLATE NOCASE)",
                params![job.id, job.name],
                |row| row.get(0),
            )?;
            if duplicate {
                skipped += 1;
                issues.push(format!("Skipped {}: duplicate job", job.name));
                continue;
            }
            tx.execute(
                "INSERT INTO local_jobs(id,name,enabled,definition,next_due) VALUES(?,?,0,?,?)",
                params![
                    job.id,
                    job.name,
                    serde_json::to_string(&job)?,
                    job.schedule.initial(now())
                ],
            )?;
            tx.commit()?;
            imported += 1;
            if let Err(error) = job.validate() {
                issues.push(format!(
                    "Imported {} disabled; requires review: {error}",
                    job.name
                ));
            }
        }
        Ok(ImportResult {
            added: imported,
            skipped,
            issues,
        })
    }

    pub fn materialize_due(&mut self, current: i64) -> AgentResult<()> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let paused: Option<String> = tx
            .query_row(
                "SELECT value FROM local_state WHERE key='paused'",
                [],
                |row| row.get(0),
            )
            .optional()?;
        if paused.as_deref() == Some("1") {
            return Ok(());
        }
        let due = {
            let mut query = tx.prepare(
                "SELECT definition,next_due FROM local_jobs WHERE enabled=1 AND next_due<=?",
            )?;
            let result = query
                .query_map([current], |row| {
                    Ok((deserialize::<LocalJob>(row.get(0)?)?, row.get::<_, i64>(1)?))
                })?
                .collect::<rusqlite::Result<Vec<_>>>()?;
            result
        };
        for (job, slot) in due {
            let existing: bool = tx.query_row("SELECT EXISTS(SELECT 1 FROM local_runs WHERE job_id=? AND scheduled_at=? AND trigger IN ('SCHEDULED','CATCH_UP'))", params![job.id,slot], |row| row.get(0))?;
            if !existing {
                let missed = current.saturating_sub(slot) > 60;
                let (status, detail) = if active(&tx, &job.id)? {
                    ("SKIPPED", "Previous run still active or queued")
                } else if missed && job.catch_up == CatchUp::Skip {
                    ("SKIPPED", "Missed slot skipped per policy")
                } else {
                    ("QUEUED", "")
                };
                let run_id = insert_run(
                    &tx,
                    &job,
                    slot,
                    if missed { "CATCH_UP" } else { "SCHEDULED" },
                    status,
                    detail,
                    0,
                )?;
                if status == "SKIPPED" {
                    tx.execute(
                        "UPDATE local_runs SET finished_at=? WHERE id=?",
                        params![current, run_id],
                    )?;
                }
            }
            tx.execute(
                "UPDATE local_jobs SET next_due=? WHERE id=?",
                params![job.schedule.next_after(current), job.id],
            )?;
        }
        tx.commit()?;
        Ok(())
    }

    fn claim(&mut self, current: i64) -> AgentResult<Option<Claimed>> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let result = tx.query_row(
            "SELECT r.id,r.definition,r.attempts FROM local_runs r
             JOIN local_jobs j ON j.id=r.job_id
             WHERE (r.status='QUEUED' OR (r.status='RETRY_WAIT' AND r.retry_at<=?1))
               AND (r.trigger='MANUAL' OR r.status='RETRY_WAIT' OR j.enabled=1)
               AND NOT EXISTS(SELECT 1 FROM local_runs other WHERE other.job_id=r.job_id AND other.id<>r.id AND other.status IN ('RUNNING','RETRY_WAIT'))
               AND (r.trigger='MANUAL' OR r.status='RETRY_WAIT' OR NOT EXISTS(SELECT 1 FROM local_state WHERE key='paused' AND value='1'))
             ORDER BY CASE WHEN r.status='RETRY_WAIT' THEN 0 ELSE 1 END,r.scheduled_at,r.rowid LIMIT 1",
            [current], |row| Ok(Claimed { id: row.get(0)?, job: deserialize(row.get(1)?)?, attempt: row.get::<_,u32>(2)?+1 })
        ).optional()?;
        if let Some(run) = &result {
            tx.execute("UPDATE local_runs SET status='RUNNING',attempts=?,started_at=COALESCE(started_at,?),retry_at=NULL WHERE id=?", params![run.attempt,current,run.id])?;
            tx.execute("INSERT INTO local_attempts(run_id,attempt,status,started_at) VALUES(?,?,'RUNNING',?)",params![run.id,run.attempt,current])?;
        }
        tx.commit()?;
        Ok(result)
    }

    fn finish(
        &mut self,
        run: &Claimed,
        status: &str,
        code: Option<i32>,
        stdout: &str,
        stderr: &str,
        current: i64,
    ) -> AgentResult<()> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let changed = tx.execute("UPDATE local_attempts SET status=?,finished_at=?,exit_code=?,stdout=?,stderr=? WHERE run_id=? AND attempt=? AND status='RUNNING'",
            params![status,current,code,stdout,stderr,run.id,run.attempt])?;
        if changed != 1 {
            return Err("Attempt was not reserved or is already complete".into());
        }
        let retry =
            matches!(status, "FAILED" | "TIMEOUT") && run.attempt <= run.job.execution.retries;
        tx.execute("UPDATE local_runs SET status=?,finished_at=?,exit_code=?,stdout=?,stderr=?,retry_at=?,detail=? WHERE id=? AND status='RUNNING'",
            params![if retry { "RETRY_WAIT" } else { status }, if retry { None } else { Some(current) },code,stdout,stderr,
                if retry { Some(current + run.job.execution.retry_delay_sec as i64) } else { None },
                if retry { "Waiting for retry" } else if status=="INTERRUPTED" { "Worker stopped during attempt" } else { "" },run.id])?;
        tx.commit()?;
        Ok(())
    }

    pub fn recover(&mut self, current: i64) -> AgentResult<()> {
        let tx = self
            .connection
            .transaction_with_behavior(TransactionBehavior::Immediate)?;
        let records = {
            let mut query=tx.prepare("SELECT id,definition,scheduled_at,recovery_count,status FROM local_runs WHERE status='RUNNING' OR (status='INTERRUPTED' AND recovery_handled=0)")?;
            let rows = query
                .query_map([], |row| {
                    Ok((
                        row.get::<_, String>(0)?,
                        deserialize::<LocalJob>(row.get(1)?)?,
                        row.get::<_, i64>(2)?,
                        row.get::<_, u32>(3)?,
                        row.get::<_, String>(4)?,
                    ))
                })?
                .collect::<rusqlite::Result<Vec<_>>>()?;
            rows
        };
        let paused: Option<String> = tx
            .query_row(
                "SELECT value FROM local_state WHERE key='paused'",
                [],
                |row| row.get(0),
            )
            .optional()?;
        for (id, job, slot, recovery_count, status) in records {
            let enabled = tx
                .query_row(
                    "SELECT enabled FROM local_jobs WHERE id=?",
                    [&job.id],
                    |row| row.get::<_, bool>(0),
                )
                .optional()?
                .unwrap_or(false);
            let retry = enabled
                && paused.as_deref() != Some("1")
                && job.interrupted == InterruptedPolicy::RetryOnRestart
                && recovery_count == 0;
            let detail = if retry {
                "Interrupted; recovery queued"
            } else if job.interrupted == InterruptedPolicy::Skip {
                "Interrupted; skipped per policy"
            } else {
                "Interrupted; review required"
            };
            if status == "RUNNING" {
                tx.execute("UPDATE local_attempts SET status='INTERRUPTED',finished_at=? WHERE run_id=? AND status='RUNNING'",params![current,id])?;
            }
            tx.execute("UPDATE local_runs SET status='INTERRUPTED',finished_at=COALESCE(finished_at,?),detail=?,recovery_handled=1 WHERE id=?",params![current,detail,id])?;
            if retry {
                insert_run(
                    &tx,
                    &job,
                    slot,
                    "RECOVERY",
                    "QUEUED",
                    "Retry after interruption",
                    1,
                )?;
            }
        }
        tx.commit()?;
        Ok(())
    }
}

fn active(connection: &Connection, job_id: &str) -> rusqlite::Result<bool> {
    connection.query_row("SELECT EXISTS(SELECT 1 FROM local_runs WHERE job_id=? AND status IN ('QUEUED','RUNNING','RETRY_WAIT'))",[job_id],|row|row.get(0))
}

fn insert_run(
    connection: &Connection,
    job: &LocalJob,
    slot: i64,
    trigger: &str,
    status: &str,
    detail: &str,
    recovery_count: u32,
) -> AgentResult<String> {
    let id = Uuid::new_v4().to_string();
    connection.execute("INSERT INTO local_runs(id,job_id,job_name,definition,scheduled_at,trigger,status,detail,recovery_count) VALUES(?,?,?,?,?,?,?,?,?)",
        params![id,job.id,job.name,serde_json::to_string(job)?,slot,trigger,status,detail,recovery_count])?;
    Ok(id)
}

pub fn database_path(directory: &Path) -> PathBuf {
    directory.join("local-scheduler.db")
}

pub fn standalone_directory() -> PathBuf {
    std::env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(std::env::temp_dir)
        .join("ReliableSchedulerAgent")
        .join("local")
}

pub async fn run_local(
    directory: PathBuf,
    mut stop: watch::Receiver<bool>,
    standalone: bool,
    reporting_enabled: bool,
) -> AgentResult<()> {
    fs::create_dir_all(&directory)?;
    let lock = fs::OpenOptions::new()
        .create(true)
        .truncate(false)
        .read(true)
        .write(true)
        .open(directory.join("scheduler.lock"))?;
    FileExt::try_lock_exclusive(&lock)
        .map_err(|_| "A local scheduler is already running for this database")?;
    let path = database_path(&directory);
    let mut store = Store::open(&path)?;
    store.recover(now())?;
    store.set_state("worker_stop", "0")?;
    store.set_state("worker_status", "running")?;
    store.set_state("worker_started", &now().to_string())?;
    store.set_state("report_checked_at", "0")?;
    store.set_state(
        "reporting_enabled",
        if reporting_enabled { "1" } else { "0" },
    )?;
    let (stop_tx, child_stop) = watch::channel(false);
    #[cfg(windows)]
    let desktop = {
        let directory = directory.clone();
        let cancellation = child_stop.clone();
        tokio::spawn(async move {
            crate::ipc::serve(&directory, standalone, cancellation).await;
        })
    };
    let mut tasks = JoinSet::<AgentResult<()>>::new();
    log(format!("Local scheduler started: {}", path.display()));
    let result=async {
        loop {
            while let Some(joined)=tasks.try_join_next() {
                match joined {
                    Ok(Ok(())) => {}
                    Ok(Err(error)) => log(format!("Scheduled run finalization failed: {error}")),
                    Err(error) => log(format!("Scheduled run task failed to join: {error}")),
                }
            }
            if *stop.borrow() || (standalone && store.state("worker_stop")?.as_deref()==Some("1")) { break; }
            let current=now();
            store.set_state("heartbeat",&current.to_string())?;
            store.materialize_due(current)?;
            while tasks.len()<4 && !*stop.borrow() {
                let Some(run)=store.claim(current)? else { break };
                let mut cancellation=child_stop.clone();
                let path=path.clone();
                tasks.spawn(async move {
                    let outcome=execute(&run.job.execution,&mut cancellation).await;
                    let (status,code,stdout,stderr)=match outcome {
                        Ok(value)=>value,
                        Err(error)=>("FAILED",None,String::new(),error.to_string()),
                    };
                    let mut last_error=None;
                    for attempt in 0..5 {
                        match Store::open(&path).and_then(|mut store| store.finish(&run,status,code,&stdout,&stderr,now())) {
                            Ok(()) => { last_error=None; break; }
                            Err(error) => {
                                last_error=Some(error);
                                if attempt<4 { tokio::time::sleep(Duration::from_secs(1)).await; }
                            }
                        }
                    }
                    if let Some(error)=last_error { return Err(error.into()); }
                    Ok(())
                });
            }
            tokio::select! { _=sleep(Duration::from_secs(1))=>{}, _=stop_requested(&mut stop)=>break }
        }
        Ok::<(),Box<dyn std::error::Error+Send+Sync>>(())
    }.await;
    stop_tx.send_replace(true);
    #[cfg(windows)]
    let _ = desktop.await;
    let mut task_error = None;
    while let Some(done) = tasks.join_next().await {
        match done {
            Ok(Ok(())) => {}
            Ok(Err(error)) => task_error = Some(error),
            Err(error) => task_error = Some(error.into()),
        }
    }
    store.set_state("worker_status", "stopped")?;
    log("Local scheduler stopped");
    result?;
    if let Some(error) = task_error {
        log(format!("Scheduled run task error: {error}"));
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn setup() -> (tempfile::TempDir, Store, LocalJob, i64) {
        let directory = tempfile::tempdir().unwrap();
        let store = Store::open(&database_path(directory.path())).unwrap();
        let current = 1_700_000_000;
        let mut job = LocalJob::default();
        job.name = "Test job".into();
        job.execution.command = "echo actual-output".into();
        job.schedule = Schedule::Interval {
            minutes: 1,
            first_at: current,
        };
        (directory, store, job, current)
    }

    #[test]
    fn atomic_slot_and_claim_are_deduplicated_across_connections() {
        let (directory, mut first, job, current) = setup();
        first.save(&job, current - 1).unwrap();
        let mut second = Store::open(&database_path(directory.path())).unwrap();
        first.materialize_due(current).unwrap();
        second.materialize_due(current).unwrap();
        assert_eq!(first.history(Some(&job.id), 10).unwrap().len(), 1);
        assert_eq!(first.jobs().unwrap()[0].next_due, Some(current + 60));
        assert!(first.claim(current).unwrap().is_some());
        assert!(second.claim(current).unwrap().is_none());
    }

    #[test]
    fn multiple_missed_slots_and_skip_policy_are_visible() {
        let (_directory, mut store, mut job, current) = setup();
        store.save(&job, current - 1).unwrap();
        store.materialize_due(current + 600).unwrap();
        let history = store.history(Some(&job.id), 10).unwrap();
        assert_eq!(history.len(), 1);
        assert_eq!(history[0].trigger, "CATCH_UP");
        assert_eq!(store.jobs().unwrap()[0].next_due, Some(current + 660));
        job.id = Uuid::new_v4().to_string();
        job.name = "Skip test".into();
        job.catch_up = CatchUp::Skip;
        store.save(&job, current - 1).unwrap();
        store.materialize_due(current + 600).unwrap();
        assert_eq!(
            store.history(Some(&job.id), 10).unwrap()[0].status,
            "SKIPPED"
        );
    }

    #[test]
    fn pause_persists_and_manual_run_is_allowed() {
        let (directory, mut store, job, current) = setup();
        store.save(&job, current - 1).unwrap();
        store.set_state("paused", "1").unwrap();
        store.materialize_due(current).unwrap();
        assert!(store.history(Some(&job.id), 10).unwrap().is_empty());
        drop(store);
        let mut store = Store::open(&database_path(directory.path())).unwrap();
        assert!(store.paused().unwrap());
        store.queue_manual(&job.id, current).unwrap();
        assert!(store.claim(current).unwrap().is_some());
        assert!(store.queue_manual(&job.id, current + 1).is_err());
    }

    #[test]
    fn interruption_requires_review_or_retries_at_most_once() {
        for policy in [
            InterruptedPolicy::RequireReview,
            InterruptedPolicy::Skip,
            InterruptedPolicy::RetryOnRestart,
        ] {
            let (directory, mut store, mut job, current) = setup();
            job.interrupted = policy;
            store.save(&job, current - 1).unwrap();
            store.materialize_due(current).unwrap();
            let original = store.claim(current).unwrap().unwrap();
            drop(store);
            let mut store = Store::open(&database_path(directory.path())).unwrap();
            store.recover(current + 1).unwrap();
            assert_eq!(
                store.attempts(&original.id).unwrap()[0].status,
                "INTERRUPTED"
            );
            if policy == InterruptedPolicy::RetryOnRestart {
                let recovered = store.claim(current + 2).unwrap().unwrap();
                assert_ne!(original.id, recovered.id);
                store.recover(current + 3).unwrap();
                assert!(store.claim(current + 4).unwrap().is_none());
                assert_eq!(store.history(Some(&job.id), 10).unwrap().len(), 2);
            } else {
                assert!(store.claim(current + 2).unwrap().is_none());
                assert_eq!(store.history(Some(&job.id), 10).unwrap().len(), 1);
            }
        }
    }

    #[test]
    fn retry_delay_and_attempt_history_survive_restart() {
        let (directory, mut store, mut job, current) = setup();
        job.execution.retries = 1;
        job.execution.retry_delay_sec = 10;
        store.save(&job, current - 1).unwrap();
        store.materialize_due(current).unwrap();
        let first = store.claim(current).unwrap().unwrap();
        store
            .finish(&first, "FAILED", Some(7), "first", "error", current + 1)
            .unwrap();
        drop(store);
        let mut store = Store::open(&database_path(directory.path())).unwrap();
        store.recover(current + 2).unwrap();
        assert!(store.claim(current + 10).unwrap().is_none());
        let second = store.claim(current + 11).unwrap().unwrap();
        assert_eq!(first.id, second.id);
        assert_eq!(second.attempt, 2);
        store
            .finish(&second, "SUCCESS", Some(0), "second", "", current + 12)
            .unwrap();
        assert_eq!(
            store.history(Some(&job.id), 10).unwrap()[0].status,
            "SUCCESS"
        );
        let attempts = store.attempts(&first.id).unwrap();
        assert_eq!(attempts.len(), 2);
        assert_eq!(attempts[0].exit_code, Some(7));
        assert_eq!(attempts[1].stdout, "second");
    }

    #[test]
    fn schedule_types_produce_expected_future_slots() {
        let after = 1_700_000_000;
        assert_eq!(Schedule::Once { at: after }.next_after(after), None);
        assert_eq!(
            Schedule::Interval {
                minutes: 3,
                first_at: after - 60
            }
            .next_after(after),
            Some(after + 120)
        );
        let daily = Schedule::Daily { minute_of_day: 540 }
            .next_after(after)
            .unwrap();
        assert!(daily > after);
        assert!(daily - after <= 25 * 60 * 60);
        let weekly = Schedule::Weekly {
            minute_of_day: 540,
            weekdays: vec![1],
        }
        .next_after(after)
        .unwrap();
        assert_eq!(
            DateTime::from_timestamp(weekly, 0)
                .unwrap()
                .with_timezone(&Local)
                .weekday()
                .num_days_from_sunday(),
            1
        );
    }

    #[tokio::test]
    async fn offline_worker_executes_due_job_without_http() {
        let (directory, mut store, mut job, _) = setup();
        let current = now();
        job.schedule = Schedule::Once { at: current };
        store.save(&job, current - 1).unwrap();
        let (stop_tx, stop_rx) = watch::channel(false);
        let worker = tokio::spawn(run_local(
            directory.path().to_path_buf(),
            stop_rx,
            true,
            false,
        ));
        let deadline = std::time::Instant::now() + Duration::from_secs(10);
        loop {
            if let Some(run) = store.history(Some(&job.id), 1).unwrap().first() {
                if run.status == "SUCCESS" {
                    assert!(run.stdout.contains("actual-output"));
                    break;
                }
            }
            assert!(
                std::time::Instant::now() < deadline,
                "Offline command did not complete"
            );
            sleep(Duration::from_millis(100)).await;
        }
        stop_tx.send_replace(true);
        worker.await.unwrap().unwrap();
        assert!(store.jobs().unwrap()[0].next_due.is_none());
    }
}
