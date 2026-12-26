using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RamOPT
{
    /// <summary>
    /// Discreet modal for inspecting currently shielded games detected by Gamer Mode,
    /// with one-click actions to ignore a false positive for this session or permanently.
    /// </summary>
    public class ShieldedGamesForm : Form
    {
        private AppSettings _settings;
        private Panel _headerPanel;
        private ListView _listView;
        private Label _lblStatus;
        private Button _btnRefresh;
        private Button _btnIgnoreSession;
        private Button _btnPermanentNonGame;
        private Button _btnCloseBottom;
        private Button _btnCloseX;
        private ToolTip _termTip;

        public ShieldedGamesForm(AppSettings settings, Icon parentIcon)
        {
            _settings = settings;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(620, 420);
            MaximumSize = Size;
            MaximizeBox = false;
            BackColor = Theme.BgMain;
            ForeColor = Theme.GreenText;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            if (parentIcon != null) this.Icon = parentIcon;

            try
            {
                int darkMode = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                int noRound = NativeMethods.DWMWCP_DONOTROUND;
                NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(int));
            }
            catch { }

            InitializeComponents();
            RefreshList();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen border = new Pen(Theme.BorderMid, 1f))
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        private void InitializeComponents()
        {
            _termTip = TerminalTooltip.Create();

            _headerPanel = new Panel
            {
                Location = new Point(1, 1),
                Size = new Size(Width - 2, 54),
                BackColor = Theme.BgHeader
            };
            _headerPanel.Paint += (s, e) =>
            {
                using (Pen p = new Pen(Theme.BorderDim, 1f))
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
            };
            MouseEventHandler drag = (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    NativeMethods.ReleaseCapture();
                    NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
                }
            };
            _headerPanel.MouseDown += drag;

            Label lblTitle = new Label
            {
                Text = "C:\\SYS\\GAMER_SHIELD> JOGOS_BLINDADOS",
                Font = Theme.FontTitle,
                ForeColor = Theme.GreenPrimary,
                Location = new Point(14, 8),
                AutoSize = true
            };
            lblTitle.MouseDown += drag;

            Label lblSub = new Label
            {
                Text = "// Processos auto-detectados e blindados pelo Modo Gamer nesta sessao.",
                Font = Theme.FontSub,
                ForeColor = Theme.GreenMuted,
                Location = new Point(15, 31),
                AutoSize = true
            };
            lblSub.MouseDown += drag;

            _btnCloseX = CreateBtn("[X]", new Point(Width - 46, 12), new Size(34, 28), false);
            _btnCloseX.Click += (s, e) => Close();

            _headerPanel.Controls.Add(lblTitle);
            _headerPanel.Controls.Add(lblSub);
            _headerPanel.Controls.Add(_btnCloseX);

            _lblStatus = new Label
            {
                Location = new Point(18, 66),
                Size = new Size(Width - 36, 20),
                Font = Theme.FontSub,
                ForeColor = Theme.GreenSoft,
                Text = "> Carregando..."
            };

            _listView = new ListView
            {
                Location = new Point(18, 90),
                Size = new Size(Width - 36, 260),
                BackColor = Theme.BgConsole,
                ForeColor = Theme.GreenText,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                OwnerDraw = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.FontConsole
            };
            _listView.Columns.Add("PROCESSO", 190);
            _listView.Columns.Add("PID", 70);
            _listView.Columns.Add("SINAL_DETECCAO", 200);
            _listView.Columns.Add("DETECTADO", 122);

            _listView.HandleCreated += (s, e) =>
            {
                try { NativeMethods.SetWindowTheme(_listView.Handle, "DarkMode_Explorer", null); } catch { }
            };
            _listView.DrawColumnHeader += (s, e) =>
            {
                using (SolidBrush bg = new SolidBrush(Theme.BgHeader))
                    e.Graphics.FillRectangle(bg, e.Bounds);
                using (Pen border = new Pen(Theme.BorderDim, 1f))
                {
                    e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                    e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 2, e.Bounds.Right - 1, e.Bounds.Bottom - 3);
                }
                Rectangle tr = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 10, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, Theme.FontSection, tr, Theme.GreenPrimary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            _listView.DrawItem += (s, e) => { e.DrawDefault = true; };
            _listView.DrawSubItem += (s, e) => { e.DrawDefault = true; };

            int btnY = 364;
            _btnIgnoreSession = CreateBtn("[X] IGNORAR SESSAO", new Point(18, btnY), new Size(158, 36), false);
            _btnIgnoreSession.Click += (s, e) => IgnoreSelected(false);
            _termTip.SetToolTip(_btnIgnoreSession, "Remove este processo do Modo Gamer apenas ate ele ser fechado (se for falso positivo).");

            _btnPermanentNonGame = CreateBtn("[+] NAO E JOGO (FIXO)", new Point(184, btnY), new Size(172, 36), false);
            _btnPermanentNonGame.Click += (s, e) => IgnoreSelected(true);
            _termTip.SetToolTip(_btnPermanentNonGame, "Adiciona este executavel permanentemente na lista de Nao-Jogos (salvo no settings.ini).");

            _btnRefresh = CreateBtn("[ATUALIZAR]", new Point(Width - 224, btnY), new Size(105, 36), false);
            _btnRefresh.Click += (s, e) => RefreshList();

            _btnCloseBottom = CreateBtn("[FECHAR]", new Point(Width - 110, btnY), new Size(92, 36), true);
            _btnCloseBottom.Click += (s, e) => Close();
            CancelButton = _btnCloseBottom;

            Controls.Add(_headerPanel);
            Controls.Add(_lblStatus);
            Controls.Add(_listView);
            Controls.Add(_btnIgnoreSession);
            Controls.Add(_btnPermanentNonGame);
            Controls.Add(_btnRefresh);
            Controls.Add(_btnCloseBottom);
        }

        private Button CreateBtn(string text, Point loc, Size sz, bool primary)
        {
            Button b = new Button
            {
                Text = text,
                Location = loc,
                Size = sz,
                BackColor = primary ? Theme.BgAccentFill : Theme.BgPanel,
                ForeColor = primary ? Theme.GreenPrimary : Theme.GreenText,
                FlatStyle = FlatStyle.Flat,
                Font = Theme.FontRowBold,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = primary ? Theme.BorderBright : Theme.BorderDim;
            b.FlatAppearance.MouseOverBackColor = primary ? Theme.GreenPrimary : Theme.BgHover;
            if (primary)
            {
                b.MouseEnter += (s, e) => b.ForeColor = Theme.BgConsole;
                b.MouseLeave += (s, e) => b.ForeColor = Theme.GreenPrimary;
            }
            return b;
        }

        private void RefreshList()
        {
            List<DetectedGameInfo> games = GameDetector.GetActiveStickyGames();
            _listView.BeginUpdate();
            _listView.Items.Clear();

            for (int i = 0; i < games.Count; i++)
            {
                DetectedGameInfo g = games[i];
                ListViewItem lvi = new ListViewItem(g.Name + ".exe");
                lvi.Tag = g;
                lvi.ForeColor = Theme.GreenPrimary;
                lvi.SubItems.Add(g.Pid.ToString());
                lvi.SubItems.Add(g.Reason);
                lvi.SubItems.Add(g.DetectedAt.ToString("HH:mm:ss"));
                _listView.Items.Add(lvi);
            }

            _listView.EndUpdate();
            _lblStatus.Text = games.Count == 0
                ? "> Nenhum jogo ativo detectado no momento (Modo Gamer em standby)."
                : string.Format("> {0} processo(s) blindado(s) ativamente pelo Modo Gamer.", games.Count);
        }

        private void IgnoreSelected(bool permanent)
        {
            if (_listView.SelectedItems.Count == 0)
                return;

            DetectedGameInfo g = _listView.SelectedItems[0].Tag as DetectedGameInfo;
            if (g == null) return;

            if (permanent)
            {
                GameDetector.AddPermanentNonGame(g.Pid, g.Name);
                if (_settings.CustomNonGames == null)
                    _settings.CustomNonGames = new List<string>();
                if (!_settings.CustomNonGames.Exists(x => x.Equals(g.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.CustomNonGames.Add(g.Name);
                    _settings.Save();
                }
            }
            else
            {
                GameDetector.IgnorePidForSession(g.Pid);
            }

            RefreshList();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_termTip != null)
            {
                _termTip.Dispose();
                _termTip = null;
            }
            base.OnFormClosing(e);
        }
    }
}
