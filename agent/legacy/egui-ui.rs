#![cfg_attr(windows, windows_subsystem = "windows")]

use chrono::{Local, NaiveDateTime, NaiveTime, TimeZone};
use eframe::egui::{self, Color32, FontId, RichText, Stroke};
use reliable_scheduler_agent::{
    config::AgentResult,
    local::{
        database_path, local_time, now, standalone_directory, AttemptEntry, CatchUp, HistoryEntry,
        InterruptedPolicy, JobSummary, LocalJob, Schedule, Store,
    },
};
use std::{
    fs,
    path::PathBuf,
    process::{Child, Command, Stdio},
    time::{Duration, Instant},
};

const INK: Color32 = Color32::from_rgb(28, 40, 57);
const MUTED: Color32 = Color32::from_rgb(101, 115, 133);
const ACCENT: Color32 = Color32::from_rgb(27, 103, 185);
const GREEN: Color32 = Color32::from_rgb(23, 128, 89);
const RED: Color32 = Color32::from_rgb(179, 48, 59);
const AMBER: Color32 = Color32::from_rgb(159, 100, 19);
const BORDER: Color32 = Color32::from_rgb(220, 226, 234);
const BACKGROUND: Color32 = Color32::from_rgb(245, 247, 250);

#[derive(Clone, Copy, PartialEq, Eq)]
enum Page {
    Jobs,
    History,
    Client,
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum ScheduleKind {
    Once,
    Interval,
    Daily,
    Weekly,
}

struct Draft {
    job: LocalJob,
    kind: ScheduleKind,
    date: String,
    minutes: u32,
    time: String,
    weekdays: [bool; 7],
    directory: String,
}

impl Draft {
    fn from_job(job: LocalJob) -> Self {
        let mut draft = Self {
            directory: job.execution.working_dir.clone().unwrap_or_default(),
            job,
            kind: ScheduleKind::Interval,
            date: local_time(now() + 60)[..16].into(),
            minutes: 60,
            time: "09:00".into(),
            weekdays: [false, true, true, true, true, true, false],
        };
        match &draft.job.schedule {
            Schedule::Once { at } => {
                draft.kind = ScheduleKind::Once;
                draft.date = local_time(*at).chars().take(16).collect();
            }
            Schedule::Interval { minutes, first_at } => {
                draft.kind = ScheduleKind::Interval;
                draft.minutes = *minutes;
                draft.date = local_time(*first_at).chars().take(16).collect();
            }
            Schedule::Daily { minute_of_day } => {
                draft.kind = ScheduleKind::Daily;
                draft.time = format!("{:02}:{:02}", minute_of_day / 60, minute_of_day % 60);
            }
            Schedule::Weekly {
                minute_of_day,
                weekdays,
            } => {
                draft.kind = ScheduleKind::Weekly;
                draft.time = format!("{:02}:{:02}", minute_of_day / 60, minute_of_day % 60);
                draft.weekdays = std::array::from_fn(|i| weekdays.contains(&(i as u8)));
            }
        }
        draft
    }

    fn to_job(&self) -> AgentResult<LocalJob> {
        use chrono::Timelike;
        let mut job = self.job.clone();
        if job.name.trim().is_empty() {
            return Err("Enter a job name".into());
        }
        if job.execution.command.trim().is_empty() {
            return Err("Enter the command to execute".into());
        }
        job.name = job.name.trim().to_string();
        job.execution.working_dir =
            (!self.directory.trim().is_empty()).then(|| self.directory.trim().to_string());
        job.schedule = match self.kind {
            ScheduleKind::Once | ScheduleKind::Interval => {
                let parsed = NaiveDateTime::parse_from_str(&self.date, "%Y-%m-%d %H:%M")
                    .map_err(|_| "Enter a valid local date and time (YYYY-MM-DD HH:MM)")?;
                let previous = match &self.job.schedule {
                    Schedule::Once { at } => Some(*at),
                    Schedule::Interval { first_at, .. } => Some(*first_at),
                    _ => None,
                };
                let at = if let Some(previous) = previous.filter(|value| {
                    local_time(*value).chars().take(16).collect::<String>() == self.date
                }) {
                    previous
                } else {
                    Local
                        .from_local_datetime(&parsed)
                        .earliest()
                        .ok_or("Date does not exist in the local timezone")?
                        .timestamp()
                };
                if self.kind == ScheduleKind::Once {
                    Schedule::Once { at }
                } else {
                    Schedule::Interval {
                        minutes: self.minutes,
                        first_at: at,
                    }
                }
            }
            ScheduleKind::Daily | ScheduleKind::Weekly => {
                let parsed = NaiveTime::parse_from_str(&self.time, "%H:%M")
                    .map_err(|_| "Enter a valid 24-hour time (HH:MM)")?;
                let minute = parsed.hour() * 60 + parsed.minute();
                if self.kind == ScheduleKind::Daily {
                    Schedule::Daily {
                        minute_of_day: minute,
                    }
                } else {
                    Schedule::Weekly {
                        minute_of_day: minute,
                        weekdays: self
                            .weekdays
                            .iter()
                            .enumerate()
                            .filter_map(|(i, on)| on.then_some(i as u8))
                            .collect(),
                    }
                }
            }
        };
        job.validate()?;
        Ok(job)
    }
}

struct App {
    store: Store,
    directory: PathBuf,
    standalone: bool,
    child: Option<Child>,
    page: Page,
    jobs: Vec<JobSummary>,
    history: Vec<HistoryEntry>,
    attempts: Vec<AttemptEntry>,
    selected: Option<String>,
    selected_run: Option<String>,
    draft: Option<Draft>,
    editor_error: Option<String>,
    delete_pending: Option<String>,
    stop_pending: bool,
    paused: bool,
    worker_online: bool,
    service_state: String,
    last_refresh: Instant,
    message: Option<(String, bool)>,
    search: String,
    filter: String,
    heartbeat: i64,
    refresh_error: Option<String>,
    worker_request: Option<(bool, Instant)>,
    history_job: Option<String>,
    legacy_path: String,
}

impl App {
    fn new(
        cc: &eframe::CreationContext<'_>,
        directory: PathBuf,
        standalone: bool,
        store: Store,
    ) -> Self {
        let mut visuals = egui::Visuals::light();
        visuals.panel_fill = BACKGROUND;
        visuals.window_fill = Color32::WHITE;
        visuals.widgets.inactive.bg_fill = Color32::WHITE;
        visuals.widgets.inactive.bg_stroke = Stroke::new(1.0_f32, BORDER);
        visuals.widgets.inactive.fg_stroke = Stroke::new(1.0_f32, INK);
        visuals.widgets.hovered.bg_fill = Color32::from_rgb(229, 239, 251);
        visuals.selection.bg_fill = Color32::from_rgb(219, 235, 253);
        visuals.selection.stroke = Stroke::new(1.0_f32, ACCENT);
        cc.egui_ctx.set_visuals(visuals);
        let mut style = (*cc.egui_ctx.style()).clone();
        style.spacing.item_spacing = egui::vec2(7.0, 5.0);
        style.spacing.button_padding = egui::vec2(8.0, 5.0);
        style.spacing.interact_size = egui::vec2(48.0, 25.0);
        style
            .text_styles
            .insert(egui::TextStyle::Body, FontId::proportional(14.0));
        style
            .text_styles
            .insert(egui::TextStyle::Button, FontId::proportional(14.0));
        cc.egui_ctx.set_style(style);
        let legacy_path = std::env::var_os("ProgramData")
            .map(PathBuf::from)
            .unwrap_or_default()
            .join("ReliableScheduler")
            .join("scheduler.db")
            .display()
            .to_string();
        let mut app = Self {
            store,
            directory,
            standalone,
            child: None,
            page: Page::Jobs,
            jobs: vec![],
            history: vec![],
            attempts: vec![],
            selected: None,
            selected_run: None,
            draft: None,
            editor_error: None,
            delete_pending: None,
            stop_pending: false,
            paused: false,
            worker_online: false,
            service_state: "Unknown".into(),
            last_refresh: Instant::now() - Duration::from_secs(2),
            message: None,
            search: String::new(),
            filter: "All".into(),
            heartbeat: 0,
            refresh_error: None,
            worker_request: None,
            history_job: None,
            legacy_path,
        };
        app.refresh();
        app
    }

    fn notify(&mut self, result: AgentResult<()>, success: &str) {
        self.message = Some(match result {
            Ok(()) => (success.to_owned(), false),
            Err(error) => (error.to_string(), true),
        });
        self.refresh();
    }

    fn refresh(&mut self) {
        self.last_refresh = Instant::now();
        let snapshot = (|| -> AgentResult<_> {
            let jobs = self.store.jobs()?;
            let history = self.store.history(self.history_job.as_deref(), 200)?;
            let paused = self.store.paused()?;
            let heartbeat = self
                .store
                .state("heartbeat")?
                .and_then(|s| s.parse::<i64>().ok())
                .unwrap_or(0);
            let worker_status = self.store.state("worker_status")?.unwrap_or_default();
            let online = worker_status == "running" && now().saturating_sub(heartbeat) < 6;
            Ok((jobs, history, paused, online, heartbeat, worker_status))
        })();
        match snapshot {
            Ok((jobs, history, paused, online, heartbeat, worker_status)) => {
                self.refresh_error = None;
                self.heartbeat = heartbeat;
                self.jobs = jobs;
                self.history = history;
                self.paused = paused;
                self.worker_online = online;
                if self.standalone {
                    self.service_state = if online {
                        "Running (local process)"
                    } else if worker_status == "running" {
                        "Heartbeat stale (local process)"
                    } else {
                        "Stopped (local process)"
                    }
                    .into();
                }
                if let Some(id) = &self.selected_run {
                    match self.store.attempts(id) {
                        Ok(attempts) => self.attempts = attempts,
                        Err(error) => {
                            self.refresh_error =
                                Some(format!("Attempt history unavailable: {error}"))
                        }
                    }
                }
            }
            Err(error) => self.refresh_error = Some(error.to_string()),
        }
        if !self.standalone {
            self.service_state = service_state();
        }
        if let Some((starting, requested)) = self.worker_request {
            if self.worker_online == starting
                && self.refresh_error.is_none()
                && (starting
                    || self.service_state == "Stopped"
                    || self.service_state == "Stopped (local process)")
            {
                self.worker_request = None;
                self.message = Some((
                    if starting {
                        "Worker heartbeat confirmed"
                    } else {
                        "Worker stopped"
                    }
                    .into(),
                    false,
                ));
            } else if requested.elapsed() > Duration::from_secs(30) {
                self.worker_request = None;
                self.message = Some((
                    "Worker transition not confirmed. Inspect diagnostics.".into(),
                    true,
                ));
            }
        }
        if let Some(child) = &mut self.child {
            if let Ok(Some(status)) = child.try_wait() {
                if !status.success() {
                    self.message =
                        Some((format!("Worker exited: {status}. Check diagnostics."), true));
                }
                self.child = None;
            }
        }
    }

    fn start(&mut self) -> AgentResult<()> {
        if self.worker_request.is_some() {
            return Err("Worker transition already requested".into());
        }
        self.start_worker()?;
        self.worker_request = Some((true, Instant::now()));
        Ok(())
    }

    fn start_worker(&mut self) -> AgentResult<()> {
        if self.standalone {
            if self.worker_online {
                return Err("Local worker is already running".into());
            }
            let binary = std::env::current_exe()?.with_file_name(if cfg!(windows) {
                "reliable-scheduler-agent.exe"
            } else {
                "reliable-scheduler-agent"
            });
            let output = fs::OpenOptions::new()
                .create(true)
                .append(true)
                .open(self.directory.join("local-worker.log"))?;
            let mut command = Command::new(binary);
            command
                .arg("--local")
                .arg("--state-dir")
                .arg(&self.directory)
                .stdin(Stdio::null())
                .stdout(output.try_clone()?)
                .stderr(output);
            #[cfg(windows)]
            {
                use std::os::windows::process::CommandExt;
                command.creation_flags(0x08000000);
            }
            self.child = Some(command.spawn()?);
            Ok(())
        } else {
            service_action(true)
        }
    }

    fn stop(&mut self) -> AgentResult<()> {
        if self.worker_request.is_some() {
            return Err("Worker transition already requested".into());
        }
        if self.standalone {
            self.store.set_state("worker_stop", "1")?;
        } else {
            service_action(false)?;
        }
        self.worker_request = Some((false, Instant::now()));
        Ok(())
    }

    fn begin_edit(&mut self, id: &str) {
        if let Some(summary) = self.jobs.iter().find(|j| j.definition.id == id) {
            self.selected = Some(id.to_string());
            self.editor_error = None;
            self.draft = Some(Draft::from_job(summary.definition.clone()));
        }
    }

    fn save(&mut self, run_after_save: bool) {
        let result = (|| -> AgentResult<()> {
            let job = self.draft.as_ref().ok_or("No job selected")?.to_job()?;
            self.store.save(&job, now())?;
            self.selected = Some(job.id.clone());
            self.draft = None;
            Ok(())
        })();
        self.editor_error = result.as_ref().err().map(|error| error.to_string());
        let saved = result.is_ok();
        self.notify(result, "Job saved to local journal");
        if saved && run_after_save {
            if let Some(id) = self.selected.clone() {
                self.queue_and_track(&id, true);
            }
        }
    }

    fn header(&mut self, ctx: &egui::Context) {
        egui::TopBottomPanel::top("header")
            .frame(
                egui::Frame::new()
                    .fill(Color32::WHITE)
                    .inner_margin(egui::Margin::symmetric(12, 7)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    ui.label(
                        RichText::new("Reliable Scheduler")
                            .size(18.0)
                            .strong()
                            .color(INK),
                    );
                    ui.separator();
                    for (page, label) in [
                        (Page::Jobs, "Jobs"),
                        (Page::History, "Activity"),
                        (Page::Client, "Client"),
                    ] {
                        if ui.selectable_label(self.page == page, label).clicked() {
                            if page == Page::History {
                                self.history_job = None;
                                self.refresh();
                            }
                            self.page = page;
                            if page == Page::Jobs {
                                self.history_job = None;
                                self.refresh();
                            }
                        }
                    }
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        if ui.button("Refresh").clicked() {
                            self.refresh();
                        }
                        if !self.worker_online
                            && self.worker_request.is_none()
                            && ui.button("Start worker").clicked()
                        {
                            let result = self.start();
                            self.notify(result, "Start requested; waiting for heartbeat");
                        }
                        let (label, color) = if self.refresh_error.is_some() {
                            ("State unavailable", RED)
                        } else if let Some((starting, _)) = self.worker_request {
                            (
                                if starting {
                                    "Starting..."
                                } else {
                                    "Stopping..."
                                },
                                AMBER,
                            )
                        } else if self.worker_online {
                            ("Worker online", GREEN)
                        } else {
                            ("Worker offline", RED)
                        };
                        ui.label(RichText::new(label).strong().color(color));
                        ui.label(
                            RichText::new(if self.standalone {
                                "Standalone"
                            } else {
                                "Service"
                            })
                            .color(MUTED),
                        );
                    });
                });
            });
        egui::TopBottomPanel::bottom("health")
            .frame(egui::Frame::new().fill(Color32::WHITE).stroke(Stroke::new(1.0_f32, BORDER)).inner_margin(egui::Margin::symmetric(12, 5)))
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    ui.label(RichText::new(if self.paused {"Scheduled runs paused"} else {"Scheduling enabled"}).color(if self.paused {AMBER} else {GREEN}));
                    ui.separator();
                    ui.label(RichText::new(if self.heartbeat == 0 { "No worker heartbeat yet".into() } else { format!("Last heartbeat {}s ago", now().saturating_sub(self.heartbeat).max(0)) }).color(MUTED));
                    ui.separator();
                    ui.label(RichText::new(if self.refresh_error.is_some() {"Journal read failed"} else {"Journal readable | auto-refresh 1s"}).color(if self.refresh_error.is_some() {RED} else {MUTED}));
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        if ui.button(if self.paused {"Resume"} else {"Pause schedules"}).on_hover_text("Pausing holds scheduled work; manual runs and retries can still execute.").clicked() {
                            let result = self.store.set_state("paused", if self.paused { "0" } else { "1" });
                            self.notify(result, if self.paused {"Scheduling resumed"} else {"Scheduling paused; manual runs and retries still execute"});
                        }
                    });
                });
            });
    }

    fn jobs_page(&mut self, ui: &mut egui::Ui) {
        ui.horizontal(|ui| {
            ui.heading(RichText::new("Jobs").size(21.0).color(INK));
            ui.label(RichText::new(format!("{} total", self.jobs.len())).color(MUTED));
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if ui
                    .add(
                        egui::Button::new(
                            RichText::new("+ New job").color(Color32::WHITE).strong(),
                        )
                        .fill(ACCENT),
                    )
                    .clicked()
                {
                    self.editor_error = None;
                    self.draft = Some(Draft::from_job(LocalJob::default()));
                }
            });
        });
        let enabled = self.jobs.iter().filter(|j| j.definition.enabled).count();
        let active = self.jobs.iter().filter(|j| j.active).count();
        let incident = self
            .jobs
            .iter()
            .filter(|j| {
                matches!(
                    j.last_status.as_deref(),
                    Some("FAILED" | "TIMEOUT" | "INTERRUPTED")
                )
            })
            .count();
        ui.horizontal(|ui| {
            for (label, value, color) in [
                ("Enabled", enabled, GREEN),
                ("Pending / active", active, ACCENT),
                (
                    "Needs attention",
                    incident,
                    if incident > 0 { RED } else { MUTED },
                ),
            ] {
                ui.label(
                    RichText::new(format!("{value}"))
                        .strong()
                        .size(17.0)
                        .color(color),
                );
                ui.label(RichText::new(label).color(MUTED));
                ui.separator();
            }
        });
        if !self.worker_online || self.paused {
            ui.label(RichText::new(if !self.worker_online {"Worker offline. Saved jobs and queued runs remain in the journal until the worker starts."} else {"Scheduled work is paused. Manual runs and retries can continue."}).color(AMBER));
        }
        ui.horizontal(|ui| {
            ui.add(
                egui::TextEdit::singleline(&mut self.search)
                    .hint_text("Search jobs...")
                    .desired_width(220.0),
            );
            for label in ["All", "Enabled", "Active", "Attention", "Disabled"] {
                if ui.selectable_label(self.filter == label, label).clicked() {
                    self.filter = label.into();
                }
            }
        });
        let mut edit = None;
        let mut run = None;
        let mut toggle = None;
        let mut delete = None;
        let mut activity = None;
        let mut visible = 0;
        card(ui, |ui| {
            let table_width = ui.available_width().max(855.0);
            egui::ScrollArea::both()
                .max_height((ui.available_height() - 155.0).max(100.0))
                .auto_shrink([false, true])
                .show(ui, |ui| {
                    egui::Grid::new("job-table")
                        .striped(true)
                        .min_col_width(75.0)
                        .spacing([10.0, 6.0])
                        .show(ui, |ui| {
                            for (heading, width) in [
                                ("JOB", table_width * 0.23),
                                ("SCHEDULE", table_width * 0.16),
                                ("NEXT RUN", table_width * 0.19),
                                ("STATUS", table_width * 0.12),
                                ("ACTIONS", table_width * 0.25),
                            ] {
                                ui.allocate_ui(egui::vec2(width, 18.0), |ui| {
                                    ui.label(
                                        RichText::new(heading).color(MUTED).size(12.0).strong(),
                                    );
                                });
                            }
                            ui.end_row();
                            for summary in &self.jobs {
                                let job = &summary.definition;
                                if !job
                                    .name
                                    .to_lowercase()
                                    .contains(&self.search.to_lowercase())
                                {
                                    continue;
                                }
                                let matches = match self.filter.as_str() {
                                    "Enabled" => job.enabled,
                                    "Disabled" => !job.enabled,
                                    "Active" => summary.active,
                                    "Attention" => matches!(
                                        summary.last_status.as_deref(),
                                        Some("FAILED" | "TIMEOUT" | "INTERRUPTED")
                                    ),
                                    _ => true,
                                };
                                if !matches {
                                    continue;
                                }
                                visible += 1;
                                ui.vertical(|ui| {
                                    ui.set_min_width(table_width * 0.23);
                                    ui.set_max_width(table_width * 0.23);
                                    if ui
                                        .selectable_label(
                                            self.selected.as_ref() == Some(&job.id),
                                            RichText::new(&job.name).strong().color(INK),
                                        )
                                        .on_hover_text("View job activity")
                                        .clicked()
                                    {
                                        activity = Some(job.id.clone());
                                    }
                                    ui.label(
                                        RichText::new(if job.enabled {
                                            "Enabled"
                                        } else {
                                            "Disabled"
                                        })
                                        .small()
                                        .color(if job.enabled { GREEN } else { MUTED }),
                                    );
                                });
                                ui.add_sized(
                                    [table_width * 0.16, 24.0],
                                    egui::Label::new(job.schedule.describe()).truncate(),
                                )
                                .on_hover_text(job.schedule.describe());
                                ui.label(
                                    summary
                                        .next_due
                                        .filter(|_| job.enabled)
                                        .map(local_time)
                                        .unwrap_or_else(|| "—".into()),
                                );
                                status_label(
                                    ui,
                                    summary
                                        .active_status
                                        .as_deref()
                                        .or(summary.last_status.as_deref())
                                        .unwrap_or("READY"),
                                );
                                ui.horizontal(|ui| {
                                    if ui
                                        .add_enabled(
                                            !summary.active,
                                            egui::Button::new(
                                                RichText::new("Run now").color(ACCENT).strong(),
                                            ),
                                        )
                                        .clicked()
                                    {
                                        run = Some(job.id.clone());
                                    }
                                    if ui
                                        .button(if job.enabled { "Disable" } else { "Enable" })
                                        .clicked()
                                    {
                                        toggle = Some(job.clone());
                                    }
                                    if ui.button("Edit").clicked() {
                                        edit = Some(job.id.clone());
                                    }
                                    if ui
                                        .add_enabled(!summary.active, egui::Button::new("Delete"))
                                        .clicked()
                                    {
                                        delete = Some(job.id.clone());
                                    }
                                });
                                ui.end_row();
                            }
                        });
                    if visible == 0 {
                        ui.add_space(16.0);
                        ui.label(
                            RichText::new(if self.jobs.is_empty() {
                                "No local jobs yet. Select New job to get started."
                            } else {
                                "No jobs match the current search or filter."
                            })
                            .color(MUTED),
                        );
                        ui.add_space(10.0);
                    }
                });
        });
        ui.add_space(4.0);
        ui.horizontal(|ui| {
            ui.label(RichText::new("Recent activity").strong().color(INK));
            if ui.button("All activity").clicked() {
                self.history_job = None;
                self.selected_run = None;
                self.page = Page::History;
                self.refresh();
            }
        });
        let mut open_run = None;
        card(ui, |ui| {
            if self.history.is_empty() {
                ui.label(
                    RichText::new("Run a job to see execution progress and results here.")
                        .color(MUTED),
                );
            }
            for run in self.history.iter().take(4) {
                ui.horizontal(|ui| {
                    if ui.link(&run.job_name).clicked() {
                        open_run = Some(run.id.clone());
                    }
                    status_label(ui, &run.status);
                    ui.label(RichText::new(local_time(run.scheduled_at)).color(MUTED));
                    if !run.detail.is_empty() {
                        ui.label(RichText::new(&run.detail).small().color(MUTED));
                    }
                });
            }
        });
        if let Some(id) = open_run {
            self.history_job = None;
            self.selected_run = Some(id);
            self.page = Page::History;
            self.refresh();
        }
        if let Some(id) = edit {
            self.begin_edit(&id);
        }
        if let Some(id) = activity {
            self.history_job = Some(id);
            self.selected_run = None;
            self.page = Page::History;
            self.refresh();
        }
        if let Some(id) = run {
            self.queue_and_track(&id, false);
        }
        if let Some(mut job) = toggle {
            job.enabled = !job.enabled;
            let result = self.store.save(&job, now());
            self.notify(result, "Job updated");
        }
        if let Some(id) = delete {
            self.delete_pending = Some(id);
        }
    }

    fn queue_and_track(&mut self, id: &str, saved: bool) {
        match self.store.queue_manual(id, now()) {
            Ok(run_id) => {
                self.history_job = Some(id.to_owned());
                self.selected_run = Some(run_id);
                self.page = Page::History;
                self.notify(
                    Ok(()),
                    if self.worker_online {
                        "Manual run queued; tracking execution below"
                    } else {
                        "Manual run saved; waiting for worker to start"
                    },
                );
            }
            Err(error) if saved => self.notify(
                Err(format!("Job saved, but manual run could not be queued: {error}").into()),
                "",
            ),
            Err(error) => self.notify(Err(error), ""),
        }
    }

    fn history_page(&mut self, ui: &mut egui::Ui) {
        ui.horizontal(|ui| {
            ui.heading(RichText::new("Activity").size(21.0).color(INK));
            ui.label(RichText::new(format!("{} recent runs", self.history.len())).color(MUTED));
            if self.history_job.is_some() && ui.button("Show all jobs").clicked() {
                self.history_job = None;
                self.selected_run = None;
                self.refresh();
            }
        });
        ui.label(
            RichText::new(
                "Actual local execution results, including interrupted and skipped runs.",
            )
            .color(MUTED),
        );
        ui.add_space(12.0);
        let mut choose = None;
        card(ui, |ui| {
            let table_width = ui.available_width().max(780.0);
            egui::ScrollArea::both()
                .max_height((ui.available_height() * 0.42).max(120.0))
                .show(ui, |ui| {
                    egui::Grid::new("runs")
                        .striped(true)
                        .spacing([14.0, 5.0])
                        .min_col_width(95.0)
                        .show(ui, |ui| {
                            for (heading, width) in [
                                ("JOB", table_width * 0.25),
                                ("SCHEDULED", table_width * 0.20),
                                ("TRIGGER", table_width * 0.13),
                                ("STATUS", table_width * 0.14),
                                ("ATTEMPTS", table_width * 0.10),
                                ("EXIT", table_width * 0.07),
                            ] {
                                ui.allocate_ui(egui::vec2(width, 18.0), |ui| {
                                    ui.label(
                                        RichText::new(heading).color(MUTED).size(12.0).strong(),
                                    );
                                });
                            }
                            ui.end_row();
                            for run in &self.history {
                                if ui
                                    .selectable_label(
                                        self.selected_run.as_ref() == Some(&run.id),
                                        &run.job_name,
                                    )
                                    .clicked()
                                {
                                    choose = Some(run.id.clone());
                                }
                                ui.label(local_time(run.scheduled_at));
                                ui.label(&run.trigger);
                                status_label(ui, &run.status);
                                ui.label(run.attempts.to_string());
                                ui.label(
                                    run.exit_code
                                        .map(|v| v.to_string())
                                        .unwrap_or_else(|| "—".into()),
                                );
                                ui.end_row();
                            }
                        });
                    if self.history.is_empty() {
                        ui.label(RichText::new("No runs recorded yet.").color(MUTED));
                    }
                });
        });
        if let Some(id) = choose {
            self.selected_run = Some(id.clone());
            self.attempts = self.store.attempts(&id).unwrap_or_default();
        }
        if self.selected_run.is_none() {
            self.selected_run = self.history.first().map(|r| r.id.clone());
            if let Some(id) = &self.selected_run {
                self.attempts = self.store.attempts(id).unwrap_or_default();
            }
        }
        if let Some(run) = self
            .history
            .iter()
            .find(|r| Some(&r.id) == self.selected_run.as_ref())
        {
            ui.add_space(14.0);
            card(ui, |ui| {
                ui.horizontal(|ui| {
                    ui.heading(&run.job_name);
                    status_label(ui, &run.status);
                    if ui.button("Copy run ID").clicked() {
                        ui.ctx().copy_text(run.id.clone());
                    }
                });
                if matches!(run.status.as_str(), "QUEUED" | "RUNNING" | "RETRY_WAIT") {
                    let explanation = match run.status.as_str() {
                        "QUEUED" if !self.worker_online => {
                            "Queued durably; waiting for worker startup.".into()
                        }
                        "QUEUED" => "Waiting for an available worker slot.".into(),
                        "RUNNING" => format!(
                            "Process running for {}s. Output is captured when the attempt ends.",
                            run.started_at
                                .map(|started| now().saturating_sub(started))
                                .unwrap_or(0)
                        ),
                        _ => self
                            .store
                            .retry_time(&run.id)
                            .ok()
                            .flatten()
                            .map(|at| {
                                format!(
                                    "Retry scheduled for {} ({}s remaining)",
                                    local_time(at),
                                    at.saturating_sub(now()).max(0)
                                )
                            })
                            .unwrap_or_else(|| "Waiting for configured retry delay.".into()),
                    };
                    ui.label(RichText::new(explanation).color(ACCENT));
                }
                ui.label(format!(
                    "Started: {}  ·  Finished: {}",
                    run.started_at.map(local_time).unwrap_or_else(|| "—".into()),
                    run.finished_at
                        .map(local_time)
                        .unwrap_or_else(|| "—".into())
                ));
                if !run.detail.is_empty() {
                    ui.label(RichText::new(&run.detail).color(MUTED));
                }
                egui::ScrollArea::vertical()
                    .max_height(ui.available_height().max(90.0))
                    .show(ui, |ui| {
                        if self.attempts.is_empty() {
                            ui.label("No process attempt captured.");
                        }
                        for attempt in &self.attempts {
                            egui::CollapsingHeader::new(format!(
                                "Attempt {} · {} · exit {}",
                                attempt.attempt,
                                attempt.status,
                                attempt
                                    .exit_code
                                    .map(|c| c.to_string())
                                    .unwrap_or("—".into())
                            ))
                            .default_open(true)
                            .show(ui, |ui| {
                                ui.label(format!(
                                    "{} → {}",
                                    local_time(attempt.started_at),
                                    attempt.finished_at.map(local_time).unwrap_or("—".into())
                                ));
                                ui.horizontal(|ui| {
                                    ui.label(RichText::new("STDOUT").color(MUTED).strong());
                                    if ui.button("Copy").clicked() {
                                        ui.ctx().copy_text(attempt.stdout.clone());
                                    }
                                });
                                ui.monospace(if attempt.stdout.is_empty() {
                                    "(empty)"
                                } else {
                                    &attempt.stdout
                                });
                                ui.horizontal(|ui| {
                                    ui.label(RichText::new("STDERR").color(MUTED).strong());
                                    if ui.button("Copy").clicked() {
                                        ui.ctx().copy_text(attempt.stderr.clone());
                                    }
                                });
                                ui.monospace(if attempt.stderr.is_empty() {
                                    "(empty)"
                                } else {
                                    &attempt.stderr
                                });
                            });
                        }
                    });
            });
        }
    }

    fn client_page(&mut self, ui: &mut egui::Ui) {
        egui::ScrollArea::vertical().show(ui, |ui| {
        ui.heading(RichText::new("Client settings").size(25.0).color(INK));
        ui.label(
            RichText::new("Manage the worker, journal location and legacy job migration.")
                .color(MUTED),
        );
        ui.add_space(12.0);
        card(ui, |ui| {
            ui.heading("Worker service");
            ui.label(
                RichText::new(&self.service_state)
                    .color(if self.worker_online { GREEN } else { MUTED })
                    .strong(),
            );
            ui.horizontal(|ui| {
                if ui
                    .add_enabled(!self.worker_online && self.worker_request.is_none(), egui::Button::new("Start worker"))
                    .clicked()
                {
                    let result = self.start();
                    self.notify(result, "Start requested");
                }
                if ui
                    .add_enabled(self.worker_online && self.worker_request.is_none(), egui::Button::new("Stop worker"))
                    .clicked()
                {
                    self.stop_pending = true;
                }
            });
            ui.label(if self.standalone {"Local worker runs without a web server. Install the Windows service for automatic reboot recovery."}else{"The installed Windows service owns execution independently of this console."});
            ui.separator();
            ui.label(RichText::new("Local journal").color(MUTED).strong());
            ui.monospace(database_path(&self.directory).display().to_string());
            if ui.button("Copy journal path").clicked() {
                ui.ctx()
                    .copy_text(database_path(&self.directory).display().to_string());
            }
            let log_path = if self.standalone {
                self.directory.join("local-worker.log")
            } else {
                self.directory
                    .parent()
                    .unwrap_or(&self.directory)
                    .join("logs")
                    .join("agent.log")
            };
            ui.label(RichText::new("Diagnostic log").color(MUTED).strong());
            ui.monospace(log_path.display().to_string());
            if ui.button("Copy log path").clicked() {
                ui.ctx().copy_text(log_path.display().to_string());
            }
            if !self.standalone {
                let config_path = self
                    .directory
                    .parent()
                    .unwrap_or(&self.directory)
                    .join("agent.json");
                if let Ok(config) =
                    reliable_scheduler_agent::config::AgentConfig::load(Some(&config_path))
                {
                    ui.separator();
                    ui.label(if config.local_only {
                        "Control plane: disabled (local only)".into()
                    } else {
                        format!("Control plane: {}", config.url)
                    });
                    if !config.local_only {
                        ui.hyperlink_to("Open web dashboard", config.url);
                        match self.store.state("report_status") {
                            Ok(Some(status)) => {
                                let last = self.store.state("report_checked_at").ok().flatten().and_then(|value| value.parse::<i64>().ok()).unwrap_or(0);
                                let fresh = now().saturating_sub(last) < 45;
                                let online = status == "connected" && fresh && self.worker_online;
                                ui.label(RichText::new(if online { "Reporting connected".into() } else if !self.worker_online { "Reporting stopped with worker".into() } else if !fresh { "Reporting status stale".into() } else { format!("Reporting delayed: {status}") }).color(if online { GREEN } else { AMBER }));
                                if last > 0 { ui.label(format!("Last reporting check: {}", local_time(last))); }
                            }
                            _ => { ui.label(RichText::new("Reporting connection has not been verified yet.").color(AMBER)); }
                        }
                        match self.store.pending_report_count() {
                            Ok(count) => { ui.label(format!("{count} completed local runs awaiting reporting acknowledgement")); }
                            Err(error) => { ui.label(RichText::new(format!("Reporting queue unavailable: {error}")).color(RED)); }
                        }
                    }
                } else { ui.label(RichText::new("Unable to read service configuration. Inspect agent.json.").color(RED)); }
            }
        });
        ui.add_space(12.0);
        card(ui, |ui| {
            ui.heading("Import legacy Windows jobs");
            ui.label("Imports definitions from the C# scheduler journal as disabled jobs for review. The original database and its history are preserved.");
            ui.add(egui::TextEdit::singleline(&mut self.legacy_path).desired_width(f32::INFINITY));
            if ui.button("Import jobs").clicked() {
                match self
                    .store
                    .import_legacy(std::path::Path::new(&self.legacy_path))
                {
                    Ok(result) => {
                        self.message=Some((format!("Imported {} disabled jobs; {} skipped. {}",result.added,result.skipped,result.issues.join("; ")),false));
                        self.refresh();
                    }
                    Err(error) => self.message = Some((error.to_string(), true)),
                }
            }
        });
        });
    }

    fn editor(&mut self, ctx: &egui::Context) {
        if self.draft.is_none() {
            return;
        }
        let mut open = true;
        let mut save = false;
        let mut run_after_save = false;
        let mut cancel = false;
        let draft = self.draft.as_mut().unwrap();
        egui::Window::new("Job configuration")
            .open(&mut open)
            .default_width(710.0)
            .anchor(egui::Align2::CENTER_CENTER, egui::Vec2::ZERO)
            .resizable(true)
            .show(ctx, |ui| {
                egui::ScrollArea::vertical()
                    .max_height((ctx.content_rect().height() - 145.0).max(240.0))
                    .show(ui, |ui| {
                        ui.label(RichText::new("Identity and command").strong().color(ACCENT));
                        ui.label("Name *");
                        ui.add(
                            egui::TextEdit::singleline(&mut draft.job.name)
                                .desired_width(f32::INFINITY),
                        );
                        if draft.job.name.trim().is_empty() { ui.label(RichText::new("Job name is required").color(RED).small()); }
                        ui.label("Command *");
                        ui.add(
                            egui::TextEdit::multiline(&mut draft.job.execution.command)
                                .hint_text("echo hello")
                                .desired_width(f32::INFINITY)
                                .desired_rows(2)
                                .code_editor(),
                        );
                        if draft.job.execution.command.trim().is_empty() { ui.label(RichText::new("Command is required").color(RED).small()); }
                        ui.label(RichText::new("Runs through cmd.exe on Windows using the worker account.").small().color(MUTED));
                        ui.label("Working directory (optional)");
                        ui.add(
                            egui::TextEdit::singleline(&mut draft.directory)
                                .desired_width(f32::INFINITY),
                        );
                        if !draft.directory.trim().is_empty() && (!std::path::Path::new(draft.directory.trim()).is_absolute() || !std::path::Path::new(draft.directory.trim()).is_dir()) { ui.label(RichText::new("Enter an existing absolute directory.").color(RED).small()); }
                        ui.checkbox(&mut draft.job.enabled, "Enable scheduled execution");
                        ui.separator();
                        ui.columns(2, |columns| {
                        let ui = &mut columns[0];
                        ui.label(RichText::new("Schedule").strong().color(ACCENT));
                        egui::ComboBox::from_id_salt("schedule-kind")
                            .selected_text(match draft.kind {
                                ScheduleKind::Once => "Once",
                                ScheduleKind::Interval => "Interval",
                                ScheduleKind::Daily => "Daily",
                                ScheduleKind::Weekly => "Weekly",
                            })
                            .show_ui(ui, |ui| {
                                for (kind, label) in [
                                    (ScheduleKind::Once, "Once"),
                                    (ScheduleKind::Interval, "Interval"),
                                    (ScheduleKind::Daily, "Daily"),
                                    (ScheduleKind::Weekly, "Weekly"),
                                ] {
                                    ui.selectable_value(&mut draft.kind, kind, label);
                                }
                            });
                        if matches!(draft.kind, ScheduleKind::Once | ScheduleKind::Interval) {
                            ui.label(if draft.kind == ScheduleKind::Once {
                                "Local date and time (YYYY-MM-DD HH:MM)"
                            } else {
                                "First run (local YYYY-MM-DD HH:MM)"
                            });
                            ui.text_edit_singleline(&mut draft.date);
                        }
                        if draft.kind == ScheduleKind::Interval {
                            ui.horizontal(|ui| {
                                ui.label("Every");
                                ui.add(egui::DragValue::new(&mut draft.minutes).range(1..=525600));
                                ui.label("minutes");
                            });
                        }
                        if matches!(draft.kind, ScheduleKind::Daily | ScheduleKind::Weekly) {
                            ui.label("Local wall-clock time (HH:MM)");
                            ui.text_edit_singleline(&mut draft.time);
                        }
                        if draft.kind == ScheduleKind::Weekly {
                            ui.horizontal_wrapped(|ui| {
                                for (i, day) in ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"]
                                    .iter()
                                    .enumerate()
                                {
                                    ui.checkbox(&mut draft.weekdays[i], *day);
                                }
                            });
                        }
                        let ui = &mut columns[1];
                        ui.label(RichText::new("Reliability settings").strong().color(ACCENT));
                        ui.horizontal(|ui| {
                            ui.label("Timeout (seconds)");
                            ui.add(
                                egui::DragValue::new(&mut draft.job.execution.timeout_sec)
                                    .range(1..=86400),
                            );
                        });
                        ui.horizontal(|ui| {
                            ui.label("Retries");
                            ui.add(
                                egui::DragValue::new(&mut draft.job.execution.retries)
                                    .range(0..=10),
                            );
                            ui.label("Delay (s)");
                            ui.add(
                                egui::DragValue::new(&mut draft.job.execution.retry_delay_sec)
                                    .range(0..=86400),
                            );
                        });
                        ui.label("Missed scheduled slot");
                        ui.horizontal(|ui| {
                            ui.radio_value(&mut draft.job.catch_up, CatchUp::RunOnce, "Run once");
                            ui.radio_value(&mut draft.job.catch_up, CatchUp::Skip, "Skip");
                        });
                        ui.label(RichText::new("Run once catches up the latest missed slot. Skip records missed work without execution.").small().color(MUTED));
                        ui.label("Interrupted execution");
                        ui.radio_value(
                            &mut draft.job.interrupted,
                            InterruptedPolicy::RequireReview,
                            "Require review",
                        );
                        ui.radio_value(
                            &mut draft.job.interrupted,
                            InterruptedPolicy::RetryOnRestart,
                            "Retry once after restart",
                        );
                        ui.radio_value(
                            &mut draft.job.interrupted,
                            InterruptedPolicy::Skip,
                            "Skip interrupted run",
                        );
                        });
                    });
                ui.separator();
                if let Some(error) = &self.editor_error { ui.label(RichText::new(format!("Unable to save: {error}")).color(RED)); }
                let validation = draft.to_job();
                match &validation {
                    Ok(job) => {
                        let next = job.schedule.next_after(now());
                        ui.label(RichText::new(if !job.enabled { "Valid configuration | scheduling disabled".into() } else if let Some(next) = next { format!("Valid configuration | next future slot {}", local_time(next)) } else { "Valid configuration | no future scheduled slot; missed-slot policy applies".into() }).color(GREEN));
                        ui.label(RichText::new("Configuration validated. Command execution and worker-account access are confirmed by a run.").small().color(MUTED));
                    }
                    Err(error) => { ui.label(RichText::new(format!("Fix before saving: {error}")).color(RED)); }
                }
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    if ui
                        .add_enabled(validation.is_ok(),
                            egui::Button::new(RichText::new("Save job").color(Color32::WHITE))
                                .fill(ACCENT),
                        )
                        .clicked()
                    {
                        save = true;
                    }
                    if ui.add_enabled(validation.is_ok(), egui::Button::new("Save & run now")).on_hover_text("Save this definition and queue a real command execution.").clicked() { save = true; run_after_save = true; }
                    if ui.button("Cancel").clicked() {
                        cancel = true;
                    }
                });
            });
        if save {
            self.save(run_after_save);
        } else if cancel || !open {
            self.draft = None;
        }
    }
}

fn card(ui: &mut egui::Ui, contents: impl FnOnce(&mut egui::Ui)) {
    egui::Frame::new()
        .fill(Color32::WHITE)
        .stroke(Stroke::new(1.0_f32, BORDER))
        .corner_radius(8.0)
        .inner_margin(egui::Margin::same(9))
        .show(ui, |ui| {
            ui.set_min_width(ui.available_width());
            contents(ui);
        });
}
fn status_label(ui: &mut egui::Ui, status: &str) {
    let color = match status {
        "SUCCESS" => GREEN,
        "FAILED" | "TIMEOUT" | "INTERRUPTED" => RED,
        "RUNNING" | "QUEUED" | "ACTIVE" | "RETRY_WAIT" => ACCENT,
        "SKIPPED" => AMBER,
        _ => MUTED,
    };
    ui.label(
        RichText::new(match status {
            "RETRY_WAIT" => "Retry waiting",
            "QUEUED" => "Queued",
            "RUNNING" => "Running",
            "SUCCESS" => "Succeeded",
            "FAILED" => "Failed",
            "TIMEOUT" => "Timed out",
            "INTERRUPTED" => "Interrupted",
            "SKIPPED" => "Skipped",
            "READY" => "Ready",
            _ => status,
        })
        .strong()
        .size(12.0)
        .color(color),
    );
}

#[cfg(windows)]
fn service_state() -> String {
    use windows_service::{
        service::ServiceAccess,
        service_manager::{ServiceManager, ServiceManagerAccess},
    };
    match ServiceManager::local_computer(None::<&str>, ServiceManagerAccess::CONNECT)
        .and_then(|m| m.open_service("ReliableSchedulerAgent", ServiceAccess::QUERY_STATUS))
        .and_then(|s| s.query_status())
    {
        Ok(status) => format!("{:?}", status.current_state),
        Err(error) => format!("Unavailable: {error}"),
    }
}
#[cfg(not(windows))]
fn service_state() -> String {
    "Unavailable on this platform".into()
}
#[cfg(windows)]
fn service_action(start: bool) -> AgentResult<()> {
    use windows_service::{
        service::ServiceAccess,
        service_manager::{ServiceManager, ServiceManagerAccess},
    };
    let manager = ServiceManager::local_computer(None::<&str>, ServiceManagerAccess::CONNECT)?;
    let service = manager.open_service(
        "ReliableSchedulerAgent",
        ServiceAccess::QUERY_STATUS
            | if start {
                ServiceAccess::START
            } else {
                ServiceAccess::STOP
            },
    )?;
    if start {
        service.start::<&str>(&[])?;
    } else {
        service.stop()?;
    }
    Ok(())
}
#[cfg(not(windows))]
fn service_action(_start: bool) -> AgentResult<()> {
    Err("Windows service management is unavailable".into())
}

impl eframe::App for App {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        if self.last_refresh.elapsed() >= Duration::from_secs(1) {
            self.refresh();
        }
        ctx.request_repaint_after(Duration::from_secs(1));
        self.header(ctx);
        egui::CentralPanel::default()
            .frame(
                egui::Frame::new()
                    .fill(BACKGROUND)
                    .inner_margin(egui::Margin::same(12)),
            )
            .show(ctx, |ui| {
                if let Some(error) = &self.refresh_error {
                    ui.label(
                        RichText::new(format!("Unable to refresh current state: {error}"))
                            .color(RED),
                    );
                }
                if let Some((message, error)) = &self.message {
                    let message = message.clone();
                    let color = if *error { RED } else { GREEN };
                    ui.horizontal(|ui| {
                        ui.label(RichText::new(message).color(color).strong());
                        if ui.button("Dismiss").clicked() {
                            self.message = None;
                        }
                    });
                    ui.separator();
                }
                match self.page {
                    Page::Jobs => self.jobs_page(ui),
                    Page::History => self.history_page(ui),
                    Page::Client => self.client_page(ui),
                }
            });
        self.editor(ctx);
        if self.stop_pending {
            let mut choice = None;
            egui::Window::new("Stop worker?").anchor(egui::Align2::CENTER_CENTER, egui::Vec2::ZERO).collapsible(false).resizable(false).show(ctx, |ui| {
                ui.label("Active commands will be interrupted. Recovery follows each job's interruption policy.");
                ui.label("Queued jobs remain saved until the worker starts again.");
                ui.horizontal(|ui| {
                    if ui.button("Keep running").clicked() { choice = Some(false); }
                    if ui.add(egui::Button::new(RichText::new("Stop worker").color(Color32::WHITE)).fill(RED)).clicked() { choice = Some(true); }
                });
            });
            if let Some(stop) = choice {
                self.stop_pending = false;
                if stop {
                    let result = self.stop();
                    self.notify(result, "Stop requested; waiting for worker shutdown");
                }
            }
        }
        if let Some(id) = self.delete_pending.clone() {
            let mut cancel = false;
            let mut remove = false;
            egui::Window::new("Delete job?").anchor(egui::Align2::CENTER_CENTER,egui::Vec2::ZERO).collapsible(false).resizable(false).show(ctx,|ui|{
                ui.label("The job definition will be removed. Existing run history will be retained.");
                ui.horizontal(|ui|{if ui.button("Cancel").clicked(){cancel=true;}if ui.add(egui::Button::new(RichText::new("Delete").color(Color32::WHITE)).fill(RED)).clicked(){remove=true;}});
            });
            if remove {
                let result = self.store.delete(&id);
                self.notify(result, "Job deleted");
                self.delete_pending = None;
            } else if cancel {
                self.delete_pending = None;
            }
        }
    }
}

fn main() -> eframe::Result<()> {
    let mut standalone = false;
    let mut directory = None;
    let mut args = std::env::args_os().skip(1);
    while let Some(arg) = args.next() {
        match arg.to_str() {
            Some("--standalone") => standalone = true,
            Some("--state-dir") => directory = args.next().map(PathBuf::from),
            _ => {}
        }
    }
    let program_data = std::env::var_os("ProgramData")
        .map(PathBuf::from)
        .unwrap_or_default()
        .join("ReliableSchedulerAgent")
        .join("state");
    if !program_data.exists() {
        standalone = true;
    }
    let directory = directory.unwrap_or_else(|| {
        if standalone {
            standalone_directory()
        } else {
            program_data
        }
    });
    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_inner_size([1050.0, 680.0])
            .with_min_inner_size([900.0, 560.0]),
        ..Default::default()
    };
    eframe::run_native(
        "Reliable Scheduler",
        options,
        Box::new(move |cc| {
            let store = Store::open(&database_path(&directory))
                .map_err(|error| -> Box<dyn std::error::Error + Send + Sync> { error })?;
            Ok(Box::new(App::new(cc, directory, standalone, store)))
        }),
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn draft_validation_rejects_missing_fields_invalid_dates_and_weekdays() {
        let mut draft = Draft::from_job(LocalJob::default());
        assert!(draft.to_job().unwrap_err().to_string().contains("job name"));
        draft.job.name = "Smoke".into();
        assert!(draft.to_job().unwrap_err().to_string().contains("command"));
        draft.job.execution.command = "echo hello".into();
        draft.date = "invalid".into();
        assert!(draft.to_job().is_err());
        draft.kind = ScheduleKind::Weekly;
        draft.time = "25:00".into();
        assert!(draft.to_job().is_err());
        draft.time = "09:00".into();
        draft.weekdays = [false; 7];
        assert!(draft.to_job().is_err());
        draft.weekdays[1] = true;
        assert!(draft.to_job().is_ok());
        draft.directory = "relative-path".into();
        assert!(draft.to_job().is_err());
    }

    #[test]
    fn editing_existing_schedule_preserves_original_seconds() {
        let mut job = LocalJob::default();
        job.name = "Smoke".into();
        job.execution.command = "echo hello".into();
        let original = job.schedule.clone();
        assert_eq!(Draft::from_job(job).to_job().unwrap().schedule, original);
    }
}
