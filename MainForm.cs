using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading;
using System.Windows.Forms;

namespace RamOPT
{
    public class MainForm : Form
    {
        private AppSettings _settings;
        private bool _isAdmin;
        private System.Windows.Forms.Timer _refreshTimer;
        private DateTime _lastCleanTime = DateTime.MinValue;
        private DateTime _lastTimerCleanTime = DateTime.Now;
        private int _tickCounter = 0;
        private int _isDetecting = 0;
        private bool _isCleaning = false;
        private bool _allowRealExit = false;
        private bool _startHidden = false;
        private bool _cursorBlink = true;
        private ToolTip _termTip;

        // Cached telemetry for instant tray menu status
        private RamSnapshot _lastSnapshot = new RamSnapshot();

        // Tray GDI resource tracking (prevents handle leak!)
        private int _lastTrayPercent = -1;
        private IntPtr _currentTrayHIcon = IntPtr.Zero;
        private Icon _currentTrayIcon = null;

        // Header controls
        private Panel _headerPanel;
        private Label _lblTitle;
        private Label _lblSubtitle;
        private Label _lblBadge;
        private Button _btnMin;
        private Button _btnClose;

        // Main controls
        private TerminalRamMonitor _monitor;
        private TerminalStatCell _cardUsed;
        private TerminalStatCell _cardAvail;
        private TerminalStatCell _cardCache;
        private TerminalStatCell _cardProcs;

        private TerminalActionButton _btnClean;
        private TerminalLogBox _consoleLog;
        private Button _btnExceptions;

        // Settings panel
        private Panel _panelSettings;
        private TerminalToggleRow _rowProtectGames;
        private TerminalToggleRow _rowShowDetected;
        private TerminalToggleRow _rowAutoClean;
        private TerminalTimerToggleRow _rowTimerClean;
        private TerminalToggleRow _rowTray;
        private TerminalToggleRow _rowStartup;
        private TerminalToggleRow _rowHotkey;
        private TerminalToggleRow _rowNotify;

        // Tray controls
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayHeaderItem;
        private ToolStripMenuItem _trayCleanItem;
        private ToolStripMenuItem _trayGamerItem;
        private ToolStripMenuItem _trayAutoItem;
        private ToolStripMenuItem _trayTimerItem;
        private ToolStripMenuItem _trayExceptionsItem;
        private ToolStripMenuItem _trayOpenItem;
        private ToolStripMenuItem _trayExitItem;

        private const int HOTKEY_ID = 9001;

        public MainForm(bool cliStartMinimized = false)
        {
            _settings = AppSettings.Load();
            _isAdmin = NativeMethods.IsAdministrator();
            _startHidden = cliStartMinimized || (_settings.StartMinimized && _settings.MinimizeToTray);
            _lastTimerCleanTime = DateTime.Now;

            InitializeWindow();
            InitializeComponents();
            InitializeTray();

            // Force handle creation immediately so hotkeys, WM_SHOWME and tray menu work even if started hidden
            IntPtr _ = this.Handle;
            RegisterGlobalHotkey();

            _refreshTimer = new System.Windows.Forms.Timer();
            _refreshTimer.Interval = 1500;
            _refreshTimer.Tick += (s, e) => OnRefreshTick();
            _refreshTimer.Start();

            int excCount = _settings.CustomExceptions != null ? _settings.CustomExceptions.Count : 0;
            _consoleLog.AppendLine(string.Format("INIT :: modo={0} | gamer={1} | excecoes={2}",
                _isAdmin ? "KERNEL_TURBO" : "USER_STD",
                _settings.ProtectGames ? "ON" : "OFF",
                excCount), Theme.GreenPrimary);
            _consoleLog.AppendLine("SHIELD :: deteccao comportamental (GPU/VRAM + Fullscreen + CPU/RAM)", Theme.GreenMuted);
            _consoleLog.AppendLine("READY :: pressione [CTRL+ALT+R] ou clique acima para purgar", Theme.GreenSoft);

            RefreshRamStats();

            // Sync Startup toggle asynchronously with real OS registration (zero startup latency)
            ThreadPool.QueueUserWorkItem((state) =>
            {
                bool actual = StartupManager.IsRegisteredInSystem();
                if (actual != _settings.StartWithWindows && !IsDisposed && IsHandleCreated)
                {
                    BeginInvoke(new Action(() =>
                    {
                        _settings.StartWithWindows = actual;
                        _rowStartup.SetCheckedSilent(actual);
                    }));
                }
            });
        }

        protected override void SetVisibleCore(bool value)
        {
            if (_startHidden && value)
            {
                _startHidden = false;
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        private void InitializeWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(560, 784);
            BackColor = Theme.BgMain;
            ForeColor = Theme.GreenText;
            Text = "RamOPT";
            ShowInTaskbar = !_startHidden;
            DoubleBuffered = true;

            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null)
                {
                    this.Icon = exeIcon;
                }
            }
            catch { }

            try
            {
                int darkMode = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                int noRound = NativeMethods.DWMWCP_DONOTROUND;
                NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(int));
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            using (Pen outer = new Pen(Theme.BorderMid, 1f))
            {
                g.DrawRectangle(outer, 0, 0, Width - 1, Height - 1);
            }

            using (Pen corner = new Pen(Theme.GreenPrimary, 1f))
            {
                int len = 10;
                g.DrawLine(corner, 0, 0, len, 0);
                g.DrawLine(corner, 0, 0, 0, len);
                g.DrawLine(corner, Width - 1 - len, 0, Width - 1, 0);
                g.DrawLine(corner, Width - 1, 0, Width - 1, len);
                g.DrawLine(corner, 0, Height - 1, len, Height - 1);
                g.DrawLine(corner, 0, Height - 1 - len, 0, Height - 1);
                g.DrawLine(corner, Width - 1 - len, Height - 1, Width - 1, Height - 1);
                g.DrawLine(corner, Width - 1, Height - 1 - len, Width - 1, Height - 1);
            }
        }

        private void InitializeComponents()
        {
            _termTip = TerminalTooltip.Create();

            // --- HEADER ---
            _headerPanel = new Panel
            {
                Location = new Point(1, 1),
                Size = new Size(Width - 2, 56),
                BackColor = Theme.BgHeader
            };
            _headerPanel.Paint += (s, e) =>
            {
                using (Pen div = new Pen(Theme.BorderDim, 1f))
                {
                    e.Graphics.DrawLine(div, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
                }
            };

            MouseEventHandler dragHandler = (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    NativeMethods.ReleaseCapture();
                    NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, NativeMethods.HTCAPTION, 0);
                }
            };
            _headerPanel.MouseDown += dragHandler;

            _lblTitle = new Label
            {
                Text = "C:\\SYS> RAMOPT.EXE_",
                Font = Theme.FontTitle,
                ForeColor = Theme.GreenPrimary,
                Location = new Point(14, 8),
                AutoSize = true
            };
            _lblTitle.MouseDown += dragHandler;

            int pid = Process.GetCurrentProcess().Id;
            _lblSubtitle = new Label
            {
                Text = string.Format("// MEM_ENGINE v1.0 | PID:{0} | ZERO-KILL", pid),
                Font = Theme.FontSub,
                ForeColor = Theme.GreenMuted,
                Location = new Point(15, 32),
                AutoSize = true
            };
            _lblSubtitle.MouseDown += dragHandler;

            _lblBadge = new Label
            {
                Font = Theme.FontBadge,
                Cursor = _isAdmin ? Cursors.Default : Cursors.Hand,
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(134, 24),
                Location = new Point(328, 16)
            };
            _lblBadge.Paint += (s, e) =>
            {
                Color bCol = _isAdmin ? Theme.BorderBright : Theme.AmberWarn;
                using (Pen p = new Pen(bCol, 1f))
                    e.Graphics.DrawRectangle(p, 0, 0, _lblBadge.Width - 1, _lblBadge.Height - 1);
            };

            if (_isAdmin)
            {
                _lblBadge.Text = "[ROOT: KERNEL]";
                _lblBadge.ForeColor = Theme.GreenPrimary;
                _lblBadge.BackColor = Theme.BgAccentFill;
                _termTip.SetToolTip(_lblBadge, "Modo Kernel Turbo (Administrador): Permite purgar a Standby List do Windows NT e otimizar processos elevados.");
            }
            else
            {
                _lblBadge.Text = "[USER: ELEVATE]";
                _lblBadge.ForeColor = Theme.AmberWarn;
                _lblBadge.BackColor = Theme.AmberFill;
                _lblBadge.Click += (s, e) => RestartAsAdmin();
                _termTip.SetToolTip(_lblBadge, "Modo Usuario Padrao: Clique aqui para reiniciar como Administrador e liberar o purge da Standby List no Kernel NT.");
            }

            _btnMin = CreateWindowButton("[_]", new Point(472, 14));
            _btnMin.Click += (s, e) => WindowState = FormWindowState.Minimized;

            _btnClose = CreateWindowButton("[X]", new Point(512, 14));
            _btnClose.MouseEnter += (s, e) =>
            {
                _btnClose.ForeColor = Theme.RedCrit;
                _btnClose.FlatAppearance.BorderColor = Theme.RedCrit;
                _btnClose.BackColor = Theme.RedFill;
            };
            _btnClose.MouseLeave += (s, e) =>
            {
                _btnClose.ForeColor = Theme.GreenMuted;
                _btnClose.FlatAppearance.BorderColor = Theme.BorderDim;
                _btnClose.BackColor = Theme.BgConsole;
            };
            _btnClose.Click += (s, e) =>
            {
                if (_settings.MinimizeToTray)
                {
                    HideToTray(true);
                }
                else
                {
                    ExitApplication();
                }
            };

            _headerPanel.Controls.Add(_lblTitle);
            _headerPanel.Controls.Add(_lblSubtitle);
            _headerPanel.Controls.Add(_lblBadge);
            _headerPanel.Controls.Add(_btnMin);
            _headerPanel.Controls.Add(_btnClose);

            // --- TERMINAL RAM MONITOR ---
            _monitor = new TerminalRamMonitor
            {
                Location = new Point(18, 66),
                Size = new Size(524, 188)
            };
            _termTip.SetToolTip(_monitor, "Telemetria em tempo real da memoria RAM fisica, barra segmentada e historico de uso (osciloscopio).");

            // --- 4 STAT CELLS ---
            int cardY = 262;
            int cardW = 125;
            int cardH = 58;
            int gap = 8;
            int startX = 18;

            _cardUsed = new TerminalStatCell
            {
                Title = "EM_USO",
                AccentColor = Theme.GreenPrimary,
                Location = new Point(startX, cardY),
                Size = new Size(cardW, cardH)
            };
            _termTip.SetToolTip(_cardUsed, "Memoria RAM fisica atualmente alocada por jogos, apps e processos do sistema.");

            _cardAvail = new TerminalStatCell
            {
                Title = "LIVRE",
                AccentColor = Theme.GreenSoft,
                Location = new Point(startX + (cardW + gap), cardY),
                Size = new Size(cardW, cardH)
            };
            _termTip.SetToolTip(_cardAvail, "Memoria RAM imediatamente disponivel para alocacao sem paginacao em disco.");

            _cardCache = new TerminalStatCell
            {
                Title = "CACHE_OS",
                AccentColor = Theme.AmberWarn,
                Location = new Point(startX + (cardW + gap) * 2, cardY),
                Size = new Size(cardW, cardH)
            };
            _termTip.SetToolTip(_cardCache, "Cache de sistema / standby do Windows mantido na RAM. Em Modo Gamer com jogo ativo, preserva o cache quente do jogo.");

            _cardProcs = new TerminalStatCell
            {
                Title = "PROCS",
                AccentColor = Theme.GreenMuted,
                Location = new Point(startX + (cardW + gap) * 3, cardY),
                Size = new Size(cardW, cardH)
            };
            _termTip.SetToolTip(_cardProcs, "Total de processos ativos monitorados via syscall nativa GetPerformanceInfo (zero overhead).");

            // --- MAIN ACTION BUTTON ---
            _btnClean = new TerminalActionButton
            {
                Text = ">> EXECUTAR LIMPEZA DE RAM  [CTRL+ALT+R]",
                Location = new Point(18, 328),
                Size = new Size(524, 42)
            };
            _btnClean.Click += (s, e) => DoClean("MANUAL");
            _termTip.SetToolTip(_btnClean, "Limpa Working Sets de processos ociosos, purga a Standby List do Kernel NT e combina paginas duplicadas. Jogos detectados e excecoes ficam 100% blindados!");

            // --- CONSOLE OUTPUT LOG ---
            _consoleLog = new TerminalLogBox
            {
                Location = new Point(18, 378),
                Size = new Size(524, 78)
            };

            // --- EXCEPTIONS BUTTON ---
            _btnExceptions = new Button
            {
                Location = new Point(18, 464),
                Size = new Size(524, 34),
                BackColor = Theme.BgPanel,
                ForeColor = Theme.GreenSoft,
                FlatStyle = FlatStyle.Flat,
                Font = Theme.FontRowBold,
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleCenter
            };
            _btnExceptions.FlatAppearance.BorderSize = 1;
            _btnExceptions.FlatAppearance.BorderColor = Theme.BorderMid;
            _btnExceptions.FlatAppearance.MouseOverBackColor = Theme.BgHover;
            _btnExceptions.MouseEnter += (s, e) =>
            {
                _btnExceptions.ForeColor = Theme.GreenPrimary;
                _btnExceptions.FlatAppearance.BorderColor = Theme.GreenPrimary;
            };
            _btnExceptions.MouseLeave += (s, e) =>
            {
                _btnExceptions.ForeColor = Theme.GreenSoft;
                _btnExceptions.FlatAppearance.BorderColor = Theme.BorderMid;
            };
            _btnExceptions.Click += (s, e) => OpenExceptionsManager();
            UpdateExceptionsButtonLabel();
            _termTip.SetToolTip(_btnExceptions, "Abre a whitelist de processos que nunca devem ter o cache da RAM limpo (ex: jogos especificos, IDEs, gravadores).");

            // --- SETTINGS PANEL (8 compact terminal rows) ---
            _panelSettings = new Panel
            {
                Location = new Point(18, 506),
                Size = new Size(524, 262),
                BackColor = Theme.BgPanel
            };
            _panelSettings.Paint += (s, e) =>
            {
                string rightTag = GetSettingsHeaderTag();
                Theme.DrawTerminalFrame(e.Graphics, new Rectangle(0, 0, _panelSettings.Width - 1, _panelSettings.Height - 1),
                    "CONFIG_FLAGS", rightTag, Theme.BorderDim);
            };

            int rowX = 10;
            int rowW = 504;
            int rowH = 28;
            int rowStep = 29;
            int y0 = 24;

            _rowProtectGames = new TerminalToggleRow
            {
                Title = "MODO GAMER: Blindar jogos (GPU/VRAM + Tela Cheia)",
                HelpText = "Detector comportamental inteligente: identifica jogos automaticamente via GPU/VRAM dedicada (D3DKMT), tela cheia/borderless, CPU+RAM e pastas de jogos. Mantem o jogo blindado na sessao mesmo no Alt+Tab e usa purge seguro na Standby List para evitar travadas e quedas de FPS.",
                Checked = _settings.ProtectGames,
                Location = new Point(rowX, y0),
                Size = new Size(rowW, rowH)
            };
            _rowProtectGames.CheckedChanged += (s, e) =>
            {
                _settings.ProtectGames = _rowProtectGames.Checked;
                _settings.Save();
                _consoleLog.AppendLine("CFG :: modo_gamer=" + (_settings.ProtectGames ? "ON" : "OFF"), Theme.GreenSoft);
            };
            _rowProtectGames.AttachHelpTip(_termTip, _rowProtectGames.HelpText);

            _rowShowDetected = new TerminalToggleRow
            {
                Title = "LOG GAMER: Exibir jogos detectados no console",
                HelpText = "Opcional: quando ativado, mostra no CONSOLE_OUT e nas notificacoes qual processo de jogo foi detectado e blindado automaticamente pelo Modo Gamer.",
                Checked = _settings.ShowDetectedGames,
                Location = new Point(rowX, y0 + rowStep),
                Size = new Size(rowW, rowH)
            };
            _rowShowDetected.CheckedChanged += (s, e) =>
            {
                _settings.ShowDetectedGames = _rowShowDetected.Checked;
                _settings.Save();
                if (_settings.ShowDetectedGames)
                {
                    List<DetectedGameInfo> games = GameDetector.GetActiveStickyGames();
                    if (games.Count > 0)
                    {
                        _consoleLog.AppendLine(string.Format("GAMER_SHIELD :: {0} ativo(s): {1}",
                            games.Count, FormatDetectedGames(games)), Theme.GreenPrimary);
                    }
                    else
                    {
                        _consoleLog.AppendLine("GAMER_SHIELD :: exibicao ativada (nenhum jogo detectado agora)", Theme.GreenSoft);
                    }
                }
            };
            _rowShowDetected.AttachHelpTip(_termTip, _rowShowDetected.HelpText);

            _rowAutoClean = new TerminalToggleRow
            {
                Title = string.Format("AUTO-CLEAN: Limpar RAM acima de {0}%", _settings.AutoCleanThreshold),
                HelpText = "Monitora a memoria em segundo plano. Se o uso ultrapassar o limite configurado, limpa automaticamente (com intervalo minimo de 2 minutos).",
                Checked = _settings.AutoCleanEnabled,
                Location = new Point(rowX, y0 + rowStep * 2),
                Size = new Size(rowW, rowH)
            };
            _rowAutoClean.CheckedChanged += (s, e) =>
            {
                _settings.AutoCleanEnabled = _rowAutoClean.Checked;
                _settings.Save();
                _consoleLog.AppendLine("CFG :: auto_clean_80=" + (_settings.AutoCleanEnabled ? "ON" : "OFF"), Theme.GreenSoft);
            };
            _rowAutoClean.AttachHelpTip(_termTip, _rowAutoClean.HelpText);

            _rowTimerClean = new TerminalTimerToggleRow
            {
                Location = new Point(rowX, y0 + rowStep * 3),
                Size = new Size(rowW, rowH),
                IntervalUnit = _settings.GetNormalizedTimerUnit(),
                IntervalValue = _settings.TimerCleanValue,
                HelpText = "Executa a limpeza de RAM automaticamente no intervalo definido (clique em [MIN]/[SEG] para alternar a unidade; minimo seguro: 10 seg ou 1 min).\n\nRECOMENDADO: Ative o Modo Gamer ou adicione seus aplicativos/jogos na Lista de Excecoes para evitar travadas no sistema ou quedas de FPS durante a execucao automatica."
            };
            _rowTimerClean.SetCheckedSilent(_settings.TimerCleanEnabled);
            _rowTimerClean.ConfigChanged += (s, e) =>
            {
                _settings.TimerCleanEnabled = _rowTimerClean.Checked;
                _settings.TimerCleanValue = _rowTimerClean.IntervalValue;
                _settings.TimerCleanUnit = _rowTimerClean.IntervalUnit;
                _settings.Save();
                _lastTimerCleanTime = DateTime.Now;
                _panelSettings.Invalidate();
                _consoleLog.AppendLine(string.Format("CFG :: timer_auto={0} ({1} {2})",
                    _settings.TimerCleanEnabled ? "ON" : "OFF",
                    _settings.TimerCleanValue,
                    _settings.GetNormalizedTimerUnit()), Theme.GreenSoft);
            };
            _rowTimerClean.AttachHelpTip(_termTip, _rowTimerClean.HelpText);

            _rowTray = new TerminalToggleRow
            {
                Title = "TRAY MODE: Minimizar para bandeja ao fechar",
                HelpText = "Ao clicar em [X], o RamOPT continua rodando silenciosamente na bandeja perto do relogio com atalho global e limpeza automatica ativos.",
                Checked = _settings.MinimizeToTray,
                Location = new Point(rowX, y0 + rowStep * 4),
                Size = new Size(rowW, rowH)
            };
            _rowTray.CheckedChanged += (s, e) =>
            {
                _settings.MinimizeToTray = _rowTray.Checked;
                _settings.Save();
            };
            _rowTray.AttachHelpTip(_termTip, _rowTray.HelpText);

            _rowStartup = new TerminalToggleRow
            {
                Title = "STARTUP: Iniciar com o Windows (na bandeja)",
                HelpText = "Inicia o RamOPT automaticamente ao ligar o Windows, ja oculto na bandeja perto do relogio (com --minimized).\n\nSe ativado como Administrador, cria uma tarefa agendada com privilegios elevados (Modo Kernel sem pedir UAC no boot).",
                Checked = _settings.StartWithWindows,
                Location = new Point(rowX, y0 + rowStep * 5),
                Size = new Size(rowW, rowH)
            };
            _rowStartup.CheckedChanged += (s, e) =>
            {
                bool wantEnable = _rowStartup.Checked;
                string modeUsed;
                bool ok = StartupManager.SetEnabled(wantEnable, out modeUsed);
                if (!ok && wantEnable)
                {
                    _rowStartup.SetCheckedSilent(false);
                    _settings.StartWithWindows = false;
                    _settings.Save();
                    _consoleLog.AppendLine("ERR :: falha ao registrar inicializacao com o Windows", Theme.RedCrit);
                    return;
                }
                _settings.StartWithWindows = wantEnable;
                _settings.Save();
                _consoleLog.AppendLine(string.Format("CFG :: start_with_windows={0} [{1}]",
                    wantEnable ? "ON" : "OFF", modeUsed), Theme.GreenSoft);
            };
            _rowStartup.AttachHelpTip(_termTip, _rowStartup.HelpText);

            _rowHotkey = new TerminalToggleRow
            {
                Title = "HOTKEY GLOBAL: Atalho [Ctrl + Alt + R]",
                HelpText = "Executa a limpeza instantanea a qualquer momento via Ctrl + Alt + R, inclusive dentro de jogos em tela cheia sem precisar dar Alt+Tab.",
                Checked = _settings.EnableGlobalHotkey,
                Location = new Point(rowX, y0 + rowStep * 6),
                Size = new Size(rowW, rowH)
            };
            _rowHotkey.CheckedChanged += (s, e) =>
            {
                _settings.EnableGlobalHotkey = _rowHotkey.Checked;
                _settings.Save();
                if (_settings.EnableGlobalHotkey)
                    RegisterGlobalHotkey();
                else
                    UnregisterGlobalHotkey();
                _consoleLog.AppendLine("CFG :: hotkey_ctrl_alt_r=" + (_settings.EnableGlobalHotkey ? "ON" : "OFF"), Theme.GreenSoft);
            };
            _rowHotkey.AttachHelpTip(_termTip, _rowHotkey.HelpText);

            _rowNotify = new TerminalToggleRow
            {
                Title = "NOTIFICACOES: Alertar na bandeja ao limpar",
                HelpText = "Exibe um aviso discreto perto do relogio informando quantos GB/MB foram liberados apos cada limpeza.",
                Checked = _settings.ShowNotificationOnClean,
                Location = new Point(rowX, y0 + rowStep * 7),
                Size = new Size(rowW, rowH)
            };
            _rowNotify.CheckedChanged += (s, e) =>
            {
                _settings.ShowNotificationOnClean = _rowNotify.Checked;
                _settings.Save();
            };
            _rowNotify.AttachHelpTip(_termTip, _rowNotify.HelpText);

            _panelSettings.Controls.Add(_rowProtectGames);
            _panelSettings.Controls.Add(_rowShowDetected);
            _panelSettings.Controls.Add(_rowAutoClean);
            _panelSettings.Controls.Add(_rowTimerClean);
            _panelSettings.Controls.Add(_rowTray);
            _panelSettings.Controls.Add(_rowStartup);
            _panelSettings.Controls.Add(_rowHotkey);
            _panelSettings.Controls.Add(_rowNotify);

            Controls.Add(_headerPanel);
            Controls.Add(_monitor);
            Controls.Add(_cardUsed);
            Controls.Add(_cardAvail);
            Controls.Add(_cardCache);
            Controls.Add(_cardProcs);
            Controls.Add(_btnClean);
            Controls.Add(_consoleLog);
            Controls.Add(_btnExceptions);
            Controls.Add(_panelSettings);
        }

        private string GetSettingsHeaderTag()
        {
            if (_settings != null && _settings.TimerCleanEnabled)
            {
                int totalSec = _settings.GetTimerIntervalSeconds();
                double elapsed = (DateTime.Now - _lastTimerCleanTime).TotalSeconds;
                int remain = Math.Max(0, totalSec - (int)elapsed);
                TimeSpan ts = TimeSpan.FromSeconds(remain);
                if (ts.TotalHours >= 1)
                    return string.Format("NEXT {0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
                return string.Format("NEXT {0:00}:{1:00}", ts.Minutes, ts.Seconds);
            }
            return "AUTO_SAVE";
        }

        private string FormatDetectedGames(List<DetectedGameInfo> games)
        {
            List<string> parts = new List<string>();
            int limit = Math.Min(3, games.Count);
            for (int i = 0; i < limit; i++)
            {
                parts.Add(string.Format("{0} ({1})", games[i].Name, games[i].Reason));
            }
            return string.Join(", ", parts.ToArray());
        }

        private Button CreateWindowButton(string text, Point loc)
        {
            Button btn = new Button
            {
                Text = text,
                Font = Theme.FontRowBold,
                ForeColor = Theme.GreenMuted,
                BackColor = Theme.BgConsole,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(34, 28),
                Location = loc,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Theme.BorderDim;
            btn.FlatAppearance.MouseOverBackColor = Theme.BgHover;
            btn.MouseEnter += (s, e) =>
            {
                btn.ForeColor = Theme.GreenPrimary;
                btn.FlatAppearance.BorderColor = Theme.GreenPrimary;
            };
            btn.MouseLeave += (s, e) =>
            {
                btn.ForeColor = Theme.GreenMuted;
                btn.FlatAppearance.BorderColor = Theme.BorderDim;
            };
            return btn;
        }

        private void UpdateExceptionsButtonLabel()
        {
            int count = _settings.CustomExceptions != null ? _settings.CustomExceptions.Count : 0;
            _btnExceptions.Text = string.Format("[+] GERENCIAR LISTA DE EXCECOES ({0} PROTEGIDO{1})...",
                count, count == 1 ? "" : "S");
        }

        private void OpenExceptionsManager()
        {
            using (ExceptionsForm form = new ExceptionsForm(_settings))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    UpdateExceptionsButtonLabel();
                    int count = _settings.CustomExceptions != null ? _settings.CustomExceptions.Count : 0;
                    _consoleLog.AppendLine(string.Format("WHITELIST :: atualizada ({0} processo(s) blindado(s))", count), Theme.GreenPrimary);
                }
            }
        }

        #region Tray Icon & Bug-Free Terminal Context Menu

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip
            {
                Renderer = new TerminalMenuRenderer(),
                ShowImageMargin = false,
                ShowCheckMargin = false,
                DropShadowEnabled = true,
                AutoClose = true,
                BackColor = Theme.BgConsole,
                ForeColor = Theme.GreenText,
                Font = Theme.FontMenu,
                Padding = new Padding(2, 4, 2, 4)
            };

            _trayHeaderItem = new ToolStripMenuItem("// RAM: --% (--/-- GB)")
            {
                Enabled = false,
                Font = Theme.FontRowBold,
                Padding = new Padding(8, 4, 12, 4)
            };

            _trayCleanItem = new ToolStripMenuItem(">> LIMPAR RAM AGORA   [Ctrl+Alt+R]")
            {
                Tag = "PRIMARY",
                Font = Theme.FontMenuBold,
                Padding = new Padding(8, 5, 12, 5)
            };
            _trayCleanItem.Click += (s, e) => DoClean("MANUAL");

            _trayGamerItem = new ToolStripMenuItem("[ON ] MODO GAMER (Blindar Jogos)")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayGamerItem.Click += (s, e) =>
            {
                _settings.ProtectGames = !_settings.ProtectGames;
                _settings.Save();
                _rowProtectGames.SetCheckedSilent(_settings.ProtectGames);
                _consoleLog.AppendLine("TRAY :: modo_gamer=" + (_settings.ProtectGames ? "ON" : "OFF"), Theme.GreenSoft);
            };

            _trayAutoItem = new ToolStripMenuItem("[ON ] AUTO-CLEAN (>80%)")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayAutoItem.Click += (s, e) =>
            {
                _settings.AutoCleanEnabled = !_settings.AutoCleanEnabled;
                _settings.Save();
                _rowAutoClean.SetCheckedSilent(_settings.AutoCleanEnabled);
                _consoleLog.AppendLine("TRAY :: auto_clean=" + (_settings.AutoCleanEnabled ? "ON" : "OFF"), Theme.GreenSoft);
            };

            _trayTimerItem = new ToolStripMenuItem("[OFF] TIMER AUTO (5 MIN)")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayTimerItem.Click += (s, e) =>
            {
                _settings.TimerCleanEnabled = !_settings.TimerCleanEnabled;
                _settings.Save();
                _lastTimerCleanTime = DateTime.Now;
                _rowTimerClean.SetCheckedSilent(_settings.TimerCleanEnabled);
                _panelSettings.Invalidate();
                _consoleLog.AppendLine(string.Format("TRAY :: timer_auto={0} ({1} {2})",
                    _settings.TimerCleanEnabled ? "ON" : "OFF",
                    _settings.TimerCleanValue,
                    _settings.GetNormalizedTimerUnit()), Theme.GreenSoft);
            };

            _trayExceptionsItem = new ToolStripMenuItem("[+]  EXCECOES / WHITELIST...")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayExceptionsItem.Click += (s, e) =>
            {
                RestoreFromTray();
                OpenExceptionsManager();
            };

            _trayOpenItem = new ToolStripMenuItem(">    ABRIR TERMINAL")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayOpenItem.Click += (s, e) =>
            {
                if (this.Visible && this.WindowState != FormWindowState.Minimized)
                {
                    HideToTray(false);
                }
                else
                {
                    RestoreFromTray();
                }
            };

            _trayExitItem = new ToolStripMenuItem("X    ENCERRAR RAMOPT")
            {
                Tag = "DANGER",
                Padding = new Padding(8, 5, 12, 5)
            };
            _trayExitItem.Click += (s, e) => ExitApplication();

            _trayMenu.Items.Add(_trayHeaderItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayCleanItem);
            _trayMenu.Items.Add(_trayGamerItem);
            _trayMenu.Items.Add(_trayAutoItem);
            _trayMenu.Items.Add(_trayTimerItem);
            _trayMenu.Items.Add(_trayExceptionsItem);
            _trayMenu.Items.Add(_trayOpenItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayExitItem);

            // Handle MouseUp manually + SetForegroundWindow to prevent Windows 10/11 stuck-menu bug
            _trayIcon = new NotifyIcon
            {
                Text = "RamOPT",
                Visible = true
            };
            if (this.Icon != null)
            {
                _trayIcon.Icon = this.Icon;
            }

            _trayIcon.MouseUp += OnTrayMouseUp;
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
        }

        private void OnTrayMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                ShowTrayMenuSafely();
            }
            else if (e.Button == MouseButtons.Left)
            {
                if (_trayMenu != null && _trayMenu.Visible)
                {
                    _trayMenu.Close();
                }
            }
        }

        private void ShowTrayMenuSafely()
        {
            if (_trayMenu == null)
                return;

            _trayHeaderItem.Text = string.Format("// RAM: {0}% ({1:0.0}/{2:0.0} GB) | {3}",
                _lastSnapshot.LoadPercent,
                _lastSnapshot.UsedGB,
                _lastSnapshot.TotalGB,
                _isAdmin ? "ROOT" : "USER");

            _trayCleanItem.Enabled = !_isCleaning;
            _trayCleanItem.Text = _isCleaning
                ? "[...] LIMPANDO MEMORIA..."
                : ">> LIMPAR RAM AGORA   [Ctrl+Alt+R]";

            _trayGamerItem.Text = (_settings.ProtectGames ? "[ON ] " : "[OFF] ") + "MODO GAMER (Blindar Jogos)";
            _trayAutoItem.Text = string.Format("{0} AUTO-CLEAN (>{1}%)",
                _settings.AutoCleanEnabled ? "[ON ] " : "[OFF] ",
                _settings.AutoCleanThreshold);
            _trayTimerItem.Text = string.Format("{0} TIMER AUTO ({1} {2})",
                _settings.TimerCleanEnabled ? "[ON ] " : "[OFF] ",
                _settings.TimerCleanValue,
                _settings.GetNormalizedTimerUnit());

            bool isShown = this.Visible && this.WindowState != FormWindowState.Minimized;
            _trayOpenItem.Text = isShown ? "_    MINIMIZAR PARA BANDEJA" : ">    ABRIR TERMINAL";

            IntPtr h = this.Handle;
            NativeMethods.SetForegroundWindow(h);

            Point cursor = Cursor.Position;
            Rectangle workArea = Screen.FromPoint(cursor).WorkingArea;
            Size menuSize = _trayMenu.GetPreferredSize(Size.Empty);

            int x = cursor.X;
            int y = cursor.Y - menuSize.Height;

            if (x + menuSize.Width > workArea.Right)
                x = workArea.Right - menuSize.Width - 4;
            if (x < workArea.Left)
                x = workArea.Left + 4;
            if (y < workArea.Top)
                y = cursor.Y;
            if (y + menuSize.Height > workArea.Bottom)
                y = workArea.Bottom - menuSize.Height - 4;

            _trayMenu.Show(new Point(x, y));
        }

        private void HideToTray(bool notify)
        {
            Hide();
            ShowInTaskbar = false;
            if (notify && _settings.ShowNotificationOnClean)
            {
                _trayIcon.ShowBalloonTip(1500, "RamOPT", "Ativo na bandeja [Ctrl+Alt+R para limpar].", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            Show();
            ShowInTaskbar = true;
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            BringToFront();
            Activate();
            NativeMethods.SetForegroundWindow(Handle);
        }

        private void ExitApplication()
        {
            _allowRealExit = true;
            if (_trayMenu != null && _trayMenu.Visible)
            {
                _trayMenu.Close();
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
            }
            Close();
            Application.Exit();
        }

        private void UpdateTrayIcon(int percent)
        {
            if (_trayMenu != null && _trayMenu.Visible)
                return;

            if (percent == _lastTrayPercent && _currentTrayIcon != null)
                return;

            try
            {
                using (Bitmap bmp = new Bitmap(16, 16))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.None;
                        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                        g.Clear(Theme.BgConsole);

                        Color borderCol = Theme.GetLoadColor(percent);

                        using (Pen pen = new Pen(borderCol, 1f))
                        {
                            g.DrawRectangle(pen, 0, 0, 15, 15);
                        }

                        using (Font font = new Font("Consolas", 7.5f, FontStyle.Bold))
                        using (Brush brush = new SolidBrush(borderCol))
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        {
                            string txt = percent > 99 ? "99" : percent.ToString("00");
                            g.DrawString(txt, font, brush, new RectangleF(-1, 1, 18, 15), sf);
                        }
                    }

                    IntPtr newHIcon = bmp.GetHicon();
                    Icon newIcon = Icon.FromHandle(newHIcon);

                    Icon oldIcon = _currentTrayIcon;
                    IntPtr oldHIcon = _currentTrayHIcon;

                    _currentTrayIcon = newIcon;
                    _currentTrayHIcon = newHIcon;
                    _lastTrayPercent = percent;

                    _trayIcon.Icon = newIcon;
                    _trayIcon.Text = string.Format("RamOPT | RAM: {0}% ({1:0.0}/{2:0.0} GB)",
                        percent, _lastSnapshot.UsedGB, _lastSnapshot.TotalGB);

                    if (oldIcon != null)
                    {
                        oldIcon.Dispose();
                    }
                    if (oldHIcon != IntPtr.Zero)
                    {
                        NativeMethods.DestroyIcon(oldHIcon);
                    }
                }
            }
            catch
            {
            }
        }

        #endregion

        private void OnRefreshTick()
        {
            _tickCounter++;

            if (this.Visible && this.WindowState != FormWindowState.Minimized)
            {
                _cursorBlink = !_cursorBlink;
                _lblTitle.Text = _cursorBlink ? "C:\\SYS> RAMOPT.EXE_" : "C:\\SYS> RAMOPT.EXE ";

                if (_settings.TimerCleanEnabled)
                {
                    // Refresh live countdown tag in CONFIG_FLAGS header
                    _panelSettings.Invalidate(new Rectangle(_panelSettings.Width - 140, 0, 140, 22));
                }
            }

            RefreshRamStats();

            // Run lightweight behavioral game detector every 3 seconds (every 2nd tick) when Gamer Mode is ON
            if (_settings.ProtectGames && (_tickCounter % 2 == 0) && !_isCleaning)
            {
                if (Interlocked.CompareExchange(ref _isDetecting, 1, 0) == 0)
                {
                    ulong totalRam = _lastSnapshot.TotalBytes;
                    ThreadPool.QueueUserWorkItem((state) =>
                    {
                        try
                        {
                            List<DetectedGameInfo> newlyDetected = GameDetector.SampleAndDetect(totalRam);
                            if (newlyDetected != null && newlyDetected.Count > 0 && _settings.ShowDetectedGames)
                            {
                                if (!IsDisposed && IsHandleCreated)
                                {
                                    BeginInvoke(new Action(() =>
                                    {
                                        _consoleLog.AppendLine("GAMER_SHIELD :: detectado: " + FormatDetectedGames(newlyDetected), Theme.GreenPrimary);
                                    }));
                                }
                            }
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _isDetecting, 0);
                        }
                    });
                }
            }
        }

        private void RefreshRamStats()
        {
            RamSnapshot snap = MemoryEngine.GetSnapshot();
            _lastSnapshot = snap;

            if (this.Visible && this.WindowState != FormWindowState.Minimized)
            {
                _monitor.UpdateValues(snap.LoadPercent, snap.UsedGB, snap.AvailGB, snap.TotalGB, snap.SystemCacheGB);

                _cardUsed.SetData(string.Format("{0:0.0} GB", snap.UsedGB), string.Format("{0}% aloc.", snap.LoadPercent));
                _cardAvail.SetData(string.Format("{0:0.0} GB", snap.AvailGB), "disponivel");
                _cardCache.SetData(string.Format("{0:0.0} GB", snap.SystemCacheGB), "standby/sys");
                _cardProcs.SetData(snap.ProcessCount.ToString(), "ativos");
            }

            UpdateTrayIcon((int)snap.LoadPercent);

            if (!_isCleaning)
            {
                // 1. Timed periodic auto-clean (user interval in seconds or minutes)
                if (_settings.TimerCleanEnabled)
                {
                    int intervalSec = _settings.GetTimerIntervalSeconds();
                    if ((DateTime.Now - _lastTimerCleanTime).TotalSeconds >= intervalSec)
                    {
                        _lastTimerCleanTime = DateTime.Now;
                        DoClean("TIMER");
                        return;
                    }
                }

                // 2. Threshold auto-clean (> 80% RAM)
                if (_settings.AutoCleanEnabled && snap.LoadPercent >= _settings.AutoCleanThreshold)
                {
                    TimeSpan elapsed = DateTime.Now - _lastCleanTime;
                    if (elapsed.TotalMinutes >= 2)
                    {
                        DoClean("THRESHOLD");
                    }
                }
            }
        }

        public void DoClean(string triggerMode)
        {
            if (_isCleaning)
                return;

            _isCleaning = true;
            _btnClean.IsBusy = true;
            _btnClean.Enabled = false;

            bool protectGames = _settings.ProtectGames;
            bool showDetected = _settings.ShowDetectedGames;
            ExceptionMatcher matcherSnapshot = _settings.CreateMatcher();

            if (triggerMode == "TIMER")
            {
                _consoleLog.AppendLine(string.Format("TIMER_PURGE :: ciclo {0} {1} atingido, limpando RAM...",
                    _settings.TimerCleanValue, _settings.GetNormalizedTimerUnit()), Theme.AmberWarn);
            }
            else if (triggerMode == "THRESHOLD")
            {
                _consoleLog.AppendLine("AUTO_PURGE :: limite de RAM excedido, executando limpeza...", Theme.AmberWarn);
            }
            else
            {
                _consoleLog.AppendLine("EXEC :: iniciando purge de working sets + standby list...", Theme.AmberWarn);
            }

            ThreadPool.QueueUserWorkItem((state) =>
            {
                CleanResult res = MemoryEngine.PerformClean(protectGames, matcherSnapshot);
                _lastCleanTime = DateTime.Now;
                _lastTimerCleanTime = DateTime.Now;

                if (IsDisposed || !IsHandleCreated)
                    return;

                BeginInvoke(new Action(() =>
                {
                    _isCleaning = false;
                    _btnClean.IsBusy = false;
                    _btnClean.Enabled = true;

                    _lastTrayPercent = -1;
                    RefreshRamStats();

                    string standbyTag = res.UsedGameSafeStandbyPurge ? "SAFE_GAME" : (res.KernelCleaned ? "FULL_NT" : "STD");
                    _consoleLog.AppendLine(
                        string.Format("PURGE_OK :: -{0:0.00} GB ({1:0} MB) | {2}% -> {3}% | {4}ms [{5}]",
                            res.FreedGB, res.FreedMB, res.Before.LoadPercent, res.After.LoadPercent, res.ElapsedMs, standbyTag),
                        Theme.GreenPrimary);

                    if (showDetected && !string.IsNullOrEmpty(res.ProtectedProcessNames))
                    {
                        _consoleLog.AppendLine(
                            string.Format("SHIELD :: {0} limpos | blindados: {1}", res.ProcessesCleaned, res.ProtectedProcessNames),
                            Theme.GreenSoft);
                    }
                    else if (res.ProtectedGamesCount > 0)
                    {
                        _consoleLog.AppendLine(
                            string.Format("PROCS :: {0} limpos | Modo Gamer blindou {1} processo(s) de jogo",
                                res.ProcessesCleaned, res.ProtectedGamesCount),
                            Theme.GreenSoft);
                    }
                    else
                    {
                        _consoleLog.AppendLine(
                            string.Format("PROCS :: {0}/{1} otimizados | kernel={2}",
                                res.ProcessesCleaned, res.TotalProcesses, res.KernelCleaned ? "OK" : "STD"),
                            Theme.GreenSoft);
                    }

                    if (_settings.ShowNotificationOnClean)
                    {
                        string title = triggerMode == "TIMER"
                            ? "RamOPT: Limpeza Programada"
                            : (triggerMode == "THRESHOLD" ? "RamOPT: Auto-Clean" : "RamOPT: RAM Liberada");
                        string msg = string.Format("-{0:0.00} GB ({1:0} MB) | {2}% -> {3}% ({4}ms)",
                            res.FreedGB, res.FreedMB, res.Before.LoadPercent, res.After.LoadPercent, res.ElapsedMs);
                        if (showDetected && !string.IsNullOrEmpty(res.ProtectedProcessNames))
                        {
                            msg += string.Format("\nBlindado: {0}", res.ProtectedProcessNames);
                        }
                        _trayIcon.ShowBalloonTip(2500, title, msg, ToolTipIcon.Info);
                    }
                }));
            });
        }

        private void RestartAsAdmin()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    Arguments = "--restart",
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                // Release mutex ONLY after elevation succeeds (the new instance retries mutex for 2.5s via --restart)
                Program.ReleaseSingleInstanceMutex();
                ExitApplication();
            }
            catch
            {
                _consoleLog.AppendLine("ERR :: elevacao UAC cancelada pelo usuario", Theme.AmberWarn);
            }
        }

        #region Hotkey & Single-Instance Wakeup

        private void RegisterGlobalHotkey()
        {
            if (_settings.EnableGlobalHotkey)
            {
                NativeMethods.RegisterHotKey(Handle, HOTKEY_ID, NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x52);
            }
        }

        private void UnregisterGlobalHotkey()
        {
            NativeMethods.UnregisterHotKey(Handle, HOTKEY_ID);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                if (m.WParam.ToInt32() == HOTKEY_ID)
                {
                    DoClean("MANUAL");
                }
            }
            else if (m.Msg == Program.WM_SHOWME)
            {
                RestoreFromTray();
            }
            base.WndProc(ref m);
        }

        #endregion

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowRealExit && _settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray(false);
                return;
            }

            UnregisterGlobalHotkey();

            if (_refreshTimer != null)
            {
                _refreshTimer.Stop();
                _refreshTimer.Dispose();
                _refreshTimer = null;
            }

            if (_trayMenu != null)
            {
                _trayMenu.Dispose();
                _trayMenu = null;
            }

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            if (_currentTrayIcon != null)
            {
                _currentTrayIcon.Dispose();
                _currentTrayIcon = null;
            }

            if (_currentTrayHIcon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_currentTrayHIcon);
                _currentTrayHIcon = IntPtr.Zero;
            }

            if (_termTip != null)
            {
                _termTip.Dispose();
                _termTip = null;
            }

            base.OnFormClosing(e);
        }
    }
}
