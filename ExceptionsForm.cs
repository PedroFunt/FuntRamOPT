using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace RamOPT
{
    public class ExceptionsForm : Form
    {
        private AppSettings _settings;
        private List<AppItem> _allItems = new List<AppItem>();
        private ToolTip _termTip;

        private Panel _headerPanel;
        private Label _lblTitle;
        private Label _lblSubtitle;
        private Button _btnClose;
        private Panel _panelInfo;
        private Label _lblInfo;

        private TextBox _txtSearch;
        private ListView _listView;

        private Button _btnAddExe;
        private Button _btnResetDefault;
        private Button _btnSave;
        private Button _btnCancel;

        private class AppItem
        {
            public string Name { get; set; }
            public string Path { get; set; }
            public bool IsRunning { get; set; }
            public bool IsChecked { get; set; }
        }

        public ExceptionsForm(AppSettings settings)
        {
            _settings = settings;

            InitializeWindow();
            InitializeComponents();
            LoadApplications();
        }

        private void InitializeWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(700, 580);
            BackColor = Theme.BgMain;
            ForeColor = Theme.GreenText;
            ShowInTaskbar = false;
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
            using (Pen border = new Pen(Theme.BorderMid, 1f))
            {
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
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
                using (Pen p = new Pen(Theme.BorderDim, 1f))
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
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
                Text = "C:\\SYS\\WHITELIST> EXCECOES_DE_PROCESSOS",
                Font = Theme.FontTitle,
                ForeColor = Theme.GreenPrimary,
                Location = new Point(14, 9),
                AutoSize = true
            };
            _lblTitle.MouseDown += dragHandler;

            _lblSubtitle = new Label
            {
                Text = "// Processos marcados com [X] nunca terao seu Working Set limpo.",
                Font = Theme.FontSub,
                ForeColor = Theme.GreenMuted,
                Location = new Point(15, 32),
                AutoSize = true
            };
            _lblSubtitle.MouseDown += dragHandler;

            _btnClose = CreateHeaderButton("[X]", new Point(Width - 46, 13), new Size(34, 28));
            _btnClose.MouseEnter += (s, e) =>
            {
                _btnClose.ForeColor = Theme.RedCrit;
                _btnClose.FlatAppearance.BorderColor = Theme.RedCrit;
            };
            _btnClose.MouseLeave += (s, e) =>
            {
                _btnClose.ForeColor = Theme.GreenMuted;
                _btnClose.FlatAppearance.BorderColor = Theme.BorderDim;
            };
            _btnClose.Click += (s, e) => Close();

            _headerPanel.Controls.Add(_lblTitle);
            _headerPanel.Controls.Add(_lblSubtitle);
            _headerPanel.Controls.Add(_btnClose);

            // --- INFO BANNER ---
            _panelInfo = new Panel
            {
                Location = new Point(18, 68),
                Size = new Size(Width - 36, 34),
                BackColor = Theme.BgConsole
            };
            _panelInfo.Paint += (s, e) =>
            {
                using (Pen border = new Pen(Theme.BorderDim, 1f))
                    e.Graphics.DrawRectangle(border, 0, 0, _panelInfo.Width - 1, _panelInfo.Height - 1);
                using (SolidBrush bar = new SolidBrush(Theme.GreenPrimary))
                    e.Graphics.FillRectangle(bar, 0, 0, 3, _panelInfo.Height);
            };

            _lblInfo = new Label
            {
                Text = "> INFO: Modo Gamer blinda jogos abertos automaticamente mesmo fora desta lista.",
                Font = Theme.FontSub,
                ForeColor = Theme.GreenSoft,
                Location = new Point(10, 9),
                AutoSize = true
            };
            _panelInfo.Controls.Add(_lblInfo);

            // --- SEARCH BOX ---
            Label lblSearch = new Label
            {
                Text = "FILTER>",
                Font = Theme.FontRowBold,
                ForeColor = Theme.GreenPrimary,
                Location = new Point(18, 114),
                AutoSize = true
            };

            _txtSearch = new TextBox
            {
                Location = new Point(80, 111),
                Size = new Size(Width - 98, 24),
                BackColor = Theme.BgConsole,
                ForeColor = Theme.GreenPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.FontRow
            };
            _txtSearch.TextChanged += (s, e) => ApplyFilter();
            _termTip.SetToolTip(_txtSearch, "Digite parte do nome ou caminho do .exe para filtrar a lista instantaneamente.");

            // --- LIST VIEW ---
            _listView = new ListView
            {
                Location = new Point(18, 144),
                Size = new Size(Width - 36, 360),
                BackColor = Theme.BgConsole,
                ForeColor = Theme.GreenText,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                GridLines = false,
                OwnerDraw = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.FontConsole
            };
            _listView.Columns.Add("PROCESSO (.EXE)", 215);
            _listView.Columns.Add("STATUS", 115);
            _listView.Columns.Add("CAMINHO_EXECUTAVEL", 310);
            _listView.DrawColumnHeader += (s, e) =>
            {
                using (SolidBrush bg = new SolidBrush(Theme.BgHeader))
                {
                    e.Graphics.FillRectangle(bg, e.Bounds);
                }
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
            _listView.ItemChecked += (s, e) =>
            {
                if (e.Item != null && e.Item.Tag is AppItem)
                {
                    AppItem item = (AppItem)e.Item.Tag;
                    item.IsChecked = e.Item.Checked;
                    e.Item.ForeColor = item.IsChecked ? Theme.GreenPrimary : (item.IsRunning ? Theme.GreenText : Theme.GreenMuted);
                }
            };

            // --- BOTTOM BUTTONS ---
            int btnY = 520;

            _btnAddExe = CreateActionBtn("[+] ADICIONAR .EXE", new Point(18, btnY), new Size(165, 38), false);
            _btnAddExe.Click += (s, e) => BrowseAndAddExe();
            _termTip.SetToolTip(_btnAddExe, "Seleciona qualquer executavel (.exe) no disco para blindar na whitelist.");

            _btnResetDefault = CreateActionBtn("[LIMPAR SELECAO]", new Point(193, btnY), new Size(160, 38), false);
            _btnResetDefault.ForeColor = Theme.GreenMuted;
            _btnResetDefault.Click += (s, e) => ResetToDefault();
            _termTip.SetToolTip(_btnResetDefault, "Desmarca todos os processos personalizados da whitelist.");

            _btnCancel = CreateActionBtn("[CANCELAR]", new Point(Width - 260, btnY), new Size(105, 38), false);
            _btnCancel.ForeColor = Theme.GreenMuted;
            _btnCancel.Click += (s, e) => Close();

            _btnSave = CreateActionBtn(">> SALVAR", new Point(Width - 145, btnY), new Size(127, 38), true);
            _btnSave.Click += (s, e) => SaveAndClose();
            _termTip.SetToolTip(_btnSave, "Grava permanentemente a whitelist no arquivo de configuracoes.");

            Controls.Add(_headerPanel);
            Controls.Add(_panelInfo);
            Controls.Add(lblSearch);
            Controls.Add(_txtSearch);
            Controls.Add(_listView);
            Controls.Add(_btnAddExe);
            Controls.Add(_btnResetDefault);
            Controls.Add(_btnCancel);
            Controls.Add(_btnSave);
        }

        private Button CreateHeaderButton(string text, Point loc, Size size)
        {
            Button btn = new Button
            {
                Text = text,
                Font = Theme.FontRowBold,
                ForeColor = Theme.GreenMuted,
                BackColor = Theme.BgConsole,
                FlatStyle = FlatStyle.Flat,
                Size = size,
                Location = loc,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Theme.BorderDim;
            btn.FlatAppearance.MouseOverBackColor = Theme.BgHover;
            return btn;
        }

        private Button CreateActionBtn(string text, Point loc, Size size, bool primary)
        {
            Button btn = new Button
            {
                Text = text,
                Location = loc,
                Size = size,
                BackColor = primary ? Theme.BgAccentFill : Theme.BgPanel,
                ForeColor = primary ? Theme.GreenPrimary : Theme.GreenText,
                FlatStyle = FlatStyle.Flat,
                Font = Theme.FontRowBold,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = primary ? Theme.BorderBright : Theme.BorderDim;
            btn.FlatAppearance.MouseOverBackColor = primary ? Theme.GreenPrimary : Theme.BgHover;

            if (primary)
            {
                btn.MouseEnter += (s, e) => btn.ForeColor = Theme.BgConsole;
                btn.MouseLeave += (s, e) => btn.ForeColor = Theme.GreenPrimary;
            }
            return btn;
        }

        private void LoadApplications()
        {
            _allItems.Clear();
            Dictionary<string, AppItem> map = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);

            // 1. Saved exceptions first
            if (_settings.CustomExceptions != null)
            {
                foreach (string saved in _settings.CustomExceptions)
                {
                    if (string.IsNullOrEmpty(saved)) continue;
                    string name = Path.GetFileName(saved.Trim());
                    if (string.IsNullOrEmpty(name)) continue;
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        name = name + ".exe";
                    }
                    if (!map.ContainsKey(name))
                    {
                        map[name] = new AppItem
                        {
                            Name = name,
                            Path = File.Exists(saved) ? saved : "[SALVO EM CONFIG]",
                            IsRunning = false,
                            IsChecked = true
                        };
                    }
                }
            }

            // 2. Discover running processes using fast QueryFullProcessImageName (zero MainModule stalls!)
            try
            {
                ExceptionMatcher matcher = _settings.CreateMatcher();
                StringBuilder pathBuf = new StringBuilder(520);
                Process[] procs = Process.GetProcesses();

                foreach (Process p in procs)
                {
                    try
                    {
                        int pid = p.Id;
                        if (pid <= 4) continue;

                        string pName = p.ProcessName;
                        if (string.IsNullOrEmpty(pName)) continue;

                        if (pName.Equals("System", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("Idle", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("Registry", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("smss", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("csrss", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("wininit", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("services", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("lsass", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("svchost", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("fontdrvhost", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("sihost", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string exeName = pName + ".exe";
                        string fullPath = MemoryEngine.QueryProcessPathFast(pid, pathBuf) ?? "";

                        if (map.ContainsKey(exeName))
                        {
                            map[exeName].IsRunning = true;
                            if (!string.IsNullOrEmpty(fullPath))
                            {
                                map[exeName].Path = fullPath;
                            }
                        }
                        else
                        {
                            bool isExcept = matcher.MatchesName(pName) || matcher.MatchesPath(fullPath);
                            map[exeName] = new AppItem
                            {
                                Name = exeName,
                                Path = string.IsNullOrEmpty(fullPath) ? "[PROCESSO ATIVO]" : fullPath,
                                IsRunning = true,
                                IsChecked = isExcept
                            };
                        }
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }

            _allItems.AddRange(map.Values);

            _allItems.Sort((a, b) =>
            {
                if (a.IsChecked != b.IsChecked)
                    return a.IsChecked ? -1 : 1;
                if (a.IsRunning != b.IsRunning)
                    return a.IsRunning ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string filter = _txtSearch.Text.Trim();
            _listView.BeginUpdate();
            _listView.Items.Clear();

            foreach (AppItem item in _allItems)
            {
                if (!string.IsNullOrEmpty(filter))
                {
                    if (item.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                        item.Path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                }

                ListViewItem lvi = new ListViewItem(item.Name);
                lvi.Tag = item;
                lvi.Checked = item.IsChecked;
                lvi.SubItems.Add(item.IsRunning ? "[ATIVO]" : "[SALVO]");
                lvi.SubItems.Add(item.Path);

                if (item.IsChecked)
                    lvi.ForeColor = Theme.GreenPrimary;
                else if (item.IsRunning)
                    lvi.ForeColor = Theme.GreenText;
                else
                    lvi.ForeColor = Theme.GreenMuted;

                _listView.Items.Add(lvi);
            }

            _listView.EndUpdate();
        }

        private void BrowseAndAddExe()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "Selecionar executavel para whitelist";
                ofd.Filter = "Executaveis (*.exe)|*.exe|Todos os Arquivos (*.*)|*.*";
                ofd.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    string path = ofd.FileName;
                    string name = Path.GetFileName(path);

                    AppItem existing = _allItems.Find(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                                                           x.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        existing.IsChecked = true;
                        existing.Path = path;
                    }
                    else
                    {
                        _allItems.Insert(0, new AppItem
                        {
                            Name = name,
                            Path = path,
                            IsRunning = false,
                            IsChecked = true
                        });
                    }

                    _txtSearch.Text = "";
                    ApplyFilter();
                }
            }
        }

        private void ResetToDefault()
        {
            DialogResult dr = MessageBox.Show("Desmarcar todas as excecoes personalizadas da whitelist?",
                "RamOPT", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (dr == DialogResult.Yes)
            {
                foreach (AppItem item in _allItems)
                {
                    item.IsChecked = false;
                }
                ApplyFilter();
            }
        }

        private void SaveAndClose()
        {
            List<string> selected = new List<string>();
            foreach (AppItem item in _allItems)
            {
                if (item.IsChecked)
                {
                    if (!string.IsNullOrEmpty(item.Path) && File.Exists(item.Path))
                        selected.Add(item.Path);
                    else
                        selected.Add(item.Name);
                }
            }

            _settings.CustomExceptions = selected;
            _settings.Save();

            DialogResult = DialogResult.OK;
            Close();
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
