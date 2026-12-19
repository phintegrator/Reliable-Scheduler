use serde::Deserialize;
use std::{
    env, fs,
    io::{self, Write},
    path::{Path, PathBuf},
    sync::OnceLock,
    time::{SystemTime, UNIX_EPOCH},
};

pub type AgentResult<T> = Result<T, Box<dyn std::error::Error + Send + Sync>>;

static SERVICE_LOG: OnceLock<PathBuf> = OnceLock::new();

pub struct Arguments {
    pub service: bool,
    pub check: bool,
    pub config: Option<PathBuf>,
    pub local: bool,
    pub state_dir: Option<PathBuf>,
}

impl Arguments {
    pub fn parse() -> AgentResult<Self> {
        let mut result = Self {
            service: false,
            check: false,
            config: None,
            local: false,
            state_dir: None,
        };
        let mut args = env::args_os().skip(1);
        while let Some(arg) = args.next() {
            match arg.to_str() {
                Some("--service") => result.service = true,
                Some("--check-config") => result.check = true,
                Some("--local") => result.local = true,
                Some("--state-dir") => result.state_dir = Some(args.next().ok_or("Missing --state-dir path")?.into()),
                Some("--config") => {
                    result.config = Some(args.next().ok_or("Missing --config path")?.into());
                }
                _ => return Err(
                    "Usage: reliable-scheduler-agent [--service] [--config PATH] [--check-config] or --local [--state-dir PATH]"
                        .into(),
                ),
            }
        }
        if result.service && result.check {
            return Err("--service and --check-config cannot be used together".into());
        }
        if (result.service || result.config.is_some()) && result.local {
            return Err(
                "Use localOnly in the service configuration, or --local for a standalone worker"
                    .into(),
            );
        }
        if result.state_dir.is_some() && !result.local {
            return Err("--state-dir requires --local".into());
        }
        if result.service && result.config.is_none() {
            let program_data = env::var_os("ProgramData").ok_or("ProgramData is unavailable")?;
            result.config = Some(
                PathBuf::from(program_data)
                    .join("ReliableSchedulerAgent")
                    .join("agent.json"),
            );
        }
        Ok(result)
    }
}

#[derive(Deserialize)]
pub struct AgentConfig {
    #[serde(default)]
    pub url: String,
    #[serde(default)]
    pub key: String,
    #[serde(default, rename = "localOnly")]
    pub local_only: bool,
    #[serde(skip)]
    pub state_dir: Option<PathBuf>,
    #[serde(skip)]
    pub standalone: bool,
}

impl AgentConfig {
    pub fn load(path: Option<&Path>) -> AgentResult<Self> {
        let mut config = if let Some(path) = path {
            let bytes = fs::read(path)?;
            // Windows PowerShell can write a UTF-8 byte-order mark.
            let bytes = bytes.strip_prefix(&[0xef, 0xbb, 0xbf]).unwrap_or(&bytes);
            let mut config: Self = serde_json::from_slice(bytes)
                .map_err(|_| "Invalid agent configuration JSON (expected url and key)")?;
            config.state_dir = Some(path.parent().unwrap_or(Path::new(".")).join("state"));
            config
        } else {
            Self {
                url: env::var("CADENCE_URL")?,
                key: env::var("CADENCE_AGENT_KEY")?,
                local_only: false,
                state_dir: None,
                standalone: false,
            }
        };
        if config.local_only {
            if config.state_dir.is_none() {
                return Err("Local-only mode requires a state directory".into());
            }
            return Ok(config);
        }
        let url = reqwest::Url::parse(config.url.trim()).map_err(|_| "Invalid agent URL")?;
        if !matches!(url.scheme(), "http" | "https")
            || url.host_str().is_none()
            || !url.username().is_empty()
            || url.password().is_some()
            || url.query().is_some()
            || url.fragment().is_some()
        {
            return Err(
                "Agent URL must be an HTTP(S) base URL without credentials, a query or a fragment"
                    .into(),
            );
        }
        config.url = url.as_str().trim_end_matches('/').to_owned();
        config.key = config.key.trim().to_owned();
        if !config.key.starts_with("cd_live_")
            || config.key.len() <= 8
            || reqwest::header::HeaderValue::from_str(&config.key).is_err()
        {
            return Err("Invalid agent execution key".into());
        }
        Ok(config)
    }

    pub fn standalone(directory: PathBuf) -> Self {
        Self {
            url: String::new(),
            key: String::new(),
            local_only: true,
            state_dir: Some(directory),
            standalone: true,
        }
    }
}

pub fn init_service_log(config_path: &Path) -> io::Result<()> {
    let directory = config_path.parent().unwrap_or(Path::new(".")).join("logs");
    fs::create_dir_all(&directory)?;
    let path = directory.join("agent.log");
    fs::OpenOptions::new()
        .create(true)
        .append(true)
        .open(&path)?;
    let _ = SERVICE_LOG.set(path);
    Ok(())
}

pub fn log(message: impl AsRef<str>) {
    let message = message.as_ref();
    if let Some(path) = SERVICE_LOG.get() {
        // Keep a bounded diagnostic log plus one rotated copy.
        if fs::metadata(path).map(|m| m.len()).unwrap_or(0) >= 5 * 1024 * 1024 {
            let previous = path.with_extension("log.1");
            let _ = fs::remove_file(&previous);
            let _ = fs::rename(path, previous);
        }
        if let Ok(mut file) = fs::OpenOptions::new().create(true).append(true).open(path) {
            let timestamp = SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .unwrap_or_default()
                .as_secs();
            let _ = writeln!(file, "{timestamp} {message}");
        }
    } else {
        println!("{message}");
    }
}
