using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace RamOPT
{
    public static class Theme
    {
        // Proprietary CMD / Hacker Phosphor-Green Palette
        public static readonly Color BgMain = Color.FromArgb(6, 9, 6);
        public static readonly Color BgHeader = Color.FromArgb(9, 15, 9);
        public static readonly Color BgPanel = Color.FromArgb(9, 14, 9);
        public static readonly Color BgConsole = Color.FromArgb(4, 7, 4);
        public static readonly Color BgHover = Color.FromArgb(14, 34, 17);
        public static readonly Color BgAccentFill = Color.FromArgb(11, 36, 16);

        public static readonly Color BorderDim = Color.FromArgb(24, 58, 30);
        public static readonly Color BorderMid = Color.FromArgb(34, 92, 44);
        public static readonly Color BorderBright = Color.FromArgb(0, 230, 57);

        public static readonly Color GreenPrimary = Color.FromArgb(0, 255, 65);
        public static readonly Color GreenSoft = Color.FromArgb(74, 222, 128);
        public static readonly Color GreenText = Color.FromArgb(187, 247, 208);
        public static readonly Color GreenMuted = Color.FromArgb(56, 134, 74);
        public static readonly Color GreenDim = Color.FromArgb(35, 86, 46);

        public static readonly Color AmberWarn = Color.FromArgb(255, 176, 0);
        public static readonly Color AmberFill = Color.FromArgb(36, 26, 6);
        public static readonly Color RedCrit = Color.FromArgb(255, 59, 48);
        public static readonly Color RedFill = Color.FromArgb(38, 12, 12);

        public const string MonoFontName = "Consolas";

        // Cached fonts (zero GDI churn during OnPaint)
        public static readonly Font FontTitle = new Font(MonoFontName, 11.5f, FontStyle.Bold);
        public static readonly Font FontSub = new Font(MonoFontName, 8f, FontStyle.Regular);
        public static readonly Font FontBadge = new Font(MonoFontName, 8f, FontStyle.Bold);
        public static readonly Font FontSection = new Font(MonoFontName, 8f, FontStyle.Bold);
        public static readonly Font FontHero = new Font(MonoFontName, 36f, FontStyle.Bold);
        public static readonly Font FontStatVal = new Font(MonoFontName, 12.5f, FontStyle.Bold);
        public static readonly Font FontStatLabel = new Font(MonoFontName, 7.5f, FontStyle.Bold);
        public static readonly Font FontStatSub = new Font(MonoFontName, 7.5f, FontStyle.Regular);
        public static readonly Font FontButton = new Font(MonoFontName, 10f, FontStyle.Bold);
        public static readonly Font FontRow = new Font(MonoFontName, 9f, FontStyle.Regular);
        public static readonly Font FontRowBold = new Font(MonoFontName, 8.5f, FontStyle.Bold);
        public static readonly Font FontConsole = new Font(MonoFontName, 8.25f, FontStyle.Regular);
        public static readonly Font FontMenu = new Font(MonoFontName, 9f, FontStyle.Regular);
        public static readonly Font FontMenuBold = new Font(MonoFontName, 9f, FontStyle.Bold);
        public static readonly Font FontTip = new Font(MonoFontName, 8.5f, FontStyle.Regular);

        public static Color GetLoadColor(float percent)
        {
            if (percent >= 80f) return RedCrit;
            if (percent >= 60f) return AmberWarn;
            return GreenPrimary;
        }

        public static void DrawTerminalFrame(Graphics g, Rectangle rect, string title, string rightTag, Color? borderColorOverride)
        {
            Color borderCol = borderColorOverride.HasValue ? borderColorOverride.Value : BorderDim;
            using (Pen borderPen = new Pen(borderCol, 1f))
            {
                g.DrawRectangle(borderPen, rect.X, rect.Y, rect.Width, rect.Height);
            }

            if (!string.IsNullOrEmpty(title))
            {
                string label = "[ " + title + " ]";
                Size sz = TextRenderer.MeasureText(label, FontSection);
                int lx = rect.X + 10;
                int ly = rect.Y + 4;
                using (Brush b = new SolidBrush(GreenMuted))
                {
                    g.DrawString(label, FontSection, b, lx, ly);
                }

                // Subtle horizontal header separator
                int lineY = rect.Y + 20;
                using (Pen sep = new Pen(Color.FromArgb(16, 40, 20), 1f))
                {
                    g.DrawLine(sep, rect.X + 1, lineY, rect.Right - 1, lineY);
                }

                if (!string.IsNullOrEmpty(rightTag))
                {
                    Size rsz = TextRenderer.MeasureText(rightTag, FontSection);
                    using (Brush rb = new SolidBrush(GreenSoft))
                    {
                        g.DrawString(rightTag, FontSection, rb, rect.Right - rsz.Width - 6, ly);
                    }
                }
            }
        }
    }

    public static class TerminalTooltip
    {
        public static ToolTip Create()
        {
            ToolTip tip = new ToolTip();
            tip.OwnerDraw = true;
            tip.AutomaticDelay = 120;
            tip.AutoPopDelay = 15000;
            tip.InitialDelay = 100;
            tip.ReshowDelay = 80;

            tip.Popup += (s, e) =>
            {
                try
                {
                    string txt = tip.GetToolTip(e.AssociatedControl);
                    if (string.IsNullOrEmpty(txt)) return;
                    Size sz = TextRenderer.MeasureText(txt, Theme.FontTip, new Size(340, int.MaxValue), TextFormatFlags.WordBreak);
                    e.ToolTipSize = new Size(Math.Max(140, sz.Width + 22), Math.Max(30, sz.Height + 18));
                }
                catch { }
            };

            tip.Draw += (s, e) =>
            {
                try
                {
                    Graphics g = e.Graphics;
                    Rectangle rect = new Rectangle(0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                    g.Clear(Theme.BgConsole);

                    using (Pen border = new Pen(Theme.GreenPrimary, 1f))
                    {
                        g.DrawRectangle(border, rect);
                    }

                    // Corner accent strip on left
                    using (SolidBrush bar = new SolidBrush(Theme.GreenPrimary))
                    {
                        g.FillRectangle(bar, 0, 0, 3, e.Bounds.Height);
                    }

                    Rectangle textRect = new Rectangle(11, 8, e.Bounds.Width - 20, e.Bounds.Height - 16);
                    TextRenderer.DrawText(g, e.ToolTipText, Theme.FontTip, textRect, Theme.GreenText, TextFormatFlags.WordBreak);
                }
                catch { }
            };

            return tip;
        }
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            UpdateStyles();
        }
    }

    public class TerminalRamMonitor : Control
    {
        private float _currentPercent = 0f;
        private float _targetPercent = 0f;
        private string _usedText = "0.00 GB";
        private string _freeText = "0.00 GB";
        private string _totalText = "0.00 GB";
        private string _standbyText = "0.00 GB";
        private readonly Queue<float> _history = new Queue<float>();
        private const int MaxHistory = 50;
        private System.Windows.Forms.Timer _animTimer;

        // Cached GDI+ brushes/pens (eliminates ~1,600 allocations/sec at 40 FPS!)
        private readonly SolidBrush _brBgConsole = new SolidBrush(Theme.BgConsole);
        private readonly SolidBrush _brSegOff = new SolidBrush(Color.FromArgb(13, 28, 16));
        private readonly SolidBrush _brSegGreen = new SolidBrush(Theme.GreenPrimary);
        private readonly SolidBrush _brSegAmber = new SolidBrush(Theme.AmberWarn);
        private readonly SolidBrush _brSegRed = new SolidBrush(Theme.RedCrit);
        private readonly SolidBrush _brMuted = new SolidBrush(Theme.GreenMuted);
        private readonly SolidBrush _brDim = new SolidBrush(Theme.GreenDim);
        private readonly SolidBrush _brText = new SolidBrush(Theme.GreenText);
        private readonly SolidBrush _brSoft = new SolidBrush(Theme.GreenSoft);
        private readonly Pen _penBorderDim = new Pen(Theme.BorderDim, 1f);
        private readonly Pen _penDivider = new Pen(Color.FromArgb(18, 46, 24), 1f);
        private readonly Pen _penGrid;

        public TerminalRamMonitor()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            Size = new Size(524, 184);
            BackColor = Theme.BgPanel;

            _penGrid = new Pen(Color.FromArgb(14, 34, 18), 1f);
            _penGrid.DashStyle = DashStyle.Dot;

            _animTimer = new System.Windows.Forms.Timer();
            _animTimer.Interval = 33; // Smooth 30 FPS
            _animTimer.Tick += (s, e) =>
            {
                if (!Visible)
                {
                    _currentPercent = _targetPercent;
                    _animTimer.Stop();
                    return;
                }
                if (Math.Abs(_targetPercent - _currentPercent) > 0.35f)
                {
                    _currentPercent += (_targetPercent - _currentPercent) * 0.30f;
                    Invalidate();
                }
                else
                {
                    _currentPercent = _targetPercent;
                    _animTimer.Stop();
                    Invalidate();
                }
            };
        }

        public void UpdateValues(float percent, double usedGB, double freeGB, double totalGB, double standbyGB)
        {
            float clamped = Math.Max(0f, Math.Min(100f, percent));
            _usedText = string.Format("{0,6:0.00} GB", usedGB);
            _freeText = string.Format("{0,6:0.00} GB", freeGB);
            _totalText = string.Format("{0,6:0.00} GB", totalGB);
            _standbyText = string.Format("{0,6:0.00} GB", standbyGB);

            _history.Enqueue(clamped);
            while (_history.Count > MaxHistory)
                _history.Dequeue();

            if (!Visible)
            {
                _currentPercent = clamped;
                _targetPercent = clamped;
                return;
            }

            if (Math.Abs(_targetPercent - clamped) > 0.05f)
            {
                _targetPercent = clamped;
                if (!_animTimer.Enabled)
                    _animTimer.Start();
            }
            else
            {
                _targetPercent = clamped;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgPanel);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.SmoothingMode = SmoothingMode.None;

            Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            Color loadCol = Theme.GetLoadColor(_currentPercent);
            SolidBrush loadBrush = _currentPercent >= 80f ? _brSegRed : (_currentPercent >= 60f ? _brSegAmber : _brSegGreen);
            string statusTag = _currentPercent >= 80f ? "[CRIT]" : (_currentPercent >= 60f ? "[WARN]" : "[LIVE]");
            Theme.DrawTerminalFrame(g, outer, "MEM_TELEMETRY", statusTag, Theme.BorderDim);

            string pctStr = string.Format("{0:0}%", _currentPercent);
            g.DrawString(pctStr, Theme.FontHero, loadBrush, 16, 24);
            g.DrawString("RAM_LOAD_FACTOR", Theme.FontStatLabel, _brMuted, 20, 80);

            int tblX = 215;
            int tblY = 27;
            int rowH = 16;
            DrawKvLine(g, tblX, tblY, "USED ", _usedText, _brText);
            DrawKvLine(g, tblX, tblY + rowH, "FREE ", _freeText, _brSegGreen);
            DrawKvLine(g, tblX, tblY + rowH * 2, "TOTAL", _totalText, _brSoft);
            DrawKvLine(g, tblX, tblY + rowH * 3, "STDBY", _standbyText, _brSegAmber);

            g.DrawLine(_penDivider, 198, 27, 198, 90);

            // Segmented LED/ASCII bar graph (zero allocations in loop!)
            int barX = 16;
            int barY = 100;
            int barW = Width - 32;
            int barH = 16;

            g.FillRectangle(_brBgConsole, barX, barY, barW, barH);
            g.DrawRectangle(_penBorderDim, barX, barY, barW, barH);

            int segments = 40;
            int innerX = barX + 4;
            int innerW = barW - 8;
            float segStep = (float)innerW / segments;
            int segW = Math.Max(3, (int)segStep - 3);
            int filledCount = (int)Math.Round((_currentPercent / 100f) * segments);

            for (int i = 0; i < segments; i++)
            {
                int sx = innerX + (int)(i * segStep);
                SolidBrush sb;
                if (i >= filledCount)
                    sb = _brSegOff;
                else
                {
                    float frac = (float)(i + 1) / segments;
                    sb = frac > 0.80f ? _brSegRed : (frac > 0.60f ? _brSegAmber : _brSegGreen);
                }
                g.FillRectangle(sb, sx, barY + 3, segW, barH - 6);
            }

            // Oscilloscope / Sparkline History Graph
            int gx = 16;
            int gy = 123;
            int gw = Width - 32;
            int gh = Math.Max(40, Height - gy - 8);

            g.FillRectangle(_brBgConsole, gx, gy, gw, gh);
            g.DrawRectangle(_penBorderDim, gx, gy, gw, gh);

            g.DrawLine(_penGrid, gx + 1, gy + gh / 4, gx + gw - 1, gy + gh / 4);
            g.DrawLine(_penGrid, gx + 1, gy + gh / 2, gx + gw - 1, gy + gh / 2);
            g.DrawLine(_penGrid, gx + 1, gy + (gh * 3) / 4, gx + gw - 1, gy + (gh * 3) / 4);

            if (_history.Count >= 2)
            {
                float[] pts = _history.ToArray();
                PointF[] linePts = new PointF[pts.Length];
                float xStep = (float)(gw - 4) / (MaxHistory - 1);
                float startX = gx + gw - 2 - (pts.Length - 1) * xStep;

                for (int i = 0; i < pts.Length; i++)
                {
                    float px = startX + i * xStep;
                    float py = gy + gh - 3 - ((pts[i] / 100f) * (gh - 6));
                    linePts[i] = new PointF(px, py);
                }

                g.SmoothingMode = SmoothingMode.AntiAlias;

                PointF[] poly = new PointF[linePts.Length + 2];
                Array.Copy(linePts, poly, linePts.Length);
                poly[linePts.Length] = new PointF(linePts[linePts.Length - 1].X, gy + gh - 1);
                poly[linePts.Length + 1] = new PointF(linePts[0].X, gy + gh - 1);

                using (SolidBrush fillBrush = new SolidBrush(Color.FromArgb(32, loadCol.R, loadCol.G, loadCol.B)))
                    g.FillPolygon(fillBrush, poly);

                using (Pen linePen = new Pen(loadCol, 1.5f))
                    g.DrawLines(linePen, linePts);

                PointF last = linePts[linePts.Length - 1];
                g.FillRectangle(_brText, last.X - 2, last.Y - 2, 4, 4);

                g.SmoothingMode = SmoothingMode.None;
            }

            g.DrawString("RAM_HISTORY_SCOPE [75s]", Theme.FontStatSub, _brDim, gx + 6, gy + 3);
        }

        private void DrawKvLine(Graphics g, int x, int y, string key, string val, SolidBrush valBrush)
        {
            g.DrawString(key + " :", Theme.FontRowBold, _brMuted, x, y);
            g.DrawString(val, Theme.FontRowBold, valBrush, x + 64, y);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_animTimer != null) { _animTimer.Stop(); _animTimer.Dispose(); _animTimer = null; }
                _brBgConsole.Dispose();
                _brSegOff.Dispose();
                _brSegGreen.Dispose();
                _brSegAmber.Dispose();
                _brSegRed.Dispose();
                _brMuted.Dispose();
                _brDim.Dispose();
                _brText.Dispose();
                _brSoft.Dispose();
                _penBorderDim.Dispose();
                _penDivider.Dispose();
                _penGrid.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public class TerminalStatCell : Control
    {
        public string Title { get; set; }
        public string Value { get; set; }
        public string Subtitle { get; set; }
        public Color AccentColor { get; set; }

        public TerminalStatCell()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            Size = new Size(125, 62);
            AccentColor = Theme.GreenPrimary;
            Title = "STAT";
            Value = "0.0 GB";
            Subtitle = "";
        }

        public void SetData(string value, string subtitle)
        {
            if (Value == value && Subtitle == subtitle)
                return;

            Value = value;
            Subtitle = subtitle;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgPanel);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // Crisp 1px border + 2px top terminal bar
            using (Pen borderPen = new Pen(Theme.BorderDim, 1f))
            {
                g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
            }
            using (SolidBrush topBar = new SolidBrush(AccentColor))
            {
                g.FillRectangle(topBar, 0, 0, Width, 2);
            }

            using (SolidBrush titleBrush = new SolidBrush(Theme.GreenMuted))
            {
                g.DrawString(Title.ToUpper(), Theme.FontStatLabel, titleBrush, 8, 5);
            }

            using (SolidBrush valBrush = new SolidBrush(Theme.GreenText))
            {
                g.DrawString(Value, Theme.FontStatVal, valBrush, 7, 19);
            }

            if (!string.IsNullOrEmpty(Subtitle))
            {
                using (SolidBrush subBrush = new SolidBrush(Theme.GreenDim))
                {
                    g.DrawString(Subtitle, Theme.FontStatSub, subBrush, 8, 40);
                }
            }
        }
    }

    public class TerminalActionButton : Button
    {
        private bool _isHovered = false;
        private bool _isPressed = false;
        private bool _isBusy = false;

        public bool IsBusy
        {
            get { return _isBusy; }
            set
            {
                _isBusy = value;
                Invalidate();
            }
        }

        public TerminalActionButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = Theme.FontButton;
            ForeColor = Theme.GreenPrimary;
            Size = new Size(524, 46);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _isHovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _isHovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            _isPressed = true;
            Invalidate();
            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            _isPressed = false;
            Invalidate();
            base.OnMouseUp(mevent);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.BgMain);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            if (_isPressed && !_isBusy)
            {
                rect.Inflate(-1, -1);
            }

            Color bgCol, borderCol, textCol;
            if (_isBusy)
            {
                bgCol = Theme.AmberFill;
                borderCol = Theme.AmberWarn;
                textCol = Theme.AmberWarn;
            }
            else if (_isHovered)
            {
                // Classic inverted CRT terminal highlight
                bgCol = Theme.GreenPrimary;
                borderCol = Theme.GreenPrimary;
                textCol = Theme.BgConsole;
            }
            else
            {
                bgCol = Theme.BgAccentFill;
                borderCol = Theme.BorderBright;
                textCol = Theme.GreenPrimary;
            }

            using (SolidBrush bg = new SolidBrush(bgCol))
            {
                g.FillRectangle(bg, rect);
            }

            using (Pen border = new Pen(borderCol, 1.5f))
            {
                g.DrawRectangle(border, rect);
            }

            // Inner sharp corner brackets for proprietary feel
            if (!_isHovered && !_isBusy)
            {
                using (Pen accent = new Pen(Theme.GreenPrimary, 2f))
                {
                    g.DrawLine(accent, 2, 2, 10, 2);
                    g.DrawLine(accent, 2, 2, 2, 10);
                    g.DrawLine(accent, Width - 11, Height - 3, Width - 3, Height - 3);
                    g.DrawLine(accent, Width - 3, Height - 11, Width - 3, Height - 3);
                }
            }

            string label = _isBusy ? "[ ... PURGANDO WORKING SETS & STANDBY LIST ... ]" : Text;
            using (SolidBrush textBrush = new SolidBrush(textCol))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(label, Font, textBrush, rect, sf);
            }
        }
    }

    public class TerminalLogBox : Control
    {
        private struct LogEntry
        {
            public string Text;
            public Color Color;
        }

        private readonly List<LogEntry> _entries = new List<LogEntry>();
        private const int MaxLines = 3;

        public TerminalLogBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            Size = new Size(524, 82);
            BackColor = Theme.BgConsole;
        }

        public void AppendLine(string message, Color color)
        {
            string ts = DateTime.Now.ToString("HH:mm:ss");
            _entries.Add(new LogEntry
            {
                Text = string.Format("[{0}] {1}", ts, message),
                Color = color
            });

            while (_entries.Count > MaxLines)
            {
                _entries.RemoveAt(0);
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.BgConsole);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Theme.DrawTerminalFrame(g, new Rectangle(0, 0, Width - 1, Height - 1), "CONSOLE_OUT", "STD_LOG", Theme.BorderDim);

            int y = 25;
            int lineH = 17;
            for (int i = 0; i < _entries.Count; i++)
            {
                Rectangle r = new Rectangle(10, y + i * lineH, Width - 20, lineH);
                TextRenderer.DrawText(g, _entries[i].Text, Theme.FontConsole, r, _entries[i].Color,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    public class TerminalToggleRow : Control
    {
        private bool _checked = false;
        private bool _hovered = false;
        private bool _qHovered = false;
        private string _title = "";
        private string _helpText = "";
        private Rectangle _qRect = Rectangle.Empty;
        private ToolTip _helpTip = null;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null)
                    {
                        CheckedChanged(this, EventArgs.Empty);
                    }
                }
            }
        }

        public void SetCheckedSilent(bool value)
        {
            if (_checked != value)
            {
                _checked = value;
                Invalidate();
            }
        }

        public string Title
        {
            get { return _title; }
            set
            {
                _title = value;
                Invalidate();
            }
        }

        public string HelpText
        {
            get { return _helpText; }
            set
            {
                _helpText = value;
                Invalidate();
            }
        }

        public TerminalToggleRow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.Selectable |
                     ControlStyles.ResizeRedraw, true);

            TabStop = true;
            Cursor = Cursors.Hand;
            Font = Theme.FontRow;
            Size = new Size(504, 28);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                Checked = !Checked;
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        public void AttachHelpTip(ToolTip tip, string helpText)
        {
            _helpTip = tip;
            _helpText = helpText;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            if (_qHovered)
            {
                _qHovered = false;
                if (_helpTip != null)
                {
                    _helpTip.Hide(this);
                }
            }
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Rectangle hitQ = new Rectangle(_qRect.X - 3, _qRect.Y - 3, _qRect.Width + 6, _qRect.Height + 6);
            bool isOverQ = !_qRect.IsEmpty && hitQ.Contains(e.Location);

            if (isOverQ != _qHovered)
            {
                _qHovered = isOverQ;
                Invalidate();

                if (_helpTip != null && !string.IsNullOrEmpty(_helpText))
                {
                    if (isOverQ)
                    {
                        Point pt = new Point(Math.Max(10, _qRect.Left - 320), _qRect.Top - 6);
                        _helpTip.Show(_helpText, this, pt, 15000);
                    }
                    else
                    {
                        _helpTip.Hide(this);
                    }
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            Rectangle hitQ = new Rectangle(_qRect.X - 3, _qRect.Y - 3, _qRect.Width + 6, _qRect.Height + 6);
            if (!_qRect.IsEmpty && hitQ.Contains(e.Location))
            {
                if (_helpTip != null && !string.IsNullOrEmpty(_helpText))
                {
                    _helpTip.Show(_helpText, this, new Point(_qRect.Right + 8, _qRect.Top - 8), 15000);
                }
                return;
            }
            Checked = !Checked;
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            try
            {
                Graphics g = pevent.Graphics;
                Color parentBg = Parent != null ? Parent.BackColor : Theme.BgPanel;
                g.Clear(parentBg);
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                if (_hovered)
                {
                    using (SolidBrush hb = new SolidBrush(Theme.BgHover))
                    {
                        g.FillRectangle(hb, 0, 0, Width, Height);
                    }
                    using (SolidBrush marker = new SolidBrush(Theme.GreenPrimary))
                    {
                        g.FillRectangle(marker, 0, 0, 2, Height);
                    }
                }

                // Switch box on the right: [ ON ] or [OFF ]
                int swW = 54;
                int swH = 22;
                int swX = Width - swW - 8;
                int swY = (Height - swH) / 2;
                Rectangle swRect = new Rectangle(swX, swY, swW, swH);

                // [?] Help button placed cleanly to the left of the switch
                int qW = 22;
                int qH = 20;
                int qX = swX - qW - 8;
                int qY = (Height - qH) / 2;
                _qRect = new Rectangle(qX, qY, qW, qH);

                // Prompt prefix + Title
                Rectangle textRect = new Rectangle(8, 0, qX - 12, Height);
                string prefix = _hovered ? "> " : "  ";
                TextRenderer.DrawText(g, prefix + _title, Font, textRect,
                    _checked ? Theme.GreenText : Theme.GreenMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                // Draw sharp [?] badge
                using (SolidBrush qBg = new SolidBrush(_qHovered ? Theme.GreenPrimary : Theme.BgConsole))
                using (Pen qPen = new Pen(_qHovered ? Theme.GreenPrimary : Theme.BorderDim, 1f))
                {
                    g.FillRectangle(qBg, _qRect);
                    g.DrawRectangle(qPen, _qRect);
                }
                TextRenderer.DrawText(g, "?", Theme.FontBadge, _qRect,
                    _qHovered ? Theme.BgConsole : Theme.GreenMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

                // Draw sharp [ ON ] / [OFF ] terminal toggle
                Color swBg = _checked ? Theme.BgAccentFill : Theme.BgConsole;
                Color swBorder = _checked ? Theme.GreenPrimary : Theme.BorderDim;
                Color swText = _checked ? Theme.GreenPrimary : Theme.GreenDim;

                using (SolidBrush sb = new SolidBrush(swBg))
                using (Pen sp = new Pen(swBorder, 1f))
                {
                    g.FillRectangle(sb, swRect);
                    g.DrawRectangle(sp, swRect);
                }

                string stateStr = _checked ? "[ ON ]" : "[OFF]";
                TextRenderer.DrawText(g, stateStr, Theme.FontRowBold, swRect, swText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            catch
            {
            }
        }
    }

    public class TerminalTimerToggleRow : Control
    {
        private bool _checked = false;
        private bool _hovered = false;
        private bool _qHovered = false;
        private bool _unitHovered = false;
        private string _title = "TIMER AUTO: Limpar a cada";
        private string _helpText = "";
        private string _unit = "MIN";
        private int _value = 5;
        private Rectangle _qRect = Rectangle.Empty;
        private Rectangle _unitRect = Rectangle.Empty;
        private Rectangle _swRect = Rectangle.Empty;
        private ToolTip _helpTip = null;
        private TextBox _txtVal;
        private bool _updatingText = false;

        public event EventHandler ConfigChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    RaiseConfigChanged();
                }
            }
        }

        public void SetCheckedSilent(bool value)
        {
            if (_checked != value)
            {
                _checked = value;
                Invalidate();
            }
        }

        public int IntervalValue
        {
            get { return _value; }
            set
            {
                int minVal = _unit == "SEG" ? 10 : 1;
                int clamped = Math.Max(minVal, Math.Min(999, value));
                _value = clamped;
                _updatingText = true;
                _txtVal.Text = _value.ToString();
                _updatingText = false;
                Invalidate();
            }
        }

        public string IntervalUnit
        {
            get { return _unit; }
            set
            {
                _unit = string.Equals(value, "SEG", StringComparison.OrdinalIgnoreCase) ? "SEG" : "MIN";
                if (_unit == "SEG" && _value < 10)
                {
                    _value = 10;
                    _updatingText = true;
                    _txtVal.Text = _value.ToString();
                    _updatingText = false;
                }
                Invalidate();
            }
        }

        public string HelpText
        {
            get { return _helpText; }
            set { _helpText = value; }
        }

        public TerminalTimerToggleRow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            Cursor = Cursors.Hand;
            Font = Theme.FontRow;
            Size = new Size(504, 28);

            _txtVal = new TextBox
            {
                Location = new Point(242, 3),
                Size = new Size(44, 20),
                BackColor = Theme.BgConsole,
                ForeColor = Theme.GreenPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.FontRowBold,
                TextAlign = HorizontalAlignment.Center,
                MaxLength = 3,
                Text = "5"
            };
            _txtVal.KeyPress += (s, e) =>
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                {
                    e.Handled = true;
                }
                else if (e.KeyChar == (char)Keys.Enter)
                {
                    e.Handled = true;
                    CommitTextBoxValue();
                }
            };
            _txtVal.TextChanged += (s, e) =>
            {
                if (_updatingText) return;
                // Sanitize pasted non-digit characters
                string raw = _txtVal.Text;
                System.Text.StringBuilder digits = new System.Text.StringBuilder(raw.Length);
                for (int i = 0; i < raw.Length; i++)
                {
                    if (char.IsDigit(raw[i])) digits.Append(raw[i]);
                }
                string clean = digits.ToString();
                if (clean != raw)
                {
                    _updatingText = true;
                    _txtVal.Text = clean;
                    _txtVal.SelectionStart = clean.Length;
                    _updatingText = false;
                }
                int parsed;
                if (int.TryParse(clean, out parsed))
                {
                    int minVal = _unit == "SEG" ? 10 : 1;
                    if (parsed >= minVal && parsed <= 999 && parsed != _value)
                    {
                        _value = parsed;
                        RaiseConfigChanged();
                    }
                }
            };
            _txtVal.Leave += (s, e) => CommitTextBoxValue();

            Controls.Add(_txtVal);
        }

        private void CommitTextBoxValue()
        {
            int minVal = _unit == "SEG" ? 10 : 1;
            int parsed;
            if (!int.TryParse(_txtVal.Text.Trim(), out parsed))
            {
                parsed = _value;
            }
            int clamped = Math.Max(minVal, Math.Min(999, parsed));
            bool changed = (clamped != _value);
            _value = clamped;
            _updatingText = true;
            _txtVal.Text = _value.ToString();
            _updatingText = false;
            if (changed)
            {
                RaiseConfigChanged();
            }
        }

        private void RaiseConfigChanged()
        {
            if (ConfigChanged != null)
            {
                ConfigChanged(this, EventArgs.Empty);
            }
        }

        public void AttachHelpTip(ToolTip tip, string helpText)
        {
            _helpTip = tip;
            _helpText = helpText;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _unitHovered = false;
            if (_qHovered)
            {
                _qHovered = false;
                if (_helpTip != null)
                    _helpTip.Hide(this);
            }
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Rectangle hitQ = new Rectangle(_qRect.X - 3, _qRect.Y - 3, _qRect.Width + 6, _qRect.Height + 6);
            bool isOverQ = !_qRect.IsEmpty && hitQ.Contains(e.Location);
            bool isOverUnit = !_unitRect.IsEmpty && _unitRect.Contains(e.Location);

            if (isOverUnit != _unitHovered)
            {
                _unitHovered = isOverUnit;
                Invalidate();
            }

            if (isOverQ != _qHovered)
            {
                _qHovered = isOverQ;
                Invalidate();

                if (_helpTip != null && !string.IsNullOrEmpty(_helpText))
                {
                    if (isOverQ)
                    {
                        _helpTip.Show(_helpText, this, new Point(Math.Max(10, _qRect.Left - 320), _qRect.Top - 6), 15000);
                    }
                    else
                    {
                        _helpTip.Hide(this);
                    }
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            Rectangle hitQ = new Rectangle(_qRect.X - 3, _qRect.Y - 3, _qRect.Width + 6, _qRect.Height + 6);
            if (!_qRect.IsEmpty && hitQ.Contains(e.Location))
            {
                if (_helpTip != null && !string.IsNullOrEmpty(_helpText))
                {
                    _helpTip.Show(_helpText, this, new Point(_qRect.Right + 8, _qRect.Top - 8), 15000);
                }
                return;
            }

            if (!_unitRect.IsEmpty && _unitRect.Contains(e.Location))
            {
                _unit = (_unit == "MIN") ? "SEG" : "MIN";
                if (_unit == "SEG" && _value < 10)
                {
                    _value = 10;
                    _updatingText = true;
                    _txtVal.Text = _value.ToString();
                    _updatingText = false;
                }
                Invalidate();
                RaiseConfigChanged();
                return;
            }

            Checked = !Checked;
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            try
            {
                Graphics g = pevent.Graphics;
                Color parentBg = Parent != null ? Parent.BackColor : Theme.BgPanel;
                g.Clear(parentBg);
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

                if (_hovered)
                {
                    using (SolidBrush hb = new SolidBrush(Theme.BgHover))
                        g.FillRectangle(hb, 0, 0, Width, Height);
                    using (SolidBrush marker = new SolidBrush(Theme.GreenPrimary))
                        g.FillRectangle(marker, 0, 0, 2, Height);
                }

                // Exact same right-column alignment as TerminalToggleRow
                int swW = 54;
                int swH = 22;
                int swX = Width - swW - 8;
                int swY = (Height - swH) / 2;
                _swRect = new Rectangle(swX, swY, swW, swH);

                int qW = 22;
                int qH = 20;
                int qX = swX - qW - 8;
                int qY = (Height - qH) / 2;
                _qRect = new Rectangle(qX, qY, qW, qH);

                // Unit switcher right next to TextBox: [MIN] / [SEG]
                _unitRect = new Rectangle(292, (Height - 22) / 2, 48, 22);

                // Title on left
                Rectangle textRect = new Rectangle(8, 0, 232, Height);
                string prefix = _hovered ? "> " : "  ";
                TextRenderer.DrawText(g, prefix + _title, Font, textRect,
                    _checked ? Theme.GreenText : Theme.GreenMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                // Draw [MIN] / [SEG] unit toggle
                using (SolidBrush uBg = new SolidBrush(_unitHovered ? Theme.BgAccentFill : Theme.BgConsole))
                using (Pen uPen = new Pen(_unitHovered ? Theme.GreenPrimary : Theme.BorderMid, 1f))
                {
                    g.FillRectangle(uBg, _unitRect);
                    g.DrawRectangle(uPen, _unitRect);
                }
                TextRenderer.DrawText(g, "[" + _unit + "]", Theme.FontBadge, _unitRect,
                    _unitHovered ? Theme.GreenPrimary : Theme.GreenSoft,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

                // Draw [?] badge
                using (SolidBrush qBg = new SolidBrush(_qHovered ? Theme.GreenPrimary : Theme.BgConsole))
                using (Pen qPen = new Pen(_qHovered ? Theme.GreenPrimary : Theme.BorderDim, 1f))
                {
                    g.FillRectangle(qBg, _qRect);
                    g.DrawRectangle(qPen, _qRect);
                }
                TextRenderer.DrawText(g, "?", Theme.FontBadge, _qRect,
                    _qHovered ? Theme.BgConsole : Theme.GreenMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

                // Draw [ ON ] / [OFF] switch
                Color swBg = _checked ? Theme.BgAccentFill : Theme.BgConsole;
                Color swBorder = _checked ? Theme.GreenPrimary : Theme.BorderDim;
                Color swText = _checked ? Theme.GreenPrimary : Theme.GreenDim;

                using (SolidBrush sb = new SolidBrush(swBg))
                using (Pen sp = new Pen(swBorder, 1f))
                {
                    g.FillRectangle(sb, _swRect);
                    g.DrawRectangle(sp, _swRect);
                }

                string stateStr = _checked ? "[ ON ]" : "[OFF]";
                TextRenderer.DrawText(g, stateStr, Theme.FontRowBold, _swRect, swText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            catch
            {
            }
        }
    }

    // Custom Hacker-Green CMD Context Menu Renderer (Zero white margin, crisp border, bug-free dark theme)
    public class TerminalMenuRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(Theme.BgConsole))
            {
                e.Graphics.FillRectangle(bg, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using (Pen border = new Pen(Theme.BorderBright, 1f))
            {
                e.Graphics.DrawRectangle(border, r);
            }
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Rectangle r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);

            if (!e.Item.Enabled)
            {
                using (SolidBrush hdrBg = new SolidBrush(Theme.BgHeader))
                {
                    e.Graphics.FillRectangle(hdrBg, r);
                }
                return;
            }

            if (e.Item.Selected)
            {
                bool isDanger = e.Item.Tag != null && e.Item.Tag.ToString() == "DANGER";
                Color fill = isDanger ? Theme.RedFill : Theme.BgHover;
                Color edge = isDanger ? Theme.RedCrit : Theme.GreenPrimary;

                using (SolidBrush sel = new SolidBrush(fill))
                using (Pen pen = new Pen(edge, 1f))
                {
                    e.Graphics.FillRectangle(sel, r);
                    e.Graphics.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                }
                using (SolidBrush bar = new SolidBrush(edge))
                {
                    e.Graphics.FillRectangle(bar, r.X, r.Y, 3, r.Height);
                }
            }
            else
            {
                using (SolidBrush norm = new SolidBrush(Theme.BgConsole))
                {
                    e.Graphics.FillRectangle(norm, r);
                }
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled)
            {
                e.TextColor = Theme.GreenMuted;
            }
            else if (e.Item.Tag != null && e.Item.Tag.ToString() == "DANGER")
            {
                e.TextColor = e.Item.Selected ? Theme.RedCrit : Color.FromArgb(200, 90, 90);
            }
            else if (e.Item.Tag != null && e.Item.Tag.ToString() == "PRIMARY")
            {
                e.TextColor = Theme.GreenPrimary;
            }
            else
            {
                e.TextColor = e.Item.Selected ? Theme.GreenPrimary : Theme.GreenText;
            }

            e.TextFormat |= TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen sep = new Pen(Theme.BorderDim, 1f))
            {
                e.Graphics.DrawLine(sep, 6, y, e.Item.Width - 6, y);
            }
        }
    }
}
