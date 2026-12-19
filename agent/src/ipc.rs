use crate::{
    config::{log, AgentResult},
    execution::{stop_requested, Job},
    local::{database_path, now, CatchUp, InterruptedPolicy, LocalJob, Schedule, Store},
};
use chrono::{DateTime, Local, Timelike, Utc};
use serde_json::{json, Value};
use std::{io, path::Path, time::Duration};
use tokio::{
    io::{AsyncBufReadExt, AsyncWriteExt, BufReader},
    net::windows::named_pipe::{NamedPipeServer, ServerOptions},
    sync::watch,
    time::{sleep, timeout},
};

fn date(value: Option<i64>) -> Option<DateTime<Utc>> {
    value.and_then(|v| DateTime::from_timestamp(v, 0))
}
fn local_date(value: Option<i64>) -> Option<DateTime<Local>> {
    date(value).map(|time| time.with_timezone(&Local))
}
fn timestamp(value: &Value) -> AgentResult<i64> {
    Ok(serde_json::from_value::<DateTime<Utc>>(value.clone())?.timestamp())
}
fn text<'a>(value: &'a Value, field: &str) -> AgentResult<&'a str> {
    value[field]
        .as_str()
        .ok_or_else(|| format!("Missing {field}").into())
}
fn number(value: &Value, field: &str) -> AgentResult<u64> {
    value[field]
        .as_u64()
        .ok_or_else(|| format!("Invalid {field}").into())
}
fn status(value: &str) -> Option<u8> {
    Some(match value {
        "RUNNING" => 0,
        "SUCCESS" => 1,
        "FAILED" => 2,
        "TIMEOUT" => 3,
        "INTERRUPTED" => 4,
        "SKIPPED" => 5,
        "QUEUED" => 6,
        "RETRY_WAIT" => 7,
        _ => return None,
    })
}
fn clock(minute: u32) -> String {
    format!("{:02}:{:02}:00", minute / 60, minute % 60)
}
fn minute(value: &Value) -> AgentResult<u32> {
    let time = chrono::NaiveTime::parse_from_str(text(value, "localTime")?, "%H:%M:%S%.f")?;
    Ok(time.hour() * 60 + time.minute())
}
fn job_json(job: &LocalJob, due: Option<i64>, last: Option<&str>, last_run: Option<i64>) -> Value {
    let schedule = match &job.schedule {
        Schedule::Once { at } => json!({"$type":"once","atUtc":date(Some(*at))}),
        Schedule::Interval { minutes, first_at } => {
            json!({"$type":"interval","intervalMinutes":minutes,"firstRunUtc":date(Some(*first_at))})
        }
        Schedule::Daily { minute_of_day } => {
            json!({"$type":"daily","localTime":clock(*minute_of_day)})
        }
        Schedule::Weekly {
            minute_of_day,
            weekdays,
        } => json!({"$type":"weekly","localTime":clock(*minute_of_day),"days":weekdays}),
    };
    let (program, arguments) = match &job.execution.program {
        Some(program) => (program.clone(), job.execution.arguments.clone()),
        None => (
            format!(
                "{}\\System32\\cmd.exe",
                std::env::var("SystemRoot").unwrap_or_else(|_| "C:\\Windows".into())
            ),
            format!("/D /S /C \"{}\"", job.execution.command),
        ),
    };
    json!({"id":job.id,"name":job.name,"enabled":job.enabled,"schedule":schedule,"exePath":program,"arguments":arguments,
        "workingDirectory":job.execution.working_dir.as_deref().unwrap_or(""),"timeoutSeconds":job.execution.timeout_sec,
        "retryAttempts":job.execution.retries,"retryDelaySeconds":job.execution.retry_delay_sec,"catchUp":if job.catch_up==CatchUp::RunOnce{0}else{1},
        "interruptedRun":match job.interrupted{InterruptedPolicy::RequireReview=>0,InterruptedPolicy::RetryOnRestart=>1,InterruptedPolicy::Skip=>2},
        "nextRunUtc":date(due),"lastRunUtc":date(last_run),"lastStatus":last.and_then(status),"createdUtc":date(job.created_at.or(Some(0)))})
}
fn parse_job(value: &Value, previous: Option<&LocalJob>) -> AgentResult<LocalJob> {
    let schedule_value = &value["schedule"];
    let schedule = match text(schedule_value, "$type")? {
        "once" => Schedule::Once {
            at: timestamp(&schedule_value["atUtc"])?,
        },
        "interval" => Schedule::Interval {
            minutes: number(schedule_value, "intervalMinutes")?.try_into()?,
            first_at: if schedule_value["firstRunUtc"].is_null() {
                now()
            } else {
                timestamp(&schedule_value["firstRunUtc"])?
            },
        },
        "daily" => Schedule::Daily {
            minute_of_day: minute(schedule_value)?,
        },
        "weekly" => Schedule::Weekly {
            minute_of_day: minute(schedule_value)?,
            weekdays: serde_json::from_value(schedule_value["days"].clone())?,
        },
        _ => return Err("Unknown schedule type".into()),
    };
    let program = text(value, "exePath")?.to_owned();
    let arguments = text(value, "arguments")?.to_owned();
    let directory = text(value, "workingDirectory")?.trim();
    let mut execution = Job {
        command: format!("\"{program}\" {arguments}"),
        program: Some(program.clone()),
        arguments: arguments.clone(),
        working_dir: (!directory.is_empty()).then(|| directory.to_owned()),
        timeout_sec: number(value, "timeoutSeconds")?,
        retries: number(value, "retryAttempts")?.try_into()?,
        retry_delay_sec: number(value, "retryDelaySeconds")?,
    };
    if let Some(old) = previous.filter(|old| old.execution.program.is_none()) {
        let projection = job_json(old, None, None, None);
        if projection["exePath"] == program && projection["arguments"] == arguments {
            execution.program = None;
            execution.arguments = String::new();
            execution.command = old.execution.command.clone();
        }
    }
    Ok(LocalJob {
        id: uuid::Uuid::parse_str(text(value, "id")?)?.to_string(),
        created_at: previous.and_then(|job| job.created_at),
        name: text(value, "name")?.trim().to_owned(),
        enabled: value["enabled"].as_bool().ok_or("Missing enabled state")?,
        schedule,
        execution,
        catch_up: match number(value, "catchUp")? {
            0 => CatchUp::RunOnce,
            1 => CatchUp::Skip,
            _ => return Err("Invalid missed-slot policy".into()),
        },
        interrupted: match number(value, "interruptedRun")? {
            0 => InterruptedPolicy::RequireReview,
            1 => InterruptedPolicy::RetryOnRestart,
            2 => InterruptedPolicy::Skip,
            _ => return Err("Invalid interrupted-run policy".into()),
        },
    })
}
fn handle(
    store: &mut Store,
    command: &str,
    payload: &Value,
    standalone: bool,
) -> AgentResult<Value> {
    match command {
        "ping" => {
            let heartbeat=store.state("heartbeat")?.and_then(|s|s.parse::<i64>().ok());
            if store.state("worker_status")?.as_deref()!=Some("running") || heartbeat.is_none_or(|h|now().saturating_sub(h)>=6) {return Err("Scheduler heartbeat is unavailable or stale".into());}
            let reporting=store.state("reporting_enabled")?.as_deref()==Some("1");
            let report_checked_at=store.state("report_checked_at")?.and_then(|v|v.parse::<i64>().ok());
            let report_status=if !reporting {"local only".into()} else if report_checked_at.is_none_or(|checked|now().saturating_sub(checked)>45) {"waiting for reporting check".into()} else {store.state("report_status")?.unwrap_or_else(||"waiting for reporting check".into())};
            Ok(json!({"version":format!("Rust {}",env!("CARGO_PKG_VERSION")),"startedUtc":date(store.state("worker_started")?.and_then(|v|v.parse().ok())).unwrap_or_else(Utc::now),"lastTickUtc":date(heartbeat),"paused":store.paused()?,"jobCount":store.jobs()?.len(),"mode":if standalone{"Console"}else{"Service"},"reportStatus":report_status,"pendingReports":if reporting{store.pending_report_count()?}else{0}}))
        }
        "list-jobs" => {
            let mut rows=Vec::new();
            for summary in store.jobs()? {
                let last_run=summary.last_run_at;
                let last=summary.active_status.as_deref().or(summary.last_status.as_deref());
                let validation_error = summary.definition.validate().err().map(|error| error.to_string());
                rows.push(json!({"job":job_json(&summary.definition,summary.next_due,last,last_run),"scheduleText":summary.definition.schedule.describe(),"nextRunLocal":local_date(summary.next_due),"lastStatus":last.and_then(status),"lastRunLocal":local_date(last_run),"runningNow":summary.active,"validationError":validation_error}));
            }
            Ok(json!(rows))
        }
        "save-job" => {
            let id=uuid::Uuid::parse_str(text(payload,"id")?)?.to_string();
            let previous=store.jobs()?.into_iter().find(|j|j.definition.id==id);
            let job=parse_job(payload,previous.as_ref().map(|j|&j.definition))?;
            store.save(&job,now())?;
            let summary=store.jobs()?.into_iter().find(|j|j.definition.id==id).ok_or("Job disappeared after save")?;
            Ok(job_json(&summary.definition,summary.next_due,summary.last_status.as_deref(),summary.last_run_at))
        }
        "delete-job"=>{store.delete(text(payload,"jobId")?)?;Ok(Value::Null)}
        "set-enabled"=>{let id=text(payload,"jobId")?;let mut job=store.jobs()?.into_iter().find(|j|j.definition.id==id).ok_or("Job not found")?.definition;job.enabled=payload["enabled"].as_bool().ok_or("Missing enabled state")?;store.save(&job,now())?;Ok(Value::Null)}
        "run-now"=>Ok(json!({"runId":store.queue_manual(text(payload,"jobId")?,now())?})),
        "get-runs"=> {
            let rows=store.history(Some(text(payload,"jobId")?),number(payload,"limit")?.clamp(1,200) as usize)?;
            Ok(json!(rows.into_iter().map(|r| json!({"id":r.id,"jobId":r.job_id,"scheduledForUtc":date(Some(r.scheduled_at)),"startedUtc":date(r.started_at),"finishedUtc":date(r.finished_at),"status":status(&r.status),"attempts":r.attempts,"exitCode":r.exit_code,"detail":r.detail,"trigger":r.trigger,"retryAtUtc":date(store.retry_time(&r.id).ok().flatten())})).collect::<Vec<_>>()))
        }
        "get-attempts"=> {
            Ok(json!(store.attempts(text(payload,"runId")?)?.into_iter().map(|a|json!({"attempt":a.attempt,"status":status(&a.status),"startedUtc":date(Some(a.started_at)),"finishedUtc":date(a.finished_at),"exitCode":a.exit_code,"stdout":a.stdout,"stderr":a.stderr})).collect::<Vec<_>>()))
        }
        "pause" | "resume"=>{store.set_state("paused", if command=="pause"{"1"}else{"0"})?;Ok(Value::Null)}
        "stop-worker" if standalone => {store.set_state("worker_stop","1")?;Ok(Value::Null)}
        "get-events"=>Ok(json!(store.events(payload["lastEventId"].as_i64().unwrap_or(0))?)),
        "import-legacy"=>{Ok(json!(store.import_legacy(Path::new(text(payload,"path")?))?))}
        _=>Err(format!("Unknown command {command}").into()),
    }
}
fn create_pipe(name: &str, standalone: bool) -> io::Result<NamedPipeServer> {
    use windows_sys::Win32::{
        Foundation::LocalFree,
        Security::{
            Authorization::ConvertStringSecurityDescriptorToSecurityDescriptorW,
            SECURITY_ATTRIBUTES,
        },
    };
    // Service commands execute as LocalService. Restrict control to administrators and SYSTEM.
    // Standalone execution additionally grants the current pipe owner access.
    let acl = if standalone {
        "D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;OW)"
    } else {
        // Service SID for ReliableSchedulerAgent (sc.exe showsid).
        "D:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;S-1-5-80-2887851812-2183175915-1321906748-709421427-1689098872)(A;;RC;;;OW)"
    };
    let wide: Vec<u16> = acl.encode_utf16().chain(Some(0)).collect();
    let mut descriptor = std::ptr::null_mut();
    let converted = unsafe {
        ConvertStringSecurityDescriptorToSecurityDescriptorW(
            wide.as_ptr(),
            1,
            &mut descriptor,
            std::ptr::null_mut(),
        )
    };
    if converted == 0 {
        return Err(io::Error::last_os_error());
    }
    let mut attributes = SECURITY_ATTRIBUTES {
        nLength: std::mem::size_of::<SECURITY_ATTRIBUTES>() as u32,
        lpSecurityDescriptor: descriptor,
        bInheritHandle: 0,
    };
    let pipe = unsafe {
        ServerOptions::new()
            .first_pipe_instance(true)
            .reject_remote_clients(true)
            .create_with_security_attributes_raw(
                name,
                (&mut attributes as *mut SECURITY_ATTRIBUTES).cast(),
            )
    };
    unsafe {
        LocalFree(descriptor);
    }
    pipe
}
async fn serve_one(
    pipe: &mut NamedPipeServer,
    directory: &Path,
    standalone: bool,
) -> AgentResult<()> {
    let mut reader = BufReader::new(pipe);
    let mut line = Vec::new();
    // Read a capped line, even if the caller never sends a newline.
    loop {
        let buffer = reader.fill_buf().await?;
        if buffer.is_empty() {
            return Ok(());
        }
        let end = buffer.iter().position(|b| *b == b'\n');
        let count = end.map_or(buffer.len(), |i| i + 1);
        if line.len() + count > 1024 * 1024 {
            return Err("IPC request exceeds 1 MiB".into());
        }
        line.extend_from_slice(&buffer[..count]);
        reader.consume(count);
        if end.is_some() {
            break;
        }
    }
    let request: Value = serde_json::from_slice(&line)?;
    let id = request["id"].as_str().unwrap_or("");
    let result = Store::open(&database_path(directory)).and_then(|mut store| {
        handle(
            &mut store,
            text(&request, "command")?,
            &request["payload"],
            standalone,
        )
    });
    let response = match result {
        Ok(data) => json!({"id":id,"ok":true,"data":data}),
        Err(error) => json!({"id":id,"ok":false,"error":error.to_string()}),
    };
    let mut bytes = serde_json::to_vec(&response)?;
    bytes.push(b'\n');
    reader.get_mut().write_all(&bytes).await?;
    // A named-pipe disconnect discards unread data. Let the client finish
    // reading its response and close its end before recycling this instance.
    let _ = reader.fill_buf().await;
    Ok(())
}
pub async fn serve(directory: &Path, standalone: bool, mut stop: watch::Receiver<bool>) {
    let Some(name) = std::env::var_os("RELIABLE_SCHEDULER_PIPE") else {
        return;
    };
    let name = format!("\\\\.\\pipe\\{}", name.to_string_lossy());
    loop {
        if *stop.borrow() {
            return;
        }
        match create_pipe(&name, standalone) {
            Ok(mut pipe) => {
                log(format!("Desktop IPC ready: {name}"));
                loop {
                    tokio::select! {_ = stop_requested(&mut stop)=>return, result=pipe.connect()=>if let Err(error)=result{log(format!("IPC connect failed: {error}"));break;}}
                    tokio::select! {_ = stop_requested(&mut stop)=>return,result=timeout(Duration::from_secs(15),serve_one(&mut pipe,directory,standalone))=>if let Ok(Err(error))=result{log(format!("IPC request failed: {error}"));}}
                    if let Err(error) = pipe.disconnect() {
                        if error.raw_os_error() != Some(233) {
                            break;
                        }
                    }
                }
            }
            Err(error) => log(format!("Desktop IPC unavailable: {error}")),
        }
        tokio::select! {_ = stop_requested(&mut stop)=>return,_ = sleep(Duration::from_secs(3))=>{}}
    }
}
