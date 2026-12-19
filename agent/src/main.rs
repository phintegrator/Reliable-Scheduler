#[cfg(windows)]
mod service;

#[cfg(windows)]
use reliable_scheduler_agent::process_tree;
use reliable_scheduler_agent::{
    config::{log, AgentConfig, AgentResult, Arguments},
    execution::{run_job, stop_requested, ResultReport, Run},
};
use reqwest::Client;
use serde::Deserialize;
use std::{env, fs, io::Write, path::Path, time::Duration};
use tokio::{
    sync::watch,
    time::{sleep, timeout},
};

#[derive(Deserialize)]
struct Claim {
    run: Option<Run>,
}
#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct Delivery {
    id: String,
    payload: String,
    alert_rule: DeliveryRule,
}

#[derive(Deserialize)]
struct DeliveryRule {
    channel: String,
    target: String,
}

#[derive(Deserialize)]
struct DeliveryClaim {
    delivery: Option<Delivery>,
}

async fn deliver_alert(
    client: &Client,
    base: &str,
    key: &str,
) -> Result<(), Box<dyn std::error::Error>> {
    let claim = client
        .post(format!("{base}/api/agent/delivery-claim"))
        .header("x-api-key", key)
        .send()
        .await?
        .error_for_status()?
        .json::<DeliveryClaim>()
        .await?;
    let Some(delivery) = claim.delivery else {
        return Ok(());
    };
    let response_code = match serde_json::from_str::<serde_json::Value>(&delivery.payload) {
        Ok(payload) => {
            let body = if delivery.alert_rule.channel == "SLACK" {
                serde_json::json!({ "text": format!("Cadence alert: {}", payload) })
            } else {
                payload
            };
            // The agent key must only be sent to the control plane.
            client
                .post(&delivery.alert_rule.target)
                .json(&body)
                .send()
                .await
                .ok()
                .map(|response| response.status().as_u16())
        }
        Err(_) => None,
    };
    let report = serde_json::json!({ "id": delivery.id, "responseCode": response_code });
    loop {
        let result = client
            .post(format!("{base}/api/agent/delivery-complete"))
            .header("x-api-key", key)
            .json(&report)
            .send()
            .await;
        match result {
            Ok(response) if response.status().is_success() => break,
            Ok(response) if response.status().is_client_error() => {
                return Err(format!("Delivery result rejected: {}", response.status()).into());
            }
            _ => sleep(Duration::from_secs(5)).await,
        }
    }
    log(format!(
        "Alert delivery {}: {:?}",
        delivery.id, response_code
    ));
    Ok(())
}

fn pending_path(config: &AgentConfig) -> Option<std::path::PathBuf> {
    config
        .state_dir
        .as_ref()
        .map(|directory| directory.join("pending-run.json"))
}

fn save_report(path: &Path, report: &ResultReport) -> AgentResult<()> {
    let directory = path.parent().ok_or("Missing report directory")?;
    fs::create_dir_all(directory)?;
    let mut file = tempfile::NamedTempFile::new_in(directory)?;
    serde_json::to_writer(file.as_file_mut(), report)?;
    file.flush()?;
    file.as_file().sync_all()?;
    file.persist(path)?;
    Ok(())
}

fn preserve_rejected_report(config: &AgentConfig) -> AgentResult<()> {
    if let Some(path) = pending_path(config) {
        let timestamp = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)?
            .as_millis();
        fs::rename(
            &path,
            path.with_file_name(format!("rejected-run-{timestamp}.json")),
        )?;
    }
    Ok(())
}

#[derive(Deserialize)]
struct CompletionAck {
    status: String,
}

async fn send_report(
    client: &Client,
    config: &AgentConfig,
    report: &ResultReport,
    stop: &mut watch::Receiver<bool>,
) -> AgentResult<bool> {
    loop {
        let stopping = *stop.borrow();
        let request = client
            .post(format!("{}/api/agent/complete", config.url))
            .header("x-api-key", &config.key)
            .json(report);
        let result = if stopping {
            timeout(Duration::from_secs(5), request.send()).await.ok()
        } else {
            tokio::select! {
                response = request.send() => Some(response),
                _ = stop_requested(stop) => continue,
            }
        };
        match result {
            Some(Ok(response)) if response.status().is_success() => {
                match response.json::<CompletionAck>().await {
                    Ok(ack) if ack.status == report.status => {
                        log(format!("{}: {}", report.id, report.status));
                        return Ok(true);
                    }
                    Ok(ack)
                        if matches!(
                            ack.status.as_str(),
                            "SUCCESS" | "FAILED" | "TIMEOUT" | "INTERRUPTED" | "SKIPPED"
                        ) =>
                    {
                        preserve_rejected_report(config)?;
                        log(format!(
                            "Run {} already recorded as {}; local result {} requires review",
                            report.id, ack.status, report.status
                        ));
                        return Ok(true);
                    }
                    _ if stopping => return Ok(false),
                    _ => log("Invalid completion acknowledgement; retaining report"),
                }
            }
            Some(Ok(response)) if response.status() == reqwest::StatusCode::NOT_FOUND => {
                // The job may have been deleted, or the claiming key replaced.
                // Preserve the result for review without blocking all future jobs.
                preserve_rejected_report(config)?;
                log(format!(
                    "Run {} completion rejected (404); result requires review",
                    report.id
                ));
                return Ok(true);
            }
            Some(Ok(response)) if response.status().is_client_error() => {
                if stopping {
                    return Ok(false);
                }
                return Err(format!("Completion rejected: {}", response.status()).into());
            }
            _ if stopping => return Ok(false),
            _ => {
                log("Run completion not acknowledged; retrying");
            }
        }
        tokio::select! {
            _ = sleep(Duration::from_secs(5)) => {},
            _ = stop_requested(stop) => {},
        }
    }
}

async fn sync_local_reports(
    config: &AgentConfig,
    directory: &Path,
    mut stop: watch::Receiver<bool>,
) -> AgentResult<()> {
    use reliable_scheduler_agent::local::{database_path, Store};
    #[derive(Deserialize)]
    #[serde(rename_all = "camelCase")]
    struct Identity {
        workspace_id: String,
    }
    #[derive(Deserialize)]
    #[serde(rename_all = "camelCase")]
    struct Ack {
        accepted: bool,
        run_id: String,
    }
    let client = Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .timeout(Duration::from_secs(30))
        .build()?;
    let host = env::var("COMPUTERNAME")
        .or_else(|_| env::var("HOSTNAME"))
        .unwrap_or_else(|_| "agent".into());
    let path = database_path(directory);
    loop {
        let round = async {
            let identity = client
                .get(format!("{}/api/agent/status", config.url))
                .header("x-api-key", &config.key)
                .send()
                .await?
                .error_for_status()?
                .json::<Identity>()
                .await?;
            let target = format!("{}|{}", config.url, identity.workspace_id);
            let (client_id, reports) = Store::open(&path)?.report_batch(&target)?;
            for report in reports {
                let ack = client
                    .post(format!("{}/api/agent/local-report", config.url))
                    .header("x-api-key", &config.key)
                    .json(&serde_json::json!({"clientId":client_id,"host":host,"run":report}))
                    .send()
                    .await?
                    .error_for_status()?
                    .json::<Ack>()
                    .await?;
                if !ack.accepted || ack.run_id != report.id {
                    return Err("Invalid local report acknowledgement".into());
                }
                Store::open(&path)?.acknowledge_report(&report.id, &target)?;
            }
            Ok::<(), Box<dyn std::error::Error + Send + Sync>>(())
        };
        tokio::select! {
            _ = stop_requested(&mut stop) => return Ok(()),
            result = round => {
                let status = match result { Ok(()) => "connected".into(), Err(error) => { log(format!("Local reporting postponed: {error}")); error.to_string() } };
                if let Ok(store) = Store::open(&path) {
                    if let Err(error) = store.set_state("report_status", &status).and_then(|_| store.set_state("report_checked_at", &reliable_scheduler_agent::local::now().to_string())) {
                        log(format!("Reporting status could not be saved: {error}"));
                    }
                }
            },
        }
        tokio::select! {
            _ = stop_requested(&mut stop) => return Ok(()),
            _ = sleep(Duration::from_secs(10)) => {},
        }
    }
}

pub async fn run_agent(config: AgentConfig, mut stop: watch::Receiver<bool>) -> AgentResult<()> {
    #[cfg(windows)]
    if config.state_dir.is_some() {
        // Some host process supervisors already enforce a job object. Retain
        // the per-attempt containment if the outer job cannot be created.
        if let Err(error) = process_tree::contain_agent() {
            log(format!("Outer process containment unavailable: {error}"));
        }
    }
    let Some(directory) = config.state_dir.clone() else {
        return run_remote(&config, stop).await;
    };
    if config.local_only {
        return reliable_scheduler_agent::local::run_local(
            directory,
            stop,
            config.standalone,
            false,
        )
        .await;
    }

    // A control-plane outage or rejected remote key must not prevent local jobs.
    let local =
        reliable_scheduler_agent::local::run_local(directory.clone(), stop.clone(), false, true);
    let reporter = sync_local_reports(&config, &directory, stop.clone());
    let remote = async {
        loop {
            if *stop.borrow() {
                return Ok::<(), Box<dyn std::error::Error + Send + Sync>>(());
            }
            match run_remote(&config, stop.clone()).await {
                Ok(()) => return Ok::<(), Box<dyn std::error::Error + Send + Sync>>(()),
                Err(error) => log(format!(
                    "Remote worker error; retrying in 15 seconds: {error}"
                )),
            }
            tokio::select! {
                _ = sleep(Duration::from_secs(15)) => {},
                _ = stop_requested(&mut stop) => return Ok::<(), Box<dyn std::error::Error + Send + Sync>>(()),
            }
        }
    };
    let network = async {
        let (remote_result, report_result) = tokio::join!(remote, reporter);
        remote_result?;
        report_result
    };
    tokio::pin!(local, network);
    tokio::select! {
        result = &mut local => { result?; network.await },
        result = &mut network => { result?; local.await },
    }
}

async fn run_remote(config: &AgentConfig, mut stop: watch::Receiver<bool>) -> AgentResult<()> {
    let host = env::var("COMPUTERNAME")
        .or_else(|_| env::var("HOSTNAME"))
        .unwrap_or_else(|_| "agent".into());
    let client = Client::builder()
        .redirect(reqwest::redirect::Policy::none())
        .timeout(Duration::from_secs(30))
        .build()?;
    log(format!(
        "Agent starting as {host}; control plane {}",
        config.url
    ));
    let pending = pending_path(&config);
    if let Some(path) = &pending {
        if let Some(directory) = path.parent() {
            fs::create_dir_all(directory)?;
        }
        if path.exists() {
            let report: ResultReport = serde_json::from_reader(fs::File::open(path)?)?;
            log(format!("Recovering pending report {}", report.id));
            if !send_report(&client, &config, &report, &mut stop).await? {
                return Ok(());
            }
            if path.exists() {
                fs::remove_file(path)?;
            }
        }
    }

    loop {
        let request = client
            .post(format!("{}/api/agent/claim", config.url))
            .header("x-api-key", &config.key)
            .send();
        let claim = tokio::select! {
            biased;
            _ = stop_requested(&mut stop) => break,
            result = request => result,
        };
        match claim {
            Ok(response) if response.status().is_success() => {
                match response.json::<Claim>().await {
                    Ok(Claim { run: Some(run) }) => {
                        log(format!("Executing {}", run.id));
                        let report = run_job(run, &host, &mut stop).await;
                        if let Some(path) = &pending {
                            save_report(path, &report)?;
                        }
                        if !send_report(&client, &config, &report, &mut stop).await? {
                            log("Agent stopping; completion was not acknowledged");
                            break;
                        }
                        if let Some(path) = &pending {
                            if path.exists() {
                                fs::remove_file(path)?;
                            }
                        }
                    }
                    Ok(Claim { run: None }) => {}
                    Err(error) => log(format!("Invalid claim response: {error}")),
                }
            }
            Ok(response) if response.status().is_client_error() => {
                return Err(format!("Claim rejected: {}", response.status()).into())
            }
            Ok(response) => log(format!("Claim failed: {}", response.status())),
            Err(error) => log(format!("Connection failed: {error}")),
        }
        tokio::select! {
            biased;
            _ = stop_requested(&mut stop) => break,
            result = deliver_alert(&client, &config.url, &config.key) => {
                if let Err(error) = result {
                    log(format!("Alert delivery poll failed: {error}"));
                }
            }
        }
        tokio::select! {
            _ = stop_requested(&mut stop) => break,
            _ = sleep(Duration::from_secs(5)) => {},
        }
    }
    log("Agent stopped");
    Ok(())
}

fn main() -> AgentResult<()> {
    let args = Arguments::parse()?;
    if args.service {
        #[cfg(windows)]
        return service::dispatch();
        #[cfg(not(windows))]
        return Err("Native service mode is available on Windows".into());
    }
    let config = if args.local {
        let directory = args
            .state_dir
            .unwrap_or_else(reliable_scheduler_agent::local::standalone_directory);
        if std::env::var_os("RELIABLE_SCHEDULER_PIPE").is_some() {
            reliable_scheduler_agent::config::init_service_log(&directory.join("agent.json"))?;
        }
        AgentConfig::standalone(directory)
    } else {
        AgentConfig::load(args.config.as_deref())?
    };
    if args.check {
        println!("Agent configuration valid");
        return Ok(());
    }
    let runtime = tokio::runtime::Builder::new_multi_thread()
        .enable_all()
        .build()?;
    runtime.block_on(async {
        let (stop_tx, stop_rx) = watch::channel(false);
        tokio::spawn(async move {
            if tokio::signal::ctrl_c().await.is_ok() {
                stop_tx.send_replace(true);
            }
        });
        run_agent(config, stop_rx).await
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use reliable_scheduler_agent::execution::{execute, Job};

    #[tokio::test]
    async fn stop_interrupts_running_command() {
        let (stop_tx, mut stop_rx) = watch::channel(false);
        let job = Job {
            command: if cfg!(windows) {
                "ping -n 30 127.0.0.1 > nul"
            } else {
                "sleep 30"
            }
            .into(),
            program: None,
            arguments: String::new(),
            working_dir: None,
            timeout_sec: 60,
            retries: 0,
            retry_delay_sec: 0,
        };
        tokio::spawn(async move {
            sleep(Duration::from_millis(200)).await;
            stop_tx.send_replace(true);
        });
        let result = timeout(Duration::from_secs(10), execute(&job, &mut stop_rx))
            .await
            .expect("shutdown should terminate the command promptly")
            .expect("command should launch");
        assert_eq!(result.0, "INTERRUPTED");
    }
}
