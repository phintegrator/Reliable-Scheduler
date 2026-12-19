use reliable_scheduler_agent::config::{
    init_service_log, log, AgentConfig, AgentResult, Arguments,
};
use std::{ffi::OsString, time::Duration};
use tokio::sync::watch;
use windows_service::{
    define_windows_service,
    service::{
        ServiceControl, ServiceControlAccept, ServiceExitCode, ServiceState, ServiceStatus,
        ServiceType,
    },
    service_control_handler::{self, ServiceControlHandlerResult},
    service_dispatcher,
};

pub const SERVICE_NAME: &str = "ReliableSchedulerAgent";
define_windows_service!(ffi_service_main, service_main);

pub fn dispatch() -> AgentResult<()> {
    service_dispatcher::start(SERVICE_NAME, ffi_service_main)?;
    Ok(())
}

fn status(state: ServiceState, exit_code: u32) -> ServiceStatus {
    let pending = matches!(
        state,
        ServiceState::StartPending | ServiceState::StopPending
    );
    ServiceStatus {
        service_type: ServiceType::OWN_PROCESS,
        current_state: state,
        controls_accepted: if state == ServiceState::Running {
            ServiceControlAccept::STOP | ServiceControlAccept::SHUTDOWN
        } else {
            ServiceControlAccept::empty()
        },
        exit_code: ServiceExitCode::Win32(exit_code),
        checkpoint: if pending { 1 } else { 0 },
        wait_hint: if pending {
            Duration::from_secs(45)
        } else {
            Duration::ZERO
        },
        process_id: None,
    }
}

fn service_main(_arguments: Vec<OsString>) {
    let (stop_tx, stop_rx) = watch::channel(false);
    let handler = move |control| match control {
        ServiceControl::Stop | ServiceControl::Shutdown => {
            stop_tx.send_replace(true);
            ServiceControlHandlerResult::NoError
        }
        ServiceControl::Interrogate => ServiceControlHandlerResult::NoError,
        _ => ServiceControlHandlerResult::NotImplemented,
    };
    let Ok(handle) = service_control_handler::register(SERVICE_NAME, handler) else {
        return;
    };
    let _ = handle.set_service_status(status(ServiceState::StartPending, 0));
    let result = (|| -> AgentResult<()> {
        let args = Arguments::parse()?;
        let config_path = args
            .config
            .as_deref()
            .ok_or("Service config path missing")?;
        init_service_log(config_path)?;
        let config = AgentConfig::load(Some(config_path))?;
        std::env::set_var("RELIABLE_SCHEDULER_PIPE", "ReliableSchedulerAgent");
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .enable_all()
            .build()?;
        handle.set_service_status(status(ServiceState::Running, 0))?;

        // Announce StopPending immediately while the worker terminates active work
        // and persists any result that could not be posted before shutdown.
        let mut monitor = stop_rx.clone();
        runtime.block_on(async {
            let worker = crate::run_agent(config, stop_rx);
            tokio::pin!(worker);
            tokio::select! {
                result = &mut worker => result,
                _ = crate::stop_requested(&mut monitor) => {
                    let _ = handle.set_service_status(status(ServiceState::StopPending, 0));
                    match tokio::time::timeout(Duration::from_secs(40), &mut worker).await {
                        Ok(result) => result,
                        Err(_) => {
                            log("Shutdown exceeded 40 seconds; pending report will be retried on restart.");
                            Ok(())
                        }
                    }
                }
            }
        })
    })();
    if let Err(error) = &result {
        log(format!("Service terminated: {error}"));
    }
    let _ = handle.set_service_status(status(
        ServiceState::Stopped,
        if result.is_ok() { 0 } else { 1 },
    ));
}
