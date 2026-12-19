#[cfg(windows)]
use crate::process_tree;
use serde::{Deserialize, Serialize};
use std::{
    io::Read,
    process::Stdio,
    time::{Duration, Instant},
};
use tokio::{
    process::Command,
    sync::watch,
    time::{sleep, timeout},
};

#[cfg(windows)]
struct SleepGuard {
    signal: Option<std::sync::mpsc::Sender<()>>,
    thread: Option<std::thread::JoinHandle<()>>,
}
#[cfg(windows)]
impl SleepGuard {
    fn new() -> Self {
        use windows_sys::Win32::System::Power::{
            SetThreadExecutionState, ES_CONTINUOUS, ES_SYSTEM_REQUIRED,
        };
        let (signal, receiver) = std::sync::mpsc::channel();
        let thread = std::thread::spawn(move || {
            unsafe {
                SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
            }
            let _ = receiver.recv();
            unsafe {
                SetThreadExecutionState(ES_CONTINUOUS);
            }
        });
        Self {
            signal: Some(signal),
            thread: Some(thread),
        }
    }
}
#[cfg(windows)]
impl Drop for SleepGuard {
    fn drop(&mut self) {
        self.signal.take();
        if let Some(thread) = self.thread.take() {
            let _ = thread.join();
        }
    }
}
#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct Job {
    pub command: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub program: Option<String>,
    #[serde(default)]
    pub arguments: String,
    pub working_dir: Option<String>,
    pub timeout_sec: u64,
    pub retries: u32,
    pub retry_delay_sec: u64,
}

#[derive(Deserialize)]
pub struct Run {
    pub id: String,
    pub job: Job,
}

#[derive(Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ResultReport {
    pub id: String,
    pub status: String,
    pub attempts: u32,
    pub duration_ms: u64,
    pub exit_code: Option<i32>,
    pub stdout: String,
    pub stderr: String,
    pub host: String,
}

fn read_log(mut file: std::fs::File) -> String {
    let mut bytes = Vec::new();
    let _ = Read::by_ref(&mut file).take(20_000).read_to_end(&mut bytes);
    String::from_utf8_lossy(&bytes).into_owned()
}

pub async fn stop_requested(stop: &mut watch::Receiver<bool>) {
    let _ = stop.wait_for(|requested| *requested).await;
}

pub async fn execute(
    job: &Job,
    stop: &mut watch::Receiver<bool>,
) -> std::io::Result<(&'static str, Option<i32>, String, String)> {
    #[cfg(windows)]
    let _sleep_guard = SleepGuard::new();
    let stdout = tempfile::tempfile()?;
    let stderr = tempfile::tempfile()?;
    #[cfg(windows)]
    let mut command = {
        if let Some(program) = &job.program {
            let mut command = Command::new(program);
            command.raw_arg(&job.arguments);
            command
        } else {
            let mut command = Command::new("cmd.exe");
            command.args(["/D", "/S", "/C"]);
            command.raw_arg(format!("\"{}\"", job.command));
            command
        }
    };
    #[cfg(not(windows))]
    let mut command = {
        let mut command = Command::new("sh");
        command.args(["-c", &job.command]);
        command
    };
    if let Some(dir) = &job.working_dir {
        command.current_dir(dir);
    } else if let Some(program) = &job.program {
        if let Some(parent) = std::path::Path::new(program).parent() {
            command.current_dir(parent);
        }
    }
    command
        .env_remove("CADENCE_AGENT_KEY")
        .stdin(Stdio::null())
        .stdout(stdout.try_clone()?)
        .stderr(stderr.try_clone()?)
        .kill_on_drop(true);
    #[cfg(unix)]
    command.process_group(0);
    #[cfg(windows)]
    let mut tree = Some(process_tree::ProcessTree::new()?);
    let mut child = command.spawn()?;
    #[cfg(windows)]
    if let Some(handle) = child.raw_handle() {
        if let Err(error) = tree.as_ref().unwrap().attach(handle) {
            if child.try_wait()?.is_none() {
                let _ = child.kill().await;
                return Err(error);
            }
        }
    }
    let outcome = tokio::select! {
        biased;
        result = timeout(Duration::from_secs(job.timeout_sec), child.wait()) => Some(result),
        _ = stop_requested(stop) => None,
    };
    let (status, code) = match outcome {
        Some(Ok(result)) => {
            let exit = result?;
            (
                if exit.success() { "SUCCESS" } else { "FAILED" },
                exit.code(),
            )
        }
        outcome => {
            #[cfg(windows)]
            drop(tree.take());
            #[cfg(unix)]
            if let Some(pid) = child.id() {
                let _ = timeout(
                    Duration::from_secs(5),
                    Command::new("kill")
                        .args(["-KILL", "--", &format!("-{pid}")])
                        .output(),
                )
                .await;
            }
            let _ = timeout(Duration::from_secs(5), child.kill()).await;
            (
                if outcome.is_none() {
                    "INTERRUPTED"
                } else {
                    "TIMEOUT"
                },
                None,
            )
        }
    };
    #[cfg(windows)]
    drop(tree);
    use std::io::{Seek, SeekFrom};
    let mut stdout = stdout;
    let mut stderr = stderr;
    stdout.seek(SeekFrom::Start(0))?;
    stderr.seek(SeekFrom::Start(0))?;
    Ok((status, code, read_log(stdout), read_log(stderr)))
}

pub async fn run_job(run: Run, host: &str, stop: &mut watch::Receiver<bool>) -> ResultReport {
    let start = Instant::now();
    let mut report = ResultReport {
        id: run.id,
        status: "FAILED".into(),
        attempts: 0,
        duration_ms: 0,
        exit_code: None,
        stdout: String::new(),
        stderr: String::new(),
        host: host.to_owned(),
    };
    for attempt in 0..=run.job.retries {
        if *stop.borrow() {
            report.status = "INTERRUPTED".into();
            break;
        }
        report.attempts = attempt + 1;
        match execute(&run.job, stop).await {
            Ok((status, code, stdout, stderr)) => {
                report.status = status.into();
                report.exit_code = code;
                report.stdout = stdout;
                report.stderr = stderr;
            }
            Err(error) => {
                report.status = "FAILED".into();
                report.exit_code = None;
                report.stdout.clear();
                report.stderr = error.to_string();
            }
        }
        if matches!(report.status.as_str(), "SUCCESS" | "INTERRUPTED") {
            break;
        }
        if attempt < run.job.retries {
            tokio::select! {
                _ = sleep(Duration::from_secs(run.job.retry_delay_sec)) => {},
                _ = stop_requested(stop) => { report.status = "INTERRUPTED".into(); break; }
            }
        }
    }
    report.duration_ms = start.elapsed().as_millis().min(i32::MAX as u128) as u64;
    report
}
