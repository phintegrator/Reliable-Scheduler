use reliable_scheduler_agent::local::{
    database_path, now, InterruptedPolicy, LocalJob, Schedule, Store,
};
use std::{
    path::Path,
    process::{Child, Command, Stdio},
    thread::sleep,
    time::{Duration, Instant},
};

struct Worker(Child);

impl Worker {
    fn start(directory: &Path) -> Self {
        Self(
            Command::new(env!("CARGO_BIN_EXE_reliable-scheduler-agent"))
                .arg("--local")
                .arg("--state-dir")
                .arg(directory)
                .stdin(Stdio::null())
                .stdout(Stdio::null())
                .stderr(Stdio::null())
                .spawn()
                .expect("start actual Rust worker"),
        )
    }
}

impl Drop for Worker {
    fn drop(&mut self) {
        if self.0.try_wait().ok().flatten().is_none() {
            let _ = self.0.kill();
            let _ = self.0.wait();
        }
    }
}

fn wait_for(mut check: impl FnMut() -> bool, description: &str) {
    let deadline = Instant::now() + Duration::from_secs(15);
    while !check() {
        assert!(Instant::now() < deadline, "Timed out: {description}");
        sleep(Duration::from_millis(100));
    }
}

#[test]
fn abrupt_worker_restart_recovers_local_job_without_server() {
    let directory = tempfile::tempdir().unwrap();
    let marker = directory.path().join("started.txt");
    let mut store = Store::open(&database_path(directory.path())).unwrap();
    let mut job = LocalJob::default();
    job.name = "Restart recovery".into();
    job.schedule = Schedule::Once { at: now() };
    job.interrupted = InterruptedPolicy::RetryOnRestart;
    job.execution.timeout_sec = 60;
    job.execution.command = if cfg!(windows) {
        format!("powershell.exe -NoProfile -Command \"if (Test-Path '{}') {{ Write-Output 'recovered'; exit 0 }}; Set-Content '{}' 'started'; Start-Sleep -Seconds 30\"",marker.display(),marker.display())
    } else {
        format!(
            "if [ -f '{}' ]; then echo recovered; else touch '{}'; sleep 30; fi",
            marker.display(),
            marker.display()
        )
    };
    store.save(&job, now() - 1).unwrap();
    let mut worker = Worker::start(directory.path());
    wait_for(|| marker.exists(), "real child starts");
    worker.0.kill().unwrap();
    worker.0.wait().unwrap();
    let _restarted = Worker::start(directory.path());
    wait_for(
        || {
            store
                .history(Some(&job.id), 10)
                .unwrap()
                .iter()
                .any(|r| r.trigger == "RECOVERY" && r.status == "SUCCESS")
        },
        "recovery run after process termination",
    );
    let runs = store.history(Some(&job.id), 10).unwrap();
    assert_eq!(runs.len(), 2);
    assert!(runs.iter().any(|r| r.status == "INTERRUPTED"));
    assert!(runs.iter().any(|r| r.stdout.contains("recovered")));
    store.set_state("worker_stop", "1").unwrap();
    wait_for(
        || store.state("worker_status").unwrap().as_deref() == Some("stopped"),
        "graceful shutdown",
    );
}
