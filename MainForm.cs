using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace RamOPT
{
    public class MainForm : Form
    {
        private AppSettings _settings;
        private bool _isAdmin;
        private System.Windows.Forms.Timer _refreshTimer;
        private long _lastCleanTicks = 0;
        private long _lastTimerCleanTicks = DateTime.UtcNow.Ticks;
        private int _tickCounter = 0;
        private int _isDetecting = 0;
        private int _isCleaning = 0;
        private int _isClosing = 0;
        private int _startupToggleGen = 0;
        private bool _allowRealExit = false;
        private bool _startHidden = false;
        private bool _cursorBlink = true;
        private bool _hotkeyRegistered = false;
        private bool _isInitialized = false;
        private ToolTip _termTip;

        // Event-driven foreground hook (0% CPU idle!)
        private NativeMethods.WinEventDelegate _fgWinEventDelegate;
        private IntPtr _fgHookHandle = IntPtr.Zero;

        private RamSnapshot _lastSnapshot = new RamSnapshot();

        // DPI-aware tray icon tracking (zero GDI handle leak!)
        private int _lastTrayPercent = -1;
        private Icon _currentTrayIcon = null;

        // Header controls
        private DoubleBufferedPanel _headerPanel;
        private Label _lblTitle;
        private Label _lblSubtitle;
        private Label _lblBadge;
        private Button _btnMin;
        private Button _btnClose;

        // Main controls
        private TerminalRamMonitor _monitor;
        private TerminalStatCell _cardUsed;
        private TerminalStatCell _cardAvail;
        private TerminalStatCell _cardStandby;
        private TerminalStatCell _cardProcs;

        private TerminalActionButton _btnClean;
        private TerminalLogBox _consoleLog;
        private Button _btnExceptions;
        private Button _btnProfile;
        private Button _btnShieldViewer;

        // Settings panel
        private DoubleBufferedPanel _panelSettings;
        private TerminalToggleRow _rowProtectGames;
        private TerminalToggleRow _rowAudioShield;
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
        private ToolStripMenuItem _trayProfileItem;
        private ToolStripMenuItem _trayGamerItem;
        private ToolStripMenuItem _trayAudioItem;
        private ToolStripMenuItem _trayAutoItem;
        private ToolStripMenuItem _trayTimerItem;
        private ToolStripMenuItem _trayShieldItem;
        private ToolStripMenuItem _trayExceptionsItem;
        private ToolStripMenuItem _trayOpenItem;
        private ToolStripMenuItem _trayExitItem;

        private const int HOTKEY_ID = 9001;

        public MainForm(bool cliStartMinimized = false)
        {
            _settings = AppSettings.Load();
            GameDetector.LoadUserNonGames(_settings.CustomNonGames);
            _isAdmin = NativeMethods.IsAdministrator();
            _startHidden = cliStartMinimized || (_settings.StartMinimized && _settings.MinimizeToTray);
            Interlocked.Exchange(ref _lastTimerCleanTicks, DateTime.UtcNow.Ticks);

            InitializeWindow();
            InitializeComponents();
            InitializeTray();

            // Force handle creation immediately so hotkeys, WM_SHOWME, UIPI filter and tray work even if hidden
            IntPtr h = this.Handle;
            try
            {
                // Allow non-elevated second instance to wake an elevated tray instance (fixes Windows UIPI drop!)
                NativeMethods.ChangeWindowMessageFilterEx(h, (uint)Program.WM_SHOWME, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);
            }
            catch { }

            RegisterGlobalHotkey();
            InstallForegroundHook();
            _isInitialized = true;

            _refreshTimer = new System.Windows.Forms.Timer();
            _refreshTimer.Interval = _startHidden ? 3000 : 1500;
            _refreshTimer.Tick += (s, e) => OnRefreshTick();
            _refreshTimer.Start();

            int excCount = _settings.CustomExceptions != null ? _settings.CustomExceptions.Count : 0;
            _consoleLog.AppendLine(string.Format("INIT :: modo={0} | perfil={1} | gamer={2} | audio={3} | exc={4}",
                _isAdmin ? "KERNEL" : "USER",
                _settings.GetNormalizedProfileName(),
                _settings.ProtectGames ? "ON" : "OFF",
                _settings.AudioShieldEnabled ? "ON" : "OFF",
                excCount), Theme.GreenPrimary);
            _consoleLog.AppendLine("ENGINE :: WinEventHook + NtQuerySysInfo(5/80) + D3DKMT VRAM", Theme.GreenMuted);
            _consoleLog.AppendLine("READY :: pressione [CTRL+ALT+R] ou clique acima para purgar", Theme.GreenSoft);

            RefreshRamStats();

            // Sync Startup toggle asynchronously with real OS registration (protected by generation counter)
            int initGen = Volatile.Read(ref _startupToggleGen);
            ThreadPool.QueueUserWorkItem((state) =>
            {
                try
                {
                    bool actual = StartupManager.IsRegisteredInSystem();
                    if (Volatile.Read(ref _isClosing) != 0 || Volatile.Read(ref _startupToggleGen) != initGen)
                        return;

                    if (actual != _settings.StartWithWindows && !IsDisposed && !Disposing && IsHandleCreated)
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed || Disposing || Volatile.Read(ref _startupToggleGen) != initGen)
                                return;
                            _settings.StartWithWindows = actual;
                            _rowStartup.SetCheckedSilent(actual);
                        }));
                    }
                }
                catch { }
            });
        }

        private void InstallForegroundHook()
        {
            try
            {
                _fgWinEventDelegate = new NativeMethods.WinEventDelegate(OnForegroundWindowChanged);
                _fgHookHandle = NativeMethods.SetWinEventHook(
                    NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero,
                    _fgWinEventDelegate,
                    0,
                    0,
                    NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            }
            catch { }
        }

        private void OnForegroundWindowChanged(IntPtr hHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (!_settings.ProtectGames || Volatile.Read(ref _isClosing) != 0 || Volatile.Read(ref _isCleaning) != 0)
                return;

            TriggerBackgroundGameDetection(true);
        }

        private void TriggerBackgroundGameDetection(bool queryGpu)
        {
            if (Interlocked.CompareExchange(ref _isDetecting, 1, 0) != 0)
                return;

            ulong totalRam = _lastSnapshot.TotalBytes;
            bool showDetected = _settings.ShowDetectedGames;

            ThreadPool.QueueUserWorkItem((state) =>
            {
                try
                {
                    if (Volatile.Read(ref _isClosing) != 0)
                        return;

                    List<DetectedGameInfo> newlyDetected = GameDetector.SampleAndDetect(totalRam, null, queryGpu);
                    int activeCount = GameDetector.ActiveStickyGameCount;

                    if (Volatile.Read(ref _isClosing) != 0 || IsDisposed || Disposing || !IsHandleCreated)
                        return;

                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed || Disposing) return;
                        UpdateShieldButtonLabel(activeCount);
                        if (newlyDetected != null && newlyDetected.Count > 0 && showDetected)
                        {
                            _consoleLog.AppendLine("GAMER_SHIELD :: detectado: " + FormatDetectedGames(newlyDetected), Theme.GreenPrimary);
                        }
                    }));
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _isDetecting, 0);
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

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RefreshRamStats();
        }

        private void InitializeWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(560, 788);
            MaximumSize = Size;
            MinimumSize = Size;
            MaximizeBox = false;
            BackColor = Theme.BgMain;
            ForeColor = Theme.GreenText;
            Text = "RamOPT";
            ShowInTaskbar = !_startHidden;
            DoubleBuffered = true;

            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null)
                    this.Icon = exeIcon;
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
                g.DrawRectangle(outer, 0, 0, Width - 1, Height - 1);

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
            _headerPanel = new DoubleBufferedPanel
            {
                Location = new Point(1, 1),
                Size = new Size(Width - 2, 56),
                BackColor = Theme.BgHeader
            };
            _headerPanel.Paint += (s, e) =>
            {
                using (Pen div = new Pen(Theme.BorderDim, 1f))
                    e.Graphics.DrawLine(div, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
            };

            MouseEventHandler dragHandler = (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    NativeMethods.ReleaseCapture();
                    NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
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

            Version ver = Assembly.GetExecutingAssembly().GetName().Version;
            string verStr = ver != null ? string.Format("v{0}.{1}", ver.Major, ver.Minor) : "v1.1";
            int pid = Process.GetCurrentProcess().Id;
            _lblSubtitle = new Label
            {
                Text = string.Format("// MEM_ENGINE {0} | PID:{1} | ZERO-KILL", verStr, pid),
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
                _termTip.SetToolTip(_lblBadge, "Modo Kernel Turbo (Administrador): Permite purgar a Standby List (P0..P7) e System File Cache do Windows NT.");
            }
            else
            {
                _lblBadge.Text = "[USER: ELEVATE]";
                _lblBadge.ForeColor = Theme.AmberWarn;
                _lblBadge.BackColor = Theme.AmberFill;
                _lblBadge.Click += (s, e) => RestartAsAdmin();
                _termTip.SetToolTip(_lblBadge, "Modo Usuario Padrao: Clique aqui para reiniciar como Administrador e ativar o Modo Kernel Turbo.");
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
                    HideToTray(true);
                else
                    ExitApplication();
            };

            _headerPanel.Controls.Add(_lblTitle);
            _headerPanel.Controls.Add(_lblSubtitle);
            _headerPanel.Controls.Add(_lblBadge);
            _headerPanel.Controls.Add(_btnMin);
            _headerPanel.Controls.Add(_btnClose);

            // --- TERMINAL RAM MONITOR ---
            _monitor = new TerminalRamMonitor
            {
                Location = new Point(18, 64),
                Size = new Size(524, 184)
            };
            _termTip.SetToolTip(_monitor, "Telemetria em tempo real da RAM fisica, Standby List real (P0..P7 via NtQuerySystemInformation) e osciloscopio.");

            // --- 4 STAT CELLS ---
            int cardY = 256;
            int cardW = 125;
            int cardH = 56;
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
            _termTip.SetToolTip(_cardAvail, "Memoria RAM disponivel (Livre + Standby reutilizavel).");

            _cardStandby = new TerminalStatCell
            {
                Title = "STANDBY",
                AccentColor = Theme.AmberWarn,
                Location = new Point(startX + (cardW + gap) * 2, cardY),
                Size = new Size(cardW, cardH)
            };
            _termTip.SetToolTip(_cardStandby, "Tamanho REAL da Standby List (P0..P7) lido direto do Kernel NT. Quando Free cai e Standby cresce, o gatilho estilo ISLC limpa sem travar jogos.");

            _cardProcs = new TerminalStatCell
            {
                Title = "PROCS",
                AccentColor = Theme.GreenMuted,
                Location = new Point(startX + (cardW + gap) * 3, cardY),
                Size = new Size(cardW, cardH)
            };
            _termTip.SetToolTip(_cardProcs, "Total de processos ativos via GetPerformanceInfo (pausado quando oculto na bandeja).");

            // --- MAIN ACTION BUTTON ---
            _btnClean = new TerminalActionButton
            {
                Text = ">> EXECUTAR LIMPEZA DE RAM  [CTRL+ALT+R]",
                Location = new Point(18, 320),
                Size = new Size(524, 40)
            };
            _btnClean.Click += (s, e) => DoClean("MANUAL");
            _termTip.SetToolTip(_btnClean, "Executa a limpeza conforme o perfil ativo (GAMER / BALANCED / DEEP), respeitando Modo Gamer, Audio Shield e Excecoes.");

            // --- CONSOLE OUTPUT LOG ---
            _consoleLog = new TerminalLogBox
            {
                Location = new Point(18, 368),
                Size = new Size(524, 74)
            };

            // --- 3-BUTTON COMMAND BAR (Excecoes + Perfil + Shield Viewer) ---
            int barY = 450;
            _btnExceptions = CreateCommandBarButton("", new Point(18, barY), new Size(258, 32));
            _btnExceptions.Click += (s, e) => OpenExceptionsManager();
            _termTip.SetToolTip(_btnExceptions, "Abre a whitelist de processos que nunca devem ter o Working Set limpo.");
            UpdateExceptionsButtonLabel();

            _btnProfile = CreateCommandBarButton("", new Point(284, barY), new Size(142, 32));
            _btnProfile.Click += (s, e) => CycleCleanProfile();
            _termTip.SetToolTip(_btnProfile, "Alterna o perfil de limpeza:\n• GAMER: apara apenas processos ociosos (>45s CPU 0%) + Standby sob pressao real (zero stutter).\n• BALANCED (padrao): modo GAMER durante jogos e limpeza completa fora de jogo.\n• DEEP: limpeza maxima + System File Cache (fora de jogos).");
            UpdateProfileButtonLabel();

            _btnShieldViewer = CreateCommandBarButton("[SHIELD: 0]", new Point(434, barY), new Size(108, 32));
            _btnShieldViewer.Click += (s, e) => OpenShieldedGamesViewer();
            _termTip.SetToolTip(_btnShieldViewer, "Mostra quais jogos o Modo Gamer detectou e blindou nesta sessao, permitindo dispensar falsos positivos com 1 clique.");

            // --- SETTINGS PANEL (9 crisp rows) ---
            _panelSettings = new DoubleBufferedPanel
            {
                Location = new Point(18, 490),
                Size = new Size(524, 286),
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
            int rowStep = 28;
            int y0 = 24;

            _rowProtectGames = new TerminalToggleRow
            {
                Title = "MODO GAMER: Blindar jogos (VRAM + PPID + FS)",
                HelpText = "Detector comportamental v1.1: detecta jogos via VRAM dedicada real (D3DKMT), arvore de launchers (Steam/Epic/Riot/Xbox), tela cheia/borderless (1440p/4K + UWP) e CPU+RAM. Sobrevive ao Alt+Tab e nunca toca anti-cheats com OpenProcess agressivo.",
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

            _rowAudioShield = new TerminalToggleRow
            {
                Title = "AUDIO SHIELD: Blindar apps tocando som/call",
                HelpText = "Consulta o Windows Core Audio na hora da limpeza para nao limpar processos emitindo audio ativo no momento (ex.: Discord em call, Spotify, YouTube), evitando estalos ou cortes de voz.",
                Checked = _settings.AudioShieldEnabled,
                Location = new Point(rowX, y0 + rowStep),
                Size = new Size(rowW, rowH)
            };
            _rowAudioShield.CheckedChanged += (s, e) =>
            {
                _settings.AudioShieldEnabled = _rowAudioShield.Checked;
                _settings.Save();
                _consoleLog.AppendLine("CFG :: audio_shield=" + (_settings.AudioShieldEnabled ? "ON" : "OFF"), Theme.GreenSoft);
            };
            _rowAudioShield.AttachHelpTip(_termTip, _rowAudioShield.HelpText);

            _rowShowDetected = new TerminalToggleRow
            {
                Title = "LOG GAMER: Exibir jogos detectados no console",
                HelpText = "Opcional: quando ativado, mostra no CONSOLE_OUT e nas notificacoes qual processo de jogo foi detectado e blindado automaticamente pelo Modo Gamer.",
                Checked = _settings.ShowDetectedGames,
                Location = new Point(rowX, y0 + rowStep * 2),
                Size = new Size(rowW, rowH)
            };
            _rowShowDetected.CheckedChanged += (s, e) =>
            {
                _settings.ShowDetectedGames = _rowShowDetected.Checked;
                _settings.Save();
                if (_settings.ShowDetectedGames)
                {
                    List<DetectedGameInfo> games = GameDetector.GetActiveStickyGames();
                    _consoleLog.AppendLine(games.Count > 0
                        ? string.Format("GAMER_SHIELD :: {0} ativo(s): {1}", games.Count, FormatDetectedGames(games))
                        : "GAMER_SHIELD :: exibicao ativada (nenhum jogo detectado agora)", Theme.GreenSoft);
                }
            };
            _rowShowDetected.AttachHelpTip(_termTip, _rowShowDetected.HelpText);

            _rowAutoClean = new TerminalToggleRow
            {
                Title = string.Format("AUTO-CLEAN: RAM >{0}% ou Standby sob pressao", _settings.AutoCleanThreshold),
                HelpText = string.Format("Gatilho inteligente estilo ISLC: limpa automaticamente se o uso ultrapassar {0}% OU se a RAM livre (Free+Zero) cair abaixo de {1} MB com Standby List acima de {2} MB (cooldown minimo de 2 minutos).",
                    _settings.AutoCleanThreshold, _settings.StandbyTriggerFreeMB, _settings.StandbyTriggerSizeMB),
                Checked = _settings.AutoCleanEnabled,
                Location = new Point(rowX, y0 + rowStep * 3),
                Size = new Size(rowW, rowH)
            };
            _rowAutoClean.CheckedChanged += (s, e) =>
            {
                _settings.AutoCleanEnabled = _rowAutoClean.Checked;
                _settings.Save();
                _consoleLog.AppendLine(string.Format("CFG :: auto_clean(>{0}%/ISLC)={1}",
                    _settings.AutoCleanThreshold, _settings.AutoCleanEnabled ? "ON" : "OFF"), Theme.GreenSoft);
            };
            _rowAutoClean.AttachHelpTip(_termTip, _rowAutoClean.HelpText);

            _rowTimerClean = new TerminalTimerToggleRow
            {
                Location = new Point(rowX, y0 + rowStep * 4),
                Size = new Size(rowW, rowH),
                IntervalUnit = _settings.GetNormalizedTimerUnit(),
                IntervalValue = _settings.TimerCleanValue,
                HelpText = "Executa a limpeza de RAM automaticamente no intervalo definido (clique em [MIN]/[SEG] para alternar; minimo seguro: 10 seg ou 1 min).\n\nRECOMENDADO: Mantenha o Modo Gamer e o Audio Shield ativados (ou adicione excecoes) para evitar travadas no sistema ou quedas de FPS."
            };
            _rowTimerClean.SetCheckedSilent(_settings.TimerCleanEnabled);
            _rowTimerClean.ConfigChanged += (s, e) =>
            {
                _settings.TimerCleanEnabled = _rowTimerClean.Checked;
                _settings.TimerCleanValue = _rowTimerClean.IntervalValue;
                _settings.TimerCleanUnit = _rowTimerClean.IntervalUnit;
                _settings.Save();
                Interlocked.Exchange(ref _lastTimerCleanTicks, DateTime.UtcNow.Ticks);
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
                HelpText = "Ao clicar em [X], o RamOPT continua rodando silenciosamente na bandeja perto do relogio (com self-trim automatico de RAM e modo baixo consumo).",
                Checked = _settings.MinimizeToTray,
                Location = new Point(rowX, y0 + rowStep * 5),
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
                HelpText = "Inicia o RamOPT automaticamente ao ligar o Windows ja oculto na bandeja (--minimized).\n\nSe ativado como Administrador, registra uma tarefa via COM nativo (Schedule.Service) com privilegios elevados, sem popup de UAC, sem bloqueio em bateria e sem limite de 72h.",
                Checked = _settings.StartWithWindows,
                Location = new Point(rowX, y0 + rowStep * 6),
                Size = new Size(rowW, rowH)
            };
            _rowStartup.CheckedChanged += (s, e) => OnStartupToggleChanged();
            _rowStartup.AttachHelpTip(_termTip, _rowStartup.HelpText);

            _rowHotkey = new TerminalToggleRow
            {
                Title = "HOTKEY GLOBAL: Atalho [Ctrl + Alt + R]",
                HelpText = "Executa a limpeza instantanea a qualquer momento via Ctrl + Alt + R (com MOD_NOREPEAT), inclusive dentro de jogos em tela cheia.",
                Checked = _settings.EnableGlobalHotkey,
                Location = new Point(rowX, y0 + rowStep * 7),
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
                Location = new Point(rowX, y0 + rowStep * 8),
                Size = new Size(rowW, rowH)
            };
            _rowNotify.CheckedChanged += (s, e) =>
            {
                _settings.ShowNotificationOnClean = _rowNotify.Checked;
                _settings.Save();
            };
            _rowNotify.AttachHelpTip(_termTip, _rowNotify.HelpText);

            _panelSettings.Controls.Add(_rowProtectGames);
            _panelSettings.Controls.Add(_rowAudioShield);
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
            Controls.Add(_cardStandby);
            Controls.Add(_cardProcs);
            Controls.Add(_btnClean);
            Controls.Add(_consoleLog);
            Controls.Add(_btnExceptions);
            Controls.Add(_btnProfile);
            Controls.Add(_btnShieldViewer);
            Controls.Add(_panelSettings);
        }

        private void OnStartupToggleChanged()
        {
            bool wantEnable = _rowStartup.Checked;
            int myGen = Interlocked.Increment(ref _startupToggleGen);
            _rowStartup.Enabled = false;

            ThreadPool.QueueUserWorkItem((state) =>
            {
                string modeUsed;
                bool ok = StartupManager.SetEnabled(wantEnable, out modeUsed);

                if (Volatile.Read(ref _isClosing) != 0 || IsDisposed || Disposing || !IsHandleCreated)
                    return;

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed || Disposing) return;
                        _rowStartup.Enabled = true;

                        if (Volatile.Read(ref _startupToggleGen) != myGen)
                            return;

                        if (!ok)
                        {
                            _rowStartup.SetCheckedSilent(!wantEnable);
                            string errMsg = modeUsed == "ADMIN_REQUIRED"
                                ? "ERR :: tarefa elevada exige executar como Admin para remover"
                                : "ERR :: falha ao atualizar inicializacao com o Windows";
                            _consoleLog.AppendLine(errMsg, Theme.RedCrit);
                            return;
                        }

                        _settings.StartWithWindows = wantEnable;
                        _settings.Save();
                        _consoleLog.AppendLine(string.Format("CFG :: start_with_windows={0} [{1}]",
                            wantEnable ? "ON" : "OFF", modeUsed), Theme.GreenSoft);
                    }));
                }
                catch { }
            });
        }

        private Button CreateCommandBarButton(string text, Point loc, Size sz)
        {
            Button btn = new Button
            {
                Text = text,
                Location = loc,
                Size = sz,
                BackColor = Theme.BgPanel,
                ForeColor = Theme.GreenSoft,
                FlatStyle = FlatStyle.Flat,
                Font = Theme.FontRowBold,
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleCenter
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Theme.BorderMid;
            btn.FlatAppearance.MouseOverBackColor = Theme.BgHover;
            btn.MouseEnter += (s, e) =>
            {
                btn.ForeColor = Theme.GreenPrimary;
                btn.FlatAppearance.BorderColor = Theme.GreenPrimary;
            };
            btn.MouseLeave += (s, e) =>
            {
                btn.ForeColor = Theme.GreenSoft;
                btn.FlatAppearance.BorderColor = Theme.BorderMid;
            };
            return btn;
        }

        private void CycleCleanProfile()
        {
            CleanProfile cur = _settings.GetCleanProfile();
            if (cur == CleanProfile.Gamer) _settings.CleanProfileName = "BALANCED";
            else if (cur == CleanProfile.Balanced) _settings.CleanProfileName = "DEEP";
            else _settings.CleanProfileName = "GAMER";

            _settings.Save();
            UpdateProfileButtonLabel();
            _consoleLog.AppendLine("CFG :: perfil=" + _settings.GetNormalizedProfileName(), Theme.GreenPrimary);
        }

        private void UpdateProfileButtonLabel()
        {
            string p = _settings.GetNormalizedProfileName();
            _btnProfile.Text = "[PERFIL: " + p + "]";
        }

        private void UpdateShieldButtonLabel(int count)
        {
            _btnShieldViewer.Text = string.Format("[SHIELD: {0}]", count);
            _btnShieldViewer.ForeColor = count > 0 ? Theme.GreenPrimary : Theme.GreenSoft;
        }

        private string GetSettingsHeaderTag()
        {
            if (_settings != null && _settings.TimerCleanEnabled)
            {
                int totalSec = _settings.GetTimerIntervalSeconds();
                long lastTicks = Interlocked.Read(ref _lastTimerCleanTicks);
                double elapsed = (DateTime.UtcNow - new DateTime(lastTicks, DateTimeKind.Utc)).TotalSeconds;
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
                parts.Add(string.Format("{0} ({1})", games[i].Name, games[i].Reason));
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
            _btnExceptions.Text = string.Format("[+] EXCECOES ({0} PROTEGIDO{1})...",
                count, count == 1 ? "" : "S");
        }

        private void OpenExceptionsManager()
        {
            using (ExceptionsForm form = new ExceptionsForm(_settings, this.Icon))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    UpdateExceptionsButtonLabel();
                    int count = _settings.CustomExceptions != null ? _settings.CustomExceptions.Count : 0;
                    _consoleLog.AppendLine(string.Format("WHITELIST :: atualizada ({0} processo(s) blindado(s))", count), Theme.GreenPrimary);
                }
            }
        }

        private void OpenShieldedGamesViewer()
        {
            using (ShieldedGamesForm form = new ShieldedGamesForm(_settings, this.Icon))
            {
                form.ShowDialog(this);
                UpdateShieldButtonLabel(GameDetector.ActiveStickyGameCount);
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

            _trayProfileItem = new ToolStripMenuItem("[*]  PERFIL: BALANCED")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayProfileItem.Click += (s, e) => CycleCleanProfile();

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

            _trayAudioItem = new ToolStripMenuItem("[ON ] AUDIO SHIELD (Som/Calls)")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayAudioItem.Click += (s, e) =>
            {
                _settings.AudioShieldEnabled = !_settings.AudioShieldEnabled;
                _settings.Save();
                _rowAudioShield.SetCheckedSilent(_settings.AudioShieldEnabled);
                _consoleLog.AppendLine("TRAY :: audio_shield=" + (_settings.AudioShieldEnabled ? "ON" : "OFF"), Theme.GreenSoft);
            };

            _trayAutoItem = new ToolStripMenuItem("[ON ] AUTO-CLEAN (>80% / ISLC)")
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
                Interlocked.Exchange(ref _lastTimerCleanTicks, DateTime.UtcNow.Ticks);
                _rowTimerClean.SetCheckedSilent(_settings.TimerCleanEnabled);
                _panelSettings.Invalidate();
                _consoleLog.AppendLine(string.Format("TRAY :: timer_auto={0} ({1} {2})",
                    _settings.TimerCleanEnabled ? "ON" : "OFF",
                    _settings.TimerCleanValue,
                    _settings.GetNormalizedTimerUnit()), Theme.GreenSoft);
            };

            _trayShieldItem = new ToolStripMenuItem("[*]  JOGOS BLINDADOS (0)...")
            {
                Padding = new Padding(8, 4, 12, 4)
            };
            _trayShieldItem.Click += (s, e) =>
            {
                RestoreFromTray();
                OpenShieldedGamesViewer();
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
                    HideToTray(false);
                else
                    RestoreFromTray();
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
            _trayMenu.Items.Add(_trayProfileItem);
            _trayMenu.Items.Add(_trayGamerItem);
            _trayMenu.Items.Add(_trayAudioItem);
            _trayMenu.Items.Add(_trayAutoItem);
            _trayMenu.Items.Add(_trayTimerItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayShieldItem);
            _trayMenu.Items.Add(_trayExceptionsItem);
            _trayMenu.Items.Add(_trayOpenItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_trayExitItem);

            _trayIcon = new NotifyIcon
            {
                Text = "RamOPT",
                Visible = true
            };
            if (this.Icon != null)
                _trayIcon.Icon = this.Icon;

            _trayIcon.MouseUp += OnTrayMouseUp;
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
        }

        private void OnTrayMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                ShowTrayMenuSafely();
            else if (e.Button == MouseButtons.Left && _trayMenu != null && _trayMenu.Visible)
                _trayMenu.Close();
        }

        private void ShowTrayMenuSafely()
        {
            if (_trayMenu == null)
                return;

            bool cleaning = Volatile.Read(ref _isCleaning) != 0;
            _trayHeaderItem.Text = string.Format("// RAM:{0}% | STDBY:{1:0.0}G | {2}",
                _lastSnapshot.LoadPercent,
                _lastSnapshot.StandbyTotalGB,
                _isAdmin ? "ROOT" : "USER");

            _trayCleanItem.Enabled = !cleaning;
            _trayCleanItem.Text = cleaning
                ? "[...] LIMPANDO MEMORIA..."
                : ">> LIMPAR RAM AGORA   [Ctrl+Alt+R]";

            _trayProfileItem.Text = "[*]  PERFIL: " + _settings.GetNormalizedProfileName();
            _trayGamerItem.Text = (_settings.ProtectGames ? "[ON ] " : "[OFF] ") + "MODO GAMER (Blindar Jogos)";
            _trayAudioItem.Text = (_settings.AudioShieldEnabled ? "[ON ] " : "[OFF] ") + "AUDIO SHIELD (Som/Calls)";
            _trayAutoItem.Text = string.Format("{0} AUTO-CLEAN (>{1}% / ISLC)",
                _settings.AutoCleanEnabled ? "[ON ] " : "[OFF] ",
                _settings.AutoCleanThreshold);
            _trayTimerItem.Text = string.Format("{0} TIMER AUTO ({1} {2})",
                _settings.TimerCleanEnabled ? "[ON ] " : "[OFF] ",
                _settings.TimerCleanValue,
                _settings.GetNormalizedTimerUnit());
            _trayShieldItem.Text = string.Format("[*]  JOGOS BLINDADOS ({0})...", GameDetector.ActiveStickyGameCount);

            bool isShown = this.Visible && this.WindowState != FormWindowState.Minimized;
            _trayOpenItem.Text = isShown ? "_    MINIMIZAR PARA BANDEJA" : ">    ABRIR TERMINAL";

            IntPtr h = this.Handle;
            NativeMethods.SetForegroundWindow(h);

            Point cursor = Cursor.Position;
            Rectangle workArea = Screen.FromPoint(cursor).WorkingArea;
            Size menuSize = _trayMenu.GetPreferredSize(Size.Empty);

            int x = cursor.X;
            int y = cursor.Y - menuSize.Height;

            if (x + menuSize.Width > workArea.Right) x = workArea.Right - menuSize.Width - 4;
            if (x < workArea.Left) x = workArea.Left + 4;
            if (y < workArea.Top) y = cursor.Y;
            if (y + menuSize.Height > workArea.Bottom) y = workArea.Bottom - menuSize.Height - 4;

            _trayMenu.Show(new Point(x, y));
        }

        private void HideToTray(bool notify)
        {
            Hide();
            ShowInTaskbar = false;
            if (_refreshTimer != null) _refreshTimer.Interval = 3000; // Ultra-low-power tray polling!
            MemoryEngine.SelfTrimWorkingSet();

            if (notify && _settings.ShowNotificationOnClean && _trayIcon != null)
            {
                _trayIcon.ShowBalloonTip(1500, "RamOPT", "Ativo na bandeja [Ctrl+Alt+R para limpar].", ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            if (_refreshTimer != null) _refreshTimer.Interval = 1500;
            Show();
            ShowInTaskbar = true;
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            NativeMethods.SetForegroundWindow(Handle);
            RefreshRamStats();
        }

        private void ExitApplication()
        {
            _allowRealExit = true;
            if (_trayMenu != null && _trayMenu.Visible)
                _trayMenu.Close();
            if (_trayIcon != null)
                _trayIcon.Visible = false;
            Close();
            Application.Exit();
        }

        private void UpdateTrayIcon(int percent)
        {
            if (_trayMenu != null && _trayMenu.Visible)
                return;

            // Keep hover tooltip text fresh even if integer percent didn't change
            string tipText = string.Format("RamOPT | RAM:{0}% ({1:0.0}/{2:0.0}GB) Stdby:{3:0.0}GB",
                percent, _lastSnapshot.UsedGB, _lastSnapshot.TotalGB, _lastSnapshot.StandbyTotalGB);
            if (tipText.Length > 63) tipText = tipText.Substring(0, 63);
            if (_trayIcon != null && _trayIcon.Text != tipText)
                _trayIcon.Text = tipText;

            if (percent == _lastTrayPercent && _currentTrayIcon != null)
                return;

            try
            {
                // DPI-aware SmallIconSize (16px @ 100%, 24px @ 150%, 32px @ 200%) + Pixel font = never clips!
                int sz = Math.Max(16, Math.Min(32, SystemInformation.SmallIconSize.Width));
                using (Bitmap bmp = new Bitmap(sz, sz))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.None;
                        g.TextRenderingHint = sz <= 16 ? TextRenderingHint.SingleBitPerPixelGridFit : TextRenderingHint.AntiAliasGridFit;
                        g.Clear(Theme.BgConsole);

                        Color borderCol = Theme.GetLoadColor(percent);

                        using (Pen pen = new Pen(borderCol, sz >= 24 ? 2f : 1f))
                            g.DrawRectangle(pen, 0, 0, sz - 1, sz - 1);

                        float pxFont = sz * 0.62f;
                        using (Font font = new Font("Consolas", pxFont, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (Brush brush = new SolidBrush(borderCol))
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        {
                            string txt = percent > 99 ? "99" : percent.ToString("00");
                            g.DrawString(txt, font, brush, new RectangleF(-1, 0, sz + 2, sz + 1), sf);
                        }
                    }

                    IntPtr rawHIcon = bmp.GetHicon();
                    Icon clonedIcon;
                    try
                    {
                        using (Icon temp = Icon.FromHandle(rawHIcon))
                            clonedIcon = (Icon)temp.Clone();
                    }
                    finally
                    {
                        NativeMethods.DestroyIcon(rawHIcon);
                    }

                    Icon oldIcon = _currentTrayIcon;
                    _currentTrayIcon = clonedIcon;
                    _lastTrayPercent = percent;

                    if (_trayIcon != null)
                        _trayIcon.Icon = clonedIcon;

                    if (oldIcon != null)
                        oldIcon.Dispose();
                }
            }
            catch { }
        }

        #endregion

        private void OnRefreshTick()
        {
            _tickCounter++;

            bool visible = this.Visible && this.WindowState != FormWindowState.Minimized;
            if (visible)
            {
                _cursorBlink = !_cursorBlink;
                _lblTitle.Text = _cursorBlink ? "C:\\SYS> RAMOPT.EXE_" : "C:\\SYS> RAMOPT.EXE ";

                if (_settings.TimerCleanEnabled)
                    _panelSettings.Invalidate(new Rectangle(_panelSettings.Width - 140, 0, 140, 22));
            }

            RefreshRamStats();

            // Event-driven WinEventHook handles instant game focus switches at 0% CPU!
            // Passive background sweep runs gently every ~12s (every 4th tray tick or 8th visible tick)
            // to update idle CPU tracking and catch windowed games without burning CPU!
            int sweepMod = visible ? 8 : 4;
            if (_settings.ProtectGames && (_tickCounter % sweepMod == 0) && Volatile.Read(ref _isCleaning) == 0)
            {
                TriggerBackgroundGameDetection(true);
            }
        }

        private void RefreshRamStats()
        {
            bool visible = this.Visible && this.WindowState != FormWindowState.Minimized;

            // Skip GetPerformanceInfo when hidden in tray -> zero unnecessary syscalls!
            RamSnapshot snap = MemoryEngine.GetSnapshot(visible);
            _lastSnapshot = snap;

            if (visible)
            {
                _monitor.UpdateValues(snap.LoadPercent, snap.UsedGB, snap.AvailGB, snap.TotalGB, snap.StandbyTotalGB);

                _cardUsed.SetData(string.Format("{0:0.0} GB", snap.UsedGB), string.Format("{0}% aloc.", snap.LoadPercent));
                _cardAvail.SetData(string.Format("{0:0.0} GB", snap.AvailGB), string.Format("{0:0}MB zero", snap.FreeAndZeroMB));
                _cardStandby.SetData(string.Format("{0:0.0} GB", snap.StandbyTotalGB), string.Format("mod:{0:0}MB", snap.ModifiedMB));
                _cardProcs.SetData(snap.ProcessCount.ToString(), "ativos");
                UpdateShieldButtonLabel(GameDetector.ActiveStickyGameCount);
            }

            UpdateTrayIcon((int)snap.LoadPercent);

            if (Volatile.Read(ref _isCleaning) == 0)
            {
                // 1. Timed periodic auto-clean
                if (_settings.TimerCleanEnabled)
                {
                    int intervalSec = _settings.GetTimerIntervalSeconds();
                    long lastTimerTicks = Interlocked.Read(ref _lastTimerCleanTicks);
                    if ((DateTime.UtcNow - new DateTime(lastTimerTicks, DateTimeKind.Utc)).TotalSeconds >= intervalSec)
                    {
                        Interlocked.Exchange(ref _lastTimerCleanTicks, DateTime.UtcNow.Ticks);
                        DoClean("TIMER");
                        return;
                    }
                }

                // 2. Smart Auto-Clean: % Threshold OR ISLC-Style Dual Standby Pressure Trigger!
                if (_settings.AutoCleanEnabled)
                {
                    bool hitPercent = snap.LoadPercent >= _settings.AutoCleanThreshold;
                    bool hitIslcPressure = snap.FreeAndZeroMB < _settings.StandbyTriggerFreeMB &&
                                           snap.StandbyTotalMB >= _settings.StandbyTriggerSizeMB;

                    if (hitPercent || hitIslcPressure)
                    {
                        long lastClean = Interlocked.Read(ref _lastCleanTicks);
                        double minsSinceLast = lastClean == 0
                            ? 999.0
                            : (DateTime.UtcNow - new DateTime(lastClean, DateTimeKind.Utc)).TotalMinutes;

                        if (minsSinceLast >= 2.0)
                        {
                            DoClean(hitPercent ? "THRESHOLD" : "ISLC_STANDBY");
                        }
                    }
                }
            }
        }

        public void DoClean(string triggerMode)
        {
            if (Interlocked.CompareExchange(ref _isCleaning, 1, 0) != 0)
                return;

            _btnClean.IsBusy = true;
            _btnClean.Enabled = false;

            bool protectGames = _settings.ProtectGames;
            bool audioShield = _settings.AudioShieldEnabled;
            bool showDetected = _settings.ShowDetectedGames;
            CleanProfile profile = _settings.GetCleanProfile();
            int freeMb = _settings.StandbyTriggerFreeMB;
            int standbyMb = _settings.StandbyTriggerSizeMB;
            ExceptionMatcher matcherSnapshot = _settings.CreateMatcher();

            if (triggerMode == "TIMER")
                _consoleLog.AppendLine(string.Format("TIMER_PURGE :: ciclo {0} {1} atingido [{2}]...", _settings.TimerCleanValue, _settings.GetNormalizedTimerUnit(), _settings.GetNormalizedProfileName()), Theme.AmberWarn);
            else if (triggerMode == "ISLC_STANDBY")
                _consoleLog.AppendLine("ISLC_PURGE :: Free baixo + Standby alta detectados, purgando...", Theme.AmberWarn);
            else if (triggerMode == "THRESHOLD")
                _consoleLog.AppendLine(string.Format("AUTO_PURGE :: RAM >={0}%, executando limpeza [{1}]...", _settings.AutoCleanThreshold, _settings.GetNormalizedProfileName()), Theme.AmberWarn);
            else
                _consoleLog.AppendLine("EXEC :: iniciando limpeza [" + _settings.GetNormalizedProfileName() + "]...", Theme.AmberWarn);

            ThreadPool.QueueUserWorkItem((state) =>
            {
                CleanResult res = null;
                try
                {
                    res = MemoryEngine.PerformClean(protectGames, matcherSnapshot, profile, audioShield, freeMb, standbyMb);
                    long nowTicks = DateTime.UtcNow.Ticks;
                    Interlocked.Exchange(ref _lastCleanTicks, nowTicks);
                    Interlocked.Exchange(ref _lastTimerCleanTicks, nowTicks);
                }
                catch { }

                if (Volatile.Read(ref _isClosing) != 0 || IsDisposed || Disposing || !IsHandleCreated)
                {
                    Interlocked.Exchange(ref _isCleaning, 0);
                    return;
                }

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (IsDisposed || Disposing) return;
                            _btnClean.IsBusy = false;
                            _btnClean.Enabled = true;

                            if (res == null) return;

                            _lastTrayPercent = -1;
                            RefreshRamStats();

                            _consoleLog.AppendLine(
                                string.Format("PURGE_OK :: -{0:0.00} GB ({1:0} MB) | {2}%->{3}% | {4}ms [{5}]",
                                    res.FreedGB, res.FreedMB, res.Before.LoadPercent, res.After.LoadPercent, res.ElapsedMs, res.StandbyAction),
                                Theme.GreenPrimary);

                            string extra = "";
                            if (res.AudioProtectedCount > 0) extra += string.Format(" | audio:{0}", res.AudioProtectedCount);
                            if (res.UsedIdleOnlyTrim && res.IdleSkippedCount > 0) extra += string.Format(" | ativos:{0}", res.IdleSkippedCount);

                            if (showDetected && !string.IsNullOrEmpty(res.ProtectedProcessNames))
                            {
                                _consoleLog.AppendLine(
                                    string.Format("SHIELD :: {0} limpos{1} | blindados: {2}", res.ProcessesCleaned, extra, res.ProtectedProcessNames),
                                    Theme.GreenSoft);
                            }
                            else if (res.ProtectedGamesCount > 0)
                            {
                                _consoleLog.AppendLine(
                                    string.Format("PROCS :: {0} limpos | jogos:{1}{2}", res.ProcessesCleaned, res.ProtectedGamesCount, extra),
                                    Theme.GreenSoft);
                            }
                            else
                            {
                                _consoleLog.AppendLine(
                                    string.Format("PROCS :: {0}/{1} otimizados{2} | kernel={3}",
                                        res.ProcessesCleaned, res.TotalProcesses, extra, res.KernelCleaned ? "OK" : "STD"),
                                    Theme.GreenSoft);
                            }

                            if (_settings.ShowNotificationOnClean && _trayIcon != null)
                            {
                                string title = triggerMode == "TIMER"
                                    ? "RamOPT: Limpeza Programada"
                                    : (triggerMode == "ISLC_STANDBY" ? "RamOPT: Standby Purgada" :
                                      (triggerMode == "THRESHOLD" ? "RamOPT: Auto-Clean" : "RamOPT: RAM Liberada"));
                                string msg = string.Format("-{0:0.00} GB ({1:0} MB) | {2}% -> {3}% ({4}ms)",
                                    res.FreedGB, res.FreedMB, res.Before.LoadPercent, res.After.LoadPercent, res.ElapsedMs);
                                if (showDetected && !string.IsNullOrEmpty(res.ProtectedProcessNames))
                                    msg += string.Format("\nBlindado: {0}", res.ProtectedProcessNames);
                                _trayIcon.ShowBalloonTip(2500, title, msg, ToolTipIcon.Info);
                            }
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _isCleaning, 0);
                        }
                    }));
                }
                catch
                {
                    Interlocked.Exchange(ref _isCleaning, 0);
                }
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
            if (_settings != null && _settings.EnableGlobalHotkey && IsHandleCreated)
            {
                if (_hotkeyRegistered)
                    UnregisterGlobalHotkey();

                bool ok = NativeMethods.RegisterHotKey(Handle, HOTKEY_ID,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, 0x52);
                _hotkeyRegistered = ok;
                if (!ok && _consoleLog != null)
                {
                    _consoleLog.AppendLine("WARN :: atalho [Ctrl+Alt+R] ja esta em uso por outro app", Theme.AmberWarn);
                }
            }
        }

        private void UnregisterGlobalHotkey()
        {
            if (IsHandleCreated)
            {
                NativeMethods.UnregisterHotKey(Handle, HOTKEY_ID);
            }
            _hotkeyRegistered = false;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_isInitialized && _settings != null && _settings.EnableGlobalHotkey)
            {
                RegisterGlobalHotkey();
            }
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

            Interlocked.Exchange(ref _isClosing, 1);

            if (_fgHookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_fgHookHandle);
                _fgHookHandle = IntPtr.Zero;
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

            if (_termTip != null)
            {
                _termTip.Dispose();
                _termTip = null;
            }

            GameDetector.Cleanup();
            MemoryEngine.Cleanup();

            base.OnFormClosing(e);
        }
    }
}
