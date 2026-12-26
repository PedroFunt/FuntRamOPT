using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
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

        public ExceptionsForm(AppSettings settings, Icon parentIcon = null)
        {
            _settings = settings;

            InitializeWindow(parentIcon);
            InitializeComponents();
            LoadApplications();
        }

        private void InitializeWindow(Icon parentIcon)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(700, 580);
            MaximumSize = Size;
            MaximizeBox = false;
            BackColor = Theme.BgMain;
            ForeColor = Theme.GreenText;
            ShowInTaskbar = false;
            DoubleBuffered = true;

            if (parentIcon != null)
            {
                this.Icon = parentIcon;
            }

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
                    NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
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
                Text = "> INFO: Modo Gamer e Audio Shield blindam jogos e chamadas automaticamente.",
                Font = Theme.FontSub,
                ForeColor = Theme.GreenSoft,
                Location = new Point(10, 9),
                AutoSize = true
            };
            _panelInfo.Controls.Add(_lblInfo);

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
            // Enable DoubleBuffered on ListView to eliminate scroll/filter flicker
            try
            {
                typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(_listView, true, null);
            }
            catch { }

            _listView.HandleCreated += (s, e) =>
            {
                try { NativeMethods.SetWindowTheme(_listView.Handle, "DarkMode_Explorer", null); } catch { }
            };
            _listView.Columns.Add("PROCESSO (.EXE)", 215);
            _listView.Columns.Add("STATUS", 115);
            _listView.Columns.Add("CAMINHO_EXECUTAVEL", 310);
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
            _listView.ItemChecked += (s, e) =>
            {
                if (e.Item != null && e.Item.Tag is AppItem)
                {
                    AppItem item = (AppItem)e.Item.Tag;
                    item.IsChecked = e.Item.Checked;
                    e.Item.ForeColor = item.IsChecked ? Theme.GreenPrimary : (item.IsRunning ? Theme.GreenText : Theme.GreenMuted);
                }
            };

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
            CancelButton = _btnCancel;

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

            if (_settings.CustomExceptions != null)
            {
                foreach (string saved in _settings.CustomExceptions)
                {
                    if (string.IsNullOrEmpty(saved)) continue;
                    string trimmed = saved.Trim();
                    string name = Path.GetFileName(trimmed);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        name = name + ".exe";

                    bool hasPath = trimmed.IndexOf('\\') >= 0 || trimmed.IndexOf('/') >= 0;
                    string key = hasPath ? ("PATH:" + trimmed) : ("NAME:" + name);

                    if (!map.ContainsKey(key))
                    {
                        map[key] = new AppItem
                        {
                            Name = name,
                            Path = hasPath ? trimmed : "[SALVO EM CONFIG]",
                            IsRunning = false,
                            IsChecked = true
                        };
                    }
                }
            }

            try
            {
                ExceptionMatcher matcher = _settings.CreateMatcher();
                StringBuilder pathBuf = new StringBuilder(520);
                List<ProcessSnapshotEntry> procs = GameDetector.CaptureProcessSnapshot();

                for (int i = 0; i < procs.Count; i++)
                {
                    ProcessSnapshotEntry p = procs[i];
                    if (p.Pid <= 4 || string.IsNullOrEmpty(p.Name)) continue;

                    if (p.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("smss", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("csrss", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("wininit", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("services", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("lsass", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("fontdrvhost", StringComparison.OrdinalIgnoreCase) ||
                        p.Name.Equals("sihost", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string exeName = p.Name + ".exe";
                    string fullPath = MemoryEngine.QueryProcessPathFast(p.Pid, pathBuf) ?? "";
                    string pathKey = !string.IsNullOrEmpty(fullPath) ? ("PATH:" + fullPath) : null;
                    string nameKey = "NAME:" + exeName;

                    if (pathKey != null && map.ContainsKey(pathKey))
                    {
                        map[pathKey].IsRunning = true;
                    }
                    else if (map.ContainsKey(nameKey))
                    {
                        map[nameKey].IsRunning = true;
                        if (!string.IsNullOrEmpty(fullPath) && map[nameKey].Path.StartsWith("[", StringComparison.Ordinal))
                            map[nameKey].Path = fullPath;
                    }
                    else
                    {
                        string insertKey = pathKey ?? nameKey;
                        if (!map.ContainsKey(insertKey))
                        {
                            bool isExcept = matcher.MatchesName(p.Name) || matcher.MatchesPath(fullPath);
                            map[insertKey] = new AppItem
                            {
                                Name = exeName,
                                Path = string.IsNullOrEmpty(fullPath) ? "[PROCESSO ATIVO]" : fullPath,
                                IsRunning = true,
                                IsChecked = isExcept
                            };
                        }
                    }
                }
            }
            catch { }

            _allItems.AddRange(map.Values);

            _allItems.Sort((a, b) =>
            {
                if (a.IsChecked != b.IsChecked) return a.IsChecked ? -1 : 1;
                if (a.IsRunning != b.IsRunning) return a.IsRunning ? -1 : 1;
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

                if (item.IsChecked) lvi.ForeColor = Theme.GreenPrimary;
                else if (item.IsRunning) lvi.ForeColor = Theme.GreenText;
                else lvi.ForeColor = Theme.GreenMuted;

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

                    AppItem existing = _allItems.Find(x =>
                        x.Path.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                        (x.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && x.Path.StartsWith("[", StringComparison.Ordinal)));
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
                    if (!string.IsNullOrEmpty(item.Path) &&
                        !item.Path.StartsWith("[", StringComparison.Ordinal))
                    {
                        selected.Add(item.Path);
                    }
                    else
                    {
                        selected.Add(item.Name);
                    }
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
