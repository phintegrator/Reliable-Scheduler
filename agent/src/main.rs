#[cfg(windows)]
mod service;

#[cfg(windows)]
use reliable_scheduler_agent::process_tree;
use reliable_scheduler_agent::{
    config::{log, AgentConfig, AgentResult, Arguments},
    execution::{run_job, stop_requested, ResultReport, Run},
};
use reqwest::{Client, Url};
use serde::Deserialize;
use std::{
    env, fs, io::Write,
    net::{IpAddr, Ipv4Addr, ToSocketAddrs},
    path::Path,
    time::Duration,
};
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

fn is_private_ip(ip: IpAddr) -> bool {
    match ip {
        IpAddr::V4(v4) => {
            let [a, b, ..] = v4.octets();
            a == 0
                || a == 10
                || a == 127
                || a >= 224
                || (a == 169 && b == 254)
                || (a == 172 && (16..=31).contains(&b))
                || (a == 192 && b == 168)
                || (a == 100 && (64..=127).contains(&b))
                || (a == 198 && (b == 18 || b == 19))
        }
        IpAddr::V6(v6) => {
            let first = v6.segments()[0];
            let mapped = v6.segments().iter().enumerate().all(|(i, segment)| {
                if i < 5 {
                    *segment == 0
                } else if i == 5 {
                    *segment == 0xffff
                } else {
                    true
                }
            });
            if mapped {
                let s = v6.segments();
                let v4 = Ipv4Addr::new((s[6] >> 8) as u8, s[6] as u8, (s[7] >> 8) as u8, s[7] as u8);
                return is_private_ip(IpAddr::V4(v4));
            }
            v6.is_loopback()
                || v6.is_unspecified()
                || v6.is_multicast()
                || (first & 0xfe00) == 0xfc00
                || (first & 0xffc0) == 0xfe80
        }
    }
}

fn validate_delivery_target(raw: &str, channel: &str) -> Result<String, String> {
    let allow_local = env::var("ALLOW_PRIVATE_WEBHOOKS").ok().as_deref() == Some("1");
    let url = Url::parse(raw).map_err(|_| "target is not a valid URL".to_string())?;
    if !url.username().is_empty() || url.password().is_some() {
        return Err("target must not contain credentials".into());
    }
    if channel == "SLACK" {
        if url.scheme() != "https" || url.host_str() != Some("hooks.slack.com") {
            return Err("Slack target must be https://hooks.slack.com".into());
        }
    } else {
        if url.scheme() != "https" && !(allow_local && url.scheme() == "http") {
            return Err("webhook target must use HTTPS".into());
        }
        if url.scheme() == "http" && !allow_local {
            return Err("plain HTTP targets are disabled".into());
        }
    }
    if !allow_local {
        let host = url.host_str().ok_or_else(|| "target is missing a host".to_string())?;
        let port = url.port_or_known_default().unwrap_or(443);
        let addresses = (host, port)
            .to_socket_addrs()
            .map_err(|_| format!("could not resolve target host {host}"))?;
        let mut resolved = false;
        for address in addresses {
            resolved = true;
            if is_private_ip(address.ip()) {
                return Err("target resolves to a private or loopback address".into());
            }
        }
        if !resolved {
            return Err("target did not resolve to an address".into());
        }
    }
    Ok(url.to_string())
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
            match validate_delivery_target(&delivery.alert_rule.target, &delivery.alert_rule.channel) {
                Ok(target) => client
                    .post(&target)
                    .json(&body)
                    .send()
                    .await
                    .ok()
                    .map(|response| response.status().as_u16()),
                Err(error) => {
                    log(format!("Alert delivery {} blocked: {error}", delivery.id));
                    None
                }
            }
        }
        Err(_) => None,
    };
    let report = serde_json::json!({ "id": delivery.id, "responseCode": response_code });
    let mut last_error = None;
    let mut acknowledged = false;
    for attempt in 0..5u32 {
        match client
            .post(format!("{base}/api/agent/delivery-complete"))
            .header("x-api-key", key)
            .json(&report)
            .send()
            .await
        {
            Ok(response) if response.status().is_success() => {
                acknowledged = true;
                last_error = None;
                break;
            }
            Ok(response) if response.status().is_client_error() => {
                return Err(format!("Delivery result rejected: {}", response.status()).into());
            }
            Ok(response) => last_error = Some(format!("control plane returned {}", response.status())),
            Err(error) => last_error = Some(error.to_string()),
        }
        if attempt < 4 {
            sleep(Duration::from_secs(1u64 << attempt.min(3))).await;
        }
    }
    if !acknowledged {
        return Err(format!(
            "Delivery result was not acknowledged; it will be retried or expired by lease: {}",
            last_error.unwrap_or_else(|| "unknown error".into())
        )
        .into());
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
            let jobs = Store::open(&path)?
                .jobs()?
                .into_iter()
                .map(|job| {
                    serde_json::json!({
                        "id": job.definition.id,
                        "name": job.definition.name,
                        "enabled": job.definition.enabled,
                        "schedule": job.definition.schedule.describe()
                    })
                })
                .collect::<Vec<_>>();
            let snapshot = client
                .post(format!("{}/api/agent/local-jobs", config.url))
                .header("x-api-key", &config.key)
                .json(&serde_json::json!({"clientId":client_id,"host":host,"jobs":jobs}))
                .send()
                .await?;
            // Older control planes can still accept durable run reports.
            if snapshot.status() != reqwest::StatusCode::NOT_FOUND {
                snapshot.error_for_status()?;
            }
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
