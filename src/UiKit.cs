using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using static GptDegradeCheck.Lang;

namespace GptDegradeCheck
{
    /// <summary>
    /// Colours, fonts and DPI scaling. Every size in the UI is written in 96-DPI units and passed
    /// through S(); every font is created in pixels from the same scale, so text and layout always
    /// grow together at 125% / 150% / 200%.
    /// </summary>
    static class Theme
    {
        // light theme, white navigation, signature teal-green accent
        public static readonly Color Sidebar = Color.White;
        public static readonly Color SidebarHover = Color.FromArgb(242, 244, 244);
        public static readonly Color SidebarSel = Color.FromArgb(229, 246, 243);
        public static readonly Color SidebarText = Color.FromArgb(68, 68, 68);
        public static readonly Color Accent = Color.FromArgb(0, 168, 142);
        public static readonly Color AccentDark = Color.FromArgb(0, 143, 121);
        public static readonly Color Bg = Color.FromArgb(243, 243, 243);
        public static readonly Color Card = Color.White;
        public static readonly Color Text = Color.FromArgb(29, 29, 27);
        public static readonly Color SubText = Color.FromArgb(110, 110, 110);
        public static readonly Color Border = Color.FromArgb(228, 228, 228);
        public static readonly Color Secondary = Color.FromArgb(234, 234, 234);

        public static readonly Color Ok = Color.FromArgb(0, 168, 142);
        public static readonly Color Low = Color.FromArgb(124, 186, 0);
        public static readonly Color Warn = Color.FromArgb(245, 156, 0);
        public static readonly Color Danger = Color.FromArgb(229, 56, 59);
        public static readonly Color Idle = Color.FromArgb(160, 160, 160);

        public const string FontName = "Microsoft YaHei UI";

        public static float Dpi { get; private set; } = 96f;
        public static float K => Dpi / 96f;

        public static void InitDpi()
        {
            var env = Environment.GetEnvironmentVariable("GPTDC_DPI"); // for screenshots at other scales
            if (float.TryParse(env, out float forced) && forced >= 72) { Dpi = forced; return; }
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) Dpi = g.DpiX; } catch { Dpi = 96f; }
        }

        public static int S(float v) => (int)Math.Round(v * K);
        public static float Sf(float v) => v * K;
        public static Size Sz(int w, int h) => new Size(S(w), S(h));
        public static Point Pt(int x, int y) => new Point(S(x), S(y));
        public static Padding Pad(int l, int t, int r, int b) => new Padding(S(l), S(t), S(r), S(b));

        /// <summary>Font in points, converted to pixels with our own DPI (so it matches S()).</summary>
        public static Font F(float pt, FontStyle st = FontStyle.Regular) => new Font(FontName, pt * Dpi / 72f, st, GraphicsUnit.Pixel);
        public static Font Mono(float pt) => new Font("Consolas", pt * Dpi / 72f, FontStyle.Regular, GraphicsUnit.Pixel);

        /// <summary>Height a single line of text needs in this font (GDI metrics, includes CJK line gap).</summary>
        public static int LineH(Font f) => TextRenderer.MeasureText("国Ag", f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Height;

        public static Color LevelColor(RiskLevel r)
        {
            switch (r)
            {
                case RiskLevel.VeryLow: return Ok;
                case RiskLevel.Low: return Low;
                case RiskLevel.Medium: return Warn;
                case RiskLevel.High: return Danger;
                default: return Idle;
            }
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1f, radius * 2);
            if (radius <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Lighten(Color c, float amt) =>
            Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * amt), (int)(c.G + (255 - c.G) * amt), (int)(c.B + (255 - c.B) * amt));
        public static Color Darken(Color c, float amt) =>
            Color.FromArgb(c.A, (int)(c.R * (1 - amt)), (int)(c.G * (1 - amt)), (int)(c.B * (1 - amt)));

        /// <summary>Shield outline centred in a box.</summary>
        public static GraphicsPath Shield(float cx, float cy, float w, float h)
        {
            float x0 = cx - w / 2, y0 = cy - h / 2;
            var p = new GraphicsPath();
            p.AddLine(cx, y0, x0 + w, y0 + h * 0.16f);
            p.AddLine(x0 + w, y0 + h * 0.16f, x0 + w, y0 + h * 0.48f);
            p.AddBezier(x0 + w, y0 + h * 0.48f, x0 + w, y0 + h * 0.78f, cx + w * 0.22f, y0 + h * 0.92f, cx, y0 + h);
            p.AddBezier(cx, y0 + h, cx - w * 0.22f, y0 + h * 0.92f, x0, y0 + h * 0.78f, x0, y0 + h * 0.48f);
            p.AddLine(x0, y0 + h * 0.48f, x0, y0 + h * 0.16f);
            p.CloseFigure();
            return p;
        }

        public static void DrawShieldLogo(Graphics g, RectangleF box)
        {
            float cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2, s = Math.Min(box.Width, box.Height);
            using (var path = Shield(cx, cy, s * 0.80f, s * 0.96f))
            using (var br = new LinearGradientBrush(box, Lighten(Accent, 0.25f), AccentDark, 90f))
                g.FillPath(br, path);
            using (var pen = new Pen(Color.White, s * 0.10f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(cx - s * 0.18f, cy), new PointF(cx - s * 0.04f, cy + s * 0.14f), new PointF(cx + s * 0.20f, cy - s * 0.13f) });
        }

        public static Icon MakeAppIcon(int size = 64)
        {
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    DrawShieldLogo(g, new RectangleF(0, 0, size, size));
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
    }

    public enum BadgeMode { Idle, Scanning, Ok, Low, Warn, Danger, Unknown }

    /// <summary>Big round status badge with a shield and glyph; animates while scanning. Purely proportional.</summary>
    sealed class StatusBadge : Control
    {
        BadgeMode _mode = BadgeMode.Idle;
        float _angle, _pulse;
        readonly Timer _timer = new Timer { Interval = 30 };

        public StatusBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            _timer.Tick += (s, e) => { _angle = (_angle + 4f) % 360f; _pulse = (_pulse + 0.03f) % 1f; Invalidate(); };
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public BadgeMode Mode
        {
            get => _mode;
            set { _mode = value; _timer.Enabled = value == BadgeMode.Scanning; Invalidate(); }
        }

        public Color ModeColor
        {
            get
            {
                switch (_mode)
                {
                    case BadgeMode.Ok: return Theme.Ok;
                    case BadgeMode.Low: return Theme.Low;
                    case BadgeMode.Warn: return Theme.Warn;
                    case BadgeMode.Danger: return Theme.Danger;
                    case BadgeMode.Scanning: return Theme.Accent;
                    default: return Theme.Idle;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            Theme.Smooth(g);
            float d = Math.Min(ClientSize.Width, ClientSize.Height) - 2;
            float cx = ClientSize.Width / 2f, cy = ClientSize.Height / 2f;
            Color c = ModeColor;

            float pulse = _mode == BadgeMode.Scanning ? (float)(Math.Sin(_pulse * Math.PI * 2) * 0.5 + 0.5) : 0.5f;
            using (var b = new SolidBrush(Color.FromArgb((int)(18 + 14 * pulse), c)))
                g.FillEllipse(b, cx - d / 2, cy - d / 2, d, d);
            float d2 = d * 0.86f;
            using (var b = new SolidBrush(Color.FromArgb(36, c)))
                g.FillEllipse(b, cx - d2 / 2, cy - d2 / 2, d2, d2);

            float d3 = d * 0.70f;
            var disc = new RectangleF(cx - d3 / 2, cy - d3 / 2, d3, d3);
            using (var br = new LinearGradientBrush(disc, Theme.Lighten(c, 0.22f), Theme.Darken(c, 0.12f), 60f))
                g.FillEllipse(br, disc);

            if (_mode == BadgeMode.Scanning)
            {
                float d4 = d * 0.78f;
                using (var pen = new Pen(Color.FromArgb(200, c), d * 0.022f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, cx - d4 / 2, cy - d4 / 2, d4, d4, _angle, 90);
                using (var pen = new Pen(Color.FromArgb(110, c), d * 0.014f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, cx - d4 / 2, cy - d4 / 2, d4, d4, _angle + 180, 50);
            }

            float sw = d3 * 0.48f, sh = d3 * 0.56f;
            using (var path = Theme.Shield(cx, cy + d3 * 0.01f, sw, sh))
            using (var b = new SolidBrush(Color.White))
                g.FillPath(b, path);

            float u = sw;
            using (var pen = new Pen(c, d3 * 0.06f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var fill = new SolidBrush(c))
            {
                switch (_mode)
                {
                    case BadgeMode.Ok:
                    case BadgeMode.Low:
                        g.DrawLines(pen, new[] { new PointF(cx - u * 0.24f, cy + u * 0.02f), new PointF(cx - u * 0.05f, cy + u * 0.2f), new PointF(cx + u * 0.26f, cy - u * 0.16f) });
                        break;
                    case BadgeMode.Warn:
                        g.DrawLine(pen, cx, cy - u * 0.26f, cx, cy + u * 0.06f);
                        g.FillEllipse(fill, cx - u * 0.06f, cy + u * 0.17f, u * 0.12f, u * 0.12f);
                        break;
                    case BadgeMode.Danger:
                        g.DrawLine(pen, cx - u * 0.18f, cy - u * 0.18f, cx + u * 0.18f, cy + u * 0.18f);
                        g.DrawLine(pen, cx + u * 0.18f, cy - u * 0.18f, cx - u * 0.18f, cy + u * 0.18f);
                        break;
                    case BadgeMode.Scanning:
                        for (int i = 0; i < 3; i++)
                        {
                            float a = (float)(0.35 + 0.65 * Math.Max(0, Math.Sin((_pulse - i * 0.15) * Math.PI * 2)));
                            using (var dot = new SolidBrush(Color.FromArgb((int)(255 * a), c)))
                                g.FillEllipse(dot, cx - u * 0.27f + i * u * 0.2f, cy - u * 0.06f, u * 0.13f, u * 0.13f);
                        }
                        break;
                    default:
                        // question mark drawn as strokes (no font dependency)
                        using (var gp = new GraphicsPath())
                        {
                            gp.AddArc(cx - u * 0.14f, cy - u * 0.30f, u * 0.28f, u * 0.26f, 180, 270);
                            g.DrawPath(pen, gp);
                        }
                        g.DrawLine(pen, cx, cy - u * 0.04f, cx, cy + u * 0.06f);
                        g.FillEllipse(fill, cx - u * 0.055f, cy + u * 0.17f, u * 0.11f, u * 0.11f);
                        break;
                }
            }
        }

        protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Rounded flat button. Primary = green fill; Outline = grey secondary button.</summary>
    sealed class FlatButton : Control
    {
        bool _hover, _down;
        public Color Fill = Theme.Accent;
        public bool Outline;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Font = Theme.F(10f, FontStyle.Bold);
            Size = Theme.Sz(150, 40);
        }

        /// <summary>Make the button wide enough for its text.</summary>
        public FlatButton FitText(int minWidth96, int padding96 = 24)
        {
            int w = TextRenderer.MeasureText(Text, Font).Width + Theme.S(padding96) * 2;
            Width = Math.Max(Theme.S(minWidth96), w);
            return this;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Card);
            Theme.Smooth(g);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            Color fill;
            if (Outline)
            {
                fill = _down ? Theme.Darken(Theme.Secondary, 0.1f) : _hover && Enabled ? Theme.Darken(Theme.Secondary, 0.05f) : Theme.Secondary;
            }
            else
            {
                Color baseC = Enabled ? Fill : Theme.Lighten(Theme.Idle, 0.3f);
                fill = _down ? Theme.Darken(baseC, 0.15f) : _hover && Enabled ? Theme.Lighten(baseC, 0.1f) : baseC;
            }
            using (var path = Theme.Round(r, Theme.Sf(4)))
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            Color fg = Outline ? (Enabled ? Theme.Text : Theme.Idle) : Color.White;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    public enum NavIcon { Home, History, Log, Settings }

    sealed class NavItem : Control
    {
        bool _hover, _selected;
        public NavIcon Icon;

        public NavItem(string text, NavIcon icon)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Text = text; Icon = icon;
            Font = Theme.F(10.5f);
            Dock = DockStyle.Top; Cursor = Cursors.Hand;
            BackColor = Theme.Sidebar;
            Height = Math.Max(Theme.S(46), Theme.LineH(Font) + Theme.S(20));
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Smooth(g);
            g.Clear(_selected ? Theme.SidebarSel : _hover ? Theme.SidebarHover : Theme.Sidebar);
            if (_selected)
                using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, 0, Theme.S(6), Theme.S(3), Height - Theme.S(12));
            Color fg = _selected ? Theme.AccentDark : Theme.SidebarText;
            float s = Theme.Sf(20), x = Theme.Sf(24), y = (Height - s) / 2f;
            DrawIcon(g, Icon, new RectangleF(x, y, s, s), _selected ? Theme.Accent : Theme.SubText);
            int tx = (int)(x + s + Theme.S(14));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(tx, 0, Width - tx - Theme.S(8), Height), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        public static void DrawIcon(Graphics g, NavIcon icon, RectangleF r, Color c)
        {
            float w = r.Width;
            using (var pen = new Pen(c, Math.Max(1.5f, w * 0.09f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (icon)
                {
                    case NavIcon.Home:
                        using (var p = Theme.Shield(r.X + w / 2, r.Y + w / 2, w * 0.82f, w * 0.96f)) g.DrawPath(pen, p);
                        g.DrawLines(pen, new[] { new PointF(r.X + w * 0.33f, r.Y + w * 0.5f), new PointF(r.X + w * 0.46f, r.Y + w * 0.63f), new PointF(r.X + w * 0.68f, r.Y + w * 0.38f) });
                        break;
                    case NavIcon.History:
                        g.DrawEllipse(pen, r.X + w * 0.05f, r.Y + w * 0.05f, w * 0.9f, w * 0.9f);
                        g.DrawLines(pen, new[] { new PointF(r.X + w / 2, r.Y + w * 0.25f), new PointF(r.X + w / 2, r.Y + w / 2), new PointF(r.X + w * 0.7f, r.Y + w * 0.62f) });
                        break;
                    case NavIcon.Log:
                        using (var path = Theme.Round(new RectangleF(r.X + w * 0.1f, r.Y + w * 0.02f, w * 0.8f, w * 0.96f), w * 0.12f)) g.DrawPath(pen, path);
                        for (int i = 0; i < 3; i++)
                            g.DrawLine(pen, r.X + w * 0.3f, r.Y + w * (0.3f + i * 0.2f), r.X + w * (i == 2 ? 0.55f : 0.7f), r.Y + w * (0.3f + i * 0.2f));
                        break;
                    case NavIcon.Settings:
                        float cx = r.X + w / 2, cy = r.Y + w / 2;
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(pen, cx + (float)Math.Cos(a) * w * 0.32f, cy + (float)Math.Sin(a) * w * 0.32f,
                                            cx + (float)Math.Cos(a) * w * 0.48f, cy + (float)Math.Sin(a) * w * 0.48f);
                        }
                        g.DrawEllipse(pen, cx - w * 0.3f, cy - w * 0.3f, w * 0.6f, w * 0.6f);
                        g.DrawEllipse(pen, cx - w * 0.11f, cy - w * 0.11f, w * 0.22f, w * 0.22f);
                        break;
                }
            }
        }
    }

    /// <summary>White rounded card with a soft shadow.</summary>
    class RoundPanel : Panel
    {
        public RoundPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }

        /// <summary>Space taken by the shadow at the bottom/right; keep child controls out of it.</summary>
        public static int ShadowSize => Theme.S(3);

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Bg);
            Theme.Smooth(g);
            float rad = Theme.Sf(8), sh = ShadowSize;
            for (int i = 3; i >= 1; i--)
            {
                float o = sh * i / 3f;
                using (var sp = Theme.Round(new RectangleF(o * 0.3f, o, Width - o * 0.6f - 1, Height - o - 0.5f), rad + o))
                using (var sb = new SolidBrush(Color.FromArgb(9, 0, 0, 0))) g.FillPath(sb, sp);
            }
            using (var path = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 2f, Height - sh - 1), rad))
            {
                using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(235, 235, 235))) g.DrawPath(p, path);
            }
        }
    }

    /// <summary>Small info card: title, big value, hint. Rows are laid out from real font heights.</summary>
    sealed class InfoCard : RoundPanel
    {
        readonly string _title;
        string _value = "—", _hint = "";
        Color _accent = Theme.Idle;
        readonly Font _fTitle = Theme.F(9.5f), _fValue = Theme.F(15f, FontStyle.Bold), _fHint = Theme.F(8.5f);

        public InfoCard(string title) { _title = title; Height = PreferredCardHeight(); }

        public int PreferredCardHeight() =>
            Theme.S(14) + Theme.LineH(_fTitle) + Theme.S(4) + Theme.LineH(_fValue) + Theme.S(2) + Theme.LineH(_fHint) + Theme.S(14) + ShadowSize;

        public void Set(string value, string hint, Color accent)
        {
            _value = string.IsNullOrEmpty(value) ? "—" : value; _hint = hint ?? ""; _accent = accent; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Smooth(g);
            int pad = Theme.S(16), w = Width - pad * 2 - ShadowSize;
            int y = Theme.S(14);
            int th = Theme.LineH(_fTitle);
            using (var b = new SolidBrush(_accent))
            using (var path = Theme.Round(new RectangleF(pad, y + th * 0.18f, Theme.Sf(4), th * 0.64f), Theme.Sf(2))) g.FillPath(b, path);
            const TextFormatFlags one = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, _title, _fTitle, new Rectangle(pad + Theme.S(10), y, w - Theme.S(10), th), Theme.SubText, one);
            y += th + Theme.S(4);
            int vh = Theme.LineH(_fValue);
            TextRenderer.DrawText(g, _value, _fValue, new Rectangle(pad, y, w, vh), Theme.Text, one);
            y += vh + Theme.S(2);
            TextRenderer.DrawText(g, _hint, _fHint, new Rectangle(pad, y, w, Theme.LineH(_fHint)), Theme.SubText, one);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _fTitle.Dispose(); _fValue.Dispose(); _fHint.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Title-bar glyph button (minimise / close).</summary>
    sealed class CaptionButton : Control
    {
        bool _hover;
        readonly bool _close;
        public CaptionButton(bool close)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            _close = close; Width = Theme.S(46); Dock = DockStyle.Right;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(_hover ? (_close ? Color.FromArgb(232, 17, 35) : Color.FromArgb(225, 225, 225)) : Parent.BackColor);
            Theme.Smooth(g);
            float cx = Width / 2f, cy = Height / 2f, s = Theme.Sf(5);
            using (var p = new Pen(_hover && _close ? Color.White : Theme.SubText, Math.Max(1f, Theme.Sf(1.2f))))
            {
                if (_close) { g.DrawLine(p, cx - s, cy - s, cx + s, cy + s); g.DrawLine(p, cx + s, cy - s, cx - s, cy + s); }
                else g.DrawLine(p, cx - s, cy, cx + s, cy);
            }
        }
    }

    /// <summary>On/off switch.</summary>
    sealed class ToggleSwitch : Control
    {
        bool _checked;
        public event EventHandler CheckedChanged;
        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Size = Theme.Sz(44, 24); Cursor = Cursors.Hand; BackColor = Theme.Card;
        }
        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Checked { get => _checked; set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            Theme.Smooth(g);
            float h = Height - 2, w = Width - 2;
            using (var path = Theme.Round(new RectangleF(1, 1, w, h), h / 2))
            using (var b = new SolidBrush(_checked ? Theme.Accent : Color.FromArgb(200, 200, 200))) g.FillPath(b, path);
            float m = h * 0.14f, d = h - m * 2, x = _checked ? 1 + w - d - m : 1 + m;
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, 1 + m, d, d);
        }
    }

    /// <summary>Table of coloured chips explaining the levels. Columns are measured, rows follow the font height.</summary>
    sealed class LevelLegend : Control
    {
        readonly Font _f = Theme.F(9.5f), _fb = Theme.F(9f, FontStyle.Bold);
        static readonly (Color, string, string, string)[] Rows =
        {
            (Theme.Ok, T("≥5 digits", "≥5 位"), T("e.g. 0x0fffff, 0x20000", "如 0x0fffff、0x20000"), T("Very low risk, normal", "极低风险，正常")),
            (Theme.Low, T("4 digits", "4 位"), "0x1000 ~ 0xffff", T("Low risk, mostly normal", "低风险，基本正常")),
            (Theme.Warn, T("3 digits", "3 位"), "0x100 ~ 0xfff", T("Medium risk, possibly degraded", "中风险，可能降智")),
            (Theme.Danger, T("≤2 digits", "≤2 位"), T("0xff and below", "0xff 及以下"), T("High risk, likely degraded", "高风险，大概率降智")),
        };

        public LevelLegend()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            Height = RowH * Rows.Length;
        }

        int RowH => Theme.LineH(_f) + Theme.S(12);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            Theme.Smooth(g);
            int chipW = 0, exW = 0;
            foreach (var (_, d, ex, _) in Rows)
            {
                chipW = Math.Max(chipW, TextRenderer.MeasureText(d, _fb).Width);
                exW = Math.Max(exW, TextRenderer.MeasureText(ex, _f).Width);
            }
            chipW += Theme.S(14);
            int chipH = Theme.LineH(_fb) + Theme.S(4);
            int col2 = chipW + Theme.S(16), col3 = col2 + exW + Theme.S(24);
            int y = 0, rh = RowH;
            foreach (var (c, digits, example, desc) in Rows)
            {
                var chip = new RectangleF(0, y + (rh - chipH) / 2f, chipW, chipH);
                using (var b = new SolidBrush(c))
                using (var path = Theme.Round(chip, chipH / 2f)) g.FillPath(b, path);
                TextRenderer.DrawText(g, digits, _fb, Rectangle.Round(chip), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g, example, _f, new Rectangle(col2, y, exW + Theme.S(8), rh), Theme.SubText, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                TextRenderer.DrawText(g, desc, _f, new Rectangle(col3, y, Math.Max(0, Width - col3), rh), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                y += rh;
            }
        }
    }
}
