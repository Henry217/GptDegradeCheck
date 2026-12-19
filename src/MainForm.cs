using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using static GptDegradeCheck.Theme;

namespace GptDegradeCheck
{
    /// <summary>Label that grows in height to fit its wrapped text at its current width.</summary>
    sealed class WrapLabel : Label
    {
        public WrapLabel() { AutoSize = false; }
        void Fit()
        {
            if (Width <= 0) return;
            var sz = TextRenderer.MeasureText(Text ?? "", Font, new Size(Math.Max(1, Width - Padding.Horizontal), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int h = sz.Height + Padding.Vertical + S(2);
            if (Height != h) Height = h;
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Fit(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }
        protected override void OnPaddingChanged(EventArgs e) { base.OnPaddingChanged(e); Fit(); }
    }

    public sealed class MainForm : Form
    {
        const string AppName = "GPT 降智检测";

        // ---- shell ----
        readonly Panel _sidebar = new Panel { Dock = DockStyle.Left, BackColor = Theme.Sidebar };
        readonly Panel _content = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        readonly Panel _titleBar = new Panel { Dock = DockStyle.Top, BackColor = Bg };
        readonly Panel _pageHost = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        readonly Label _sideStatus = new Label { Dock = DockStyle.Bottom, ForeColor = SubText, BackColor = Theme.Sidebar, TextAlign = ContentAlignment.BottomLeft };
        readonly List<NavItem> _nav = new List<NavItem>();
        readonly Dictionary<NavItem, Control> _pages = new Dictionary<NavItem, Control>();

        // ---- overview ----
        readonly RoundPanel _hero = new RoundPanel { Dock = DockStyle.Top };
        readonly StatusBadge _badge = new StatusBadge { BackColor = Card };
        readonly Label _headline = new Label { AutoSize = false, Font = F(20f, FontStyle.Bold), ForeColor = Theme.Text, BackColor = Card, AutoEllipsis = true };
        readonly WrapLabel _subline = new WrapLabel { Font = F(10.5f), ForeColor = SubText, BackColor = Card };
        readonly FlatButton _primary = new FlatButton { Text = "开始检测" };
        readonly FlatButton _probe = new FlatButton { Text = "主动检测", Outline = true, Enabled = false };
        readonly Label _connLine = new Label { AutoSize = false, Font = F(9f), ForeColor = SubText, BackColor = Card, AutoEllipsis = true };
        readonly InfoCard _cDiff = new InfoCard("PoW 难度值");
        readonly InfoCard _cDigits = new InfoCard("有效位数");
        readonly InfoCard _cPersona = new InfoCard("账户类型");
        readonly InfoCard _cTime = new InfoCard("最近检测");

        // ---- history / log ----
        readonly ListView _history = new ListView { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HideSelection = false };
        readonly TextBox _log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Color.FromArgb(60, 60, 60) };

        // ---- settings ----
        readonly ComboBox _install = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly ToggleSwitch _tCdp = new ToggleSwitch { Checked = true };
        readonly ToggleSwitch _tProxy = new ToggleSwitch { Checked = true };
        readonly NumericUpDown _cdpPort = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = 9229, BorderStyle = BorderStyle.FixedSingle };
        readonly NumericUpDown _proxyPort = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = 18889, BorderStyle = BorderStyle.FixedSingle };
        readonly TextBox _upstream = new TextBox { BorderStyle = BorderStyle.FixedSingle };

        CdpMonitor _monitor;
        ProxyCapture _proxy;
        Action _wv2Cleanup;
        bool _running;
        string _lastSeed; DateTime _lastSeedAt;

        public MainForm()
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;   // we scale everything ourselves via Theme.S / Theme.F
            Text = AppName;
            Font = F(9.5f);
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Bg;
            StartPosition = FormStartPosition.CenterScreen;
            var work = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(S(980), work.Width - S(20)), Math.Min(S(660), work.Height - S(20)));
            try { Icon = MakeAppIcon(64); } catch { }

            _log.Font = Mono(9.5f);
            _history.Font = F(9.5f);

            BuildSidebar();
            BuildTitleBar();
            _pageHost.Padding = Pad(28, 0, 28, 20);
            _content.Controls.Add(_pageHost);
            _content.Controls.Add(_titleBar);
            Controls.Add(_content);
            Controls.Add(_sidebar);

            AddNav("安全概览", NavIcon.Home, BuildOverview());
            AddNav("检测记录", NavIcon.History, BuildHistory());
            AddNav("运行日志", NavIcon.Log, BuildLog());
            AddNav("设置", NavIcon.Settings, BuildSettings());
            foreach (var n in Enumerable.Reverse(_nav)) _sidebar.Controls.Add(n);   // last added docks top-most
            _sidebar.Controls.Add(BuildLogo());
            _sidebar.Controls.Add(_sideStatus);
            Select(_nav[0]);

            SetIdle();
            ResumeLayout(true);

            Shown += async (s, e) => await InitAsync();
            FormClosing += (s, e) => StopAll();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ cp.Style |= 0x20000; /* WS_MINIMIZEBOX */ return cp; }
        }

        // ================= layout =================

        Control BuildLogo()
        {
            var fTitle = F(13f, FontStyle.Bold);
            var fSub = F(8.5f);
            int th = LineH(fTitle), sh = LineH(fSub);
            var logo = new Panel { Dock = DockStyle.Top, Height = S(22) + th + sh + S(22), BackColor = Theme.Sidebar };
            logo.Paint += (s, e) =>
            {
                var g = e.Graphics;
                Smooth(g);
                int top = S(22);
                float box = th + sh;
                DrawShieldLogo(g, new RectangleF(S(22), top, box * 0.86f, box));
                int tx = S(22) + (int)(box * 0.86f) + S(12);
                TextRenderer.DrawText(g, AppName, fTitle, new Rectangle(tx, top, logo.Width - tx - S(6), th), Theme.Text, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, "ChatGPT 桌面版风控检测", fSub, new Rectangle(tx, top + th, logo.Width - tx - S(6), sh), SubText, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            };
            HookDrag(logo);
            return logo;
        }

        void BuildSidebar()
        {
            _sidebar.Width = S(210);
            _sidebar.Padding = new Padding(0, 0, 1, 0);
            _sideStatus.Padding = Pad(22, 0, 8, 16);
            _sideStatus.Height = LineH(Font) * 2 + S(28);
            HookDrag(_sidebar);
            _sidebar.Paint += (s, e) => { using (var p = new Pen(Border)) e.Graphics.DrawLine(p, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height); };
        }

        void BuildTitleBar()
        {
            _titleBar.Height = S(34);
            var close = new CaptionButton(true);
            var min = new CaptionButton(false);
            close.Click += (s, e) => Close();
            min.Click += (s, e) => WindowState = FormWindowState.Minimized;
            _titleBar.Controls.Add(min);
            _titleBar.Controls.Add(close);
            HookDrag(_titleBar);
        }

        void AddNav(string text, NavIcon icon, Control page)
        {
            var n = new NavItem(text, icon);
            n.Click += (s, e) => Select(n);
            _nav.Add(n);
            _pages[n] = page;
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _pageHost.Controls.Add(page);
        }

        void Select(NavItem item)
        {
            foreach (var n in _nav) { n.Selected = n == item; _pages[n].Visible = n == item; }
        }

        static Label PageTitle(string text)
        {
            var f = F(15f, FontStyle.Bold);
            return new Label { Text = text, Dock = DockStyle.Top, Height = LineH(f) + S(14), Font = f, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(0, 0, 0, S(2)) };
        }

        static Panel Gap(int h) => new Panel { Dock = DockStyle.Top, Height = S(h), BackColor = Bg };

        Control BuildOverview()
        {
            var page = new Panel { BackColor = Bg, AutoScroll = true };

            _primary.FitText(150); _primary.Height = S(40);
            _probe.FitText(120); _probe.Height = S(40);
            _hero.Controls.AddRange(new Control[] { _badge, _headline, _subline, _primary, _probe, _connLine });
            _hero.Resize += (s, e) => LayoutHero();
            _primary.Click += async (s, e) => { if (_running) StopAll(true); else await StartAsync(); };
            _probe.Click += async (s, e) =>
            {
                if (_monitor == null) { AppendLog("主动检测需要开启“调试端口”抓包方式。"); return; }
                _probe.Enabled = false;
                try { await _monitor.ActiveProbeAsync(); } finally { _probe.Enabled = _running && _monitor != null; }
            };

            int cardH = _cDiff.PreferredCardHeight();
            var cards = new TableLayoutPanel { Dock = DockStyle.Top, Height = cardH, ColumnCount = 4, RowCount = 1, BackColor = Bg, Margin = Padding.Empty, Padding = Padding.Empty };
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            int k = 0;
            foreach (var c in new[] { _cDiff, _cDigits, _cPersona, _cTime })
            {
                c.Dock = DockStyle.Fill;
                c.Margin = new Padding(k == 0 ? 0 : S(6), 0, k == 3 ? 0 : S(6), 0);
                cards.Controls.Add(c, k++, 0);
            }

            var note = new WrapLabel
            {
                Dock = DockStyle.Top, ForeColor = SubText, Font = F(8.5f), Padding = Pad(2, 12, 0, 0),
                Text = "判定依据：chat-requirements 返回的 proofofwork.difficulty 去掉 0x 和前导 0 后剩下的位数。位数越少，PoW 越难，账号 / IP 风控越严。社区经验规则，仅供参考。",
            };

            // Dock=Top stacks in reverse order of adding
            page.Controls.Add(note);
            page.Controls.Add(cards);
            page.Controls.Add(Gap(14));
            page.Controls.Add(_hero);
            page.Controls.Add(PageTitle("安全概览"));
            return page;
        }

        /// <summary>Lay out the hero card from real text sizes (called on resize and whenever its text changes).</summary>
        void LayoutHero()
        {
            if (_hero.Width <= 0) return;
            int pad = S(28), sh = RoundPanel.ShadowSize;
            int badge = S(210);
            int x = pad + badge + S(32);
            int w = Math.Max(S(160), _hero.Width - x - pad - sh);

            int hh = LineH(_headline.Font);
            _headline.SetBounds(x, 0, w, hh);
            _subline.Width = w;                       // WrapLabel computes its own height
            int bh = _primary.Height, ch = LineH(_connLine.Font);
            int block = hh + S(8) + _subline.Height + S(20) + bh + S(12) + ch;
            int inner = Math.Max(badge, block);
            int heroH = inner + pad * 2 + sh;
            if (_hero.Height != heroH) _hero.Height = heroH;

            int y = pad + (inner - block) / 2;
            _headline.Top = y; y += hh + S(8);
            _subline.Location = new Point(x, y); y += _subline.Height + S(20);
            _primary.Location = new Point(x, y);
            _probe.Location = new Point(x + _primary.Width + S(12), y); y += bh + S(12);
            _connLine.SetBounds(x, y, w, ch);
            _badge.SetBounds(pad - S(8), pad + (inner - badge) / 2, badge, badge);
        }

        Control BuildHistory()
        {
            var page = new Panel { BackColor = Bg };
            var card = new RoundPanel { Dock = DockStyle.Fill, Padding = Pad(12, 12, 12, 12) };
            card.Padding = new Padding(card.Padding.Left, card.Padding.Top, card.Padding.Right + RoundPanel.ShadowSize, card.Padding.Bottom + RoundPanel.ShadowSize);
            foreach (var (name, width) in new[] { ("时间", 80), ("风险等级", 80), ("difficulty", 100), ("位数", 50), ("账户类型", 140), ("来源", 80), ("接口", 320) })
                _history.Columns.Add(name, S(width));
            card.Controls.Add(_history);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, BackColor = Bg, Padding = Pad(0, 12, 0, 0), WrapContents = false };
            var openCsv = new FlatButton { Text = "打开 CSV 记录", Outline = true }.FitText(120, 18);
            var clear = new FlatButton { Text = "清空列表", Outline = true }.FitText(100, 18);
            openCsv.Height = clear.Height = S(36);
            openCsv.Margin = new Padding(0, 0, S(10), 0); clear.Margin = Padding.Empty;
            openCsv.Click += (s, e) =>
            {
                var p = CsvPath();
                if (File.Exists(p)) Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
                else MessageBox.Show(this, "还没有检测记录。", AppName);
            };
            clear.Click += (s, e) => _history.Items.Clear();
            bar.Controls.Add(openCsv);
            bar.Controls.Add(clear);

            page.Controls.Add(card);
            page.Controls.Add(bar);
            page.Controls.Add(PageTitle("检测记录"));
            return page;
        }

        Control BuildLog()
        {
            var page = new Panel { BackColor = Bg };
            var card = new RoundPanel { Dock = DockStyle.Fill };
            card.Padding = new Padding(S(14), S(12), S(14) + RoundPanel.ShadowSize, S(12) + RoundPanel.ShadowSize);
            card.Controls.Add(_log);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, BackColor = Bg, Padding = Pad(0, 12, 0, 0), WrapContents = false };
            var copy = new FlatButton { Text = "复制全部日志", Outline = true }.FitText(120, 18);
            copy.Height = S(36); copy.Margin = Padding.Empty;
            copy.Click += (s, e) => { if (_log.TextLength > 0) Clipboard.SetText(_log.Text); };
            bar.Controls.Add(copy);
            page.Controls.Add(card);
            page.Controls.Add(bar);
            page.Controls.Add(PageTitle("运行日志"));
            return page;
        }

        Control BuildSettings()
        {
            var page = new Panel { BackColor = Bg, AutoScroll = true };

            // --- options card: a 2-column table; every row sizes itself from its content ---
            var card = new RoundPanel { Dock = DockStyle.Top };
            card.Padding = new Padding(S(24), S(16), S(24) + RoundPanel.ShadowSize, S(16) + RoundPanel.ShadowSize);
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, BackColor = Card };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            Label RowLabel(string t) => new Label { Text = t, AutoSize = true, ForeColor = Theme.Text, BackColor = Card, Anchor = AnchorStyles.Left, Margin = new Padding(0, S(10), S(24), S(10)) };
            Label Inline(string t) => new Label { Text = t, AutoSize = true, ForeColor = Theme.Text, BackColor = Card, Anchor = AnchorStyles.Left, Margin = new Padding(S(8), S(4), S(24), S(4)) };
            FlowLayoutPanel Row(params Control[] cs)
            {
                var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Card, Margin = new Padding(0, S(6), 0, S(6)), Anchor = AnchorStyles.Left };
                foreach (var c in cs) { if (c.Margin == new Padding(3)) c.Margin = new Padding(0, 0, S(10), 0); c.Anchor = AnchorStyles.Left; f.Controls.Add(c); }
                return f;
            }
            void AddRow(string label, Control content)
            {
                int r = table.RowCount++;
                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                table.Controls.Add(RowLabel(label), 0, r);
                table.Controls.Add(content, 1, r);
            }
            Control Hint(string t)
            {
                var l = new Label { Text = t, AutoSize = true, ForeColor = SubText, BackColor = Card, Font = F(8.5f), Margin = new Padding(0, 0, 0, S(6)), MaximumSize = new Size(S(560), 0) };
                return l;
            }
            FlatButton Small(string t) { var b = new FlatButton { Text = t, Outline = true, Font = F(9.5f) }.FitText(70, 14); b.Height = _install.PreferredHeight + S(4); return b; }

            _install.Font = F(9.5f); _install.Width = S(330);
            var browse = Small("浏览…");
            var rescan = Small("重新查找");
            browse.Click += (s, e) => BrowseExe();
            rescan.Click += async (s, e) => await LoadInstallsAsync();
            AddRow("ChatGPT 程序", Row(_install, browse, rescan));

            _tCdp.Margin = new Padding(0, S(4), 0, S(4)); _tProxy.Margin = new Padding(0, S(4), 0, S(4));
            AddRow("抓包方式", Row(_tCdp, Inline("调试端口"), _tProxy, Inline("本地代理（兼容 Clash）")));
            _tCdp.CheckedChanged += (s, e) => { if (!_tCdp.Checked && !_tProxy.Checked) _tProxy.Checked = true; };
            _tProxy.CheckedChanged += (s, e) => { if (!_tCdp.Checked && !_tProxy.Checked) _tCdp.Checked = true; };

            _cdpPort.Font = _proxyPort.Font = F(9.5f);
            _cdpPort.Width = _proxyPort.Width = S(90);
            var lp = Inline("本地代理端口"); lp.Margin = new Padding(S(20), S(4), S(10), S(4));
            AddRow("端口", Row(new Label { Text = "调试端口", AutoSize = true, BackColor = Card, Margin = new Padding(0, S(4), S(10), S(4)) }, _cdpPort, lp, _proxyPort));

            _upstream.Font = F(9.5f); _upstream.Width = S(230);
            var detect = Small("读取系统代理");
            detect.Click += (s, e) => { _upstream.Text = ProxyCapture.DetectSystemProxy() ?? ""; AppendLog("系统代理：" + (string.IsNullOrEmpty(_upstream.Text) ? "未开启" : _upstream.Text)); };
            AddRow("上游代理", Row(_upstream, detect));
            int r0 = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(Hint("Clash / v2rayN 的 HTTP 代理端口，如 127.0.0.1:7890。TUN 模式可留空。"), 1, r0);

            var attach = Small("仅连接已运行的实例");
            attach.Click += async (s, e) => { Select(_nav[0]); await AttachOnlyAsync(); };
            AddRow("其他", Row(attach));
            int r1 = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(Hint("ChatGPT 已带调试端口运行时使用，不会重启它。"), 1, r1);
            card.Controls.Add(table);
            // size the card from the table explicitly (panel AutoSize is unreliable with wrapped labels)
            table.SizeChanged += (s, e) => card.Height = table.Height + card.Padding.Vertical;

            // --- legend card ---
            var rules = new RoundPanel { Dock = DockStyle.Top };
            rules.Padding = new Padding(S(24), S(16), S(24) + RoundPanel.ShadowSize, S(14) + RoundPanel.ShadowSize);
            var legend = new LevelLegend { Dock = DockStyle.Top };
            var rulesTitle = new Label { Text = "风险等级说明", Dock = DockStyle.Top, AutoSize = false, Font = F(11f, FontStyle.Bold), ForeColor = Theme.Text, BackColor = Card };
            rulesTitle.Height = LineH(rulesTitle.Font) + S(10);
            rules.Controls.Add(legend);
            rules.Controls.Add(rulesTitle);
            rules.Height = rulesTitle.Height + legend.Height + rules.Padding.Vertical;

            page.Controls.Add(Gap(8));
            page.Controls.Add(rules);
            page.Controls.Add(Gap(14));
            page.Controls.Add(card);
            page.Controls.Add(PageTitle("设置"));
            return page;
        }

        // ================= window drag =================

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        void HookDrag(Control c)
        {
            c.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                try { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); } catch { }
            };
        }

        // ================= status presentation =================

        void SetHero(string headline, string sub, Color? headColor = null)
        {
            _headline.Text = headline;
            _headline.ForeColor = headColor ?? Theme.Text;
            _subline.Text = sub;
            LayoutHero();
        }

        void SetIdle()
        {
            _badge.Mode = BadgeMode.Idle;
            SetHero("尚未检测", "点击“开始检测”，程序会以监听模式重新启动 ChatGPT。然后在 ChatGPT 里发送任意一条消息，即可完成检测。");
            _primary.Text = "开始检测"; _primary.Outline = false; _primary.Invalidate();
            _probe.Enabled = false;
            _connLine.Text = "● 未连接";
            _connLine.ForeColor = Idle;
            UpdateSideStatus("未连接");
        }

        void SetScanning(string sub)
        {
            if (_badge.Mode == BadgeMode.Idle || _badge.Mode == BadgeMode.Scanning)
            {
                _badge.Mode = BadgeMode.Scanning;
                SetHero("正在监听…", sub ?? "现在去 ChatGPT 里发送一条消息（或新建对话），检测结果会自动显示在这里。");
            }
            _primary.Text = "停止监听"; _primary.Outline = true;
            _primary.Invalidate();
        }

        void UpdateConn()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(UpdateConn)); return; }
            if (!_running) return;
            var parts = new List<string>();
            if (_monitor != null) parts.Add(_monitor.SessionCount > 0 ? $"调试端口已附加 {_monitor.SessionCount} 个页面" : "调试端口等待连接");
            if (_proxy != null) parts.Add($"本地代理 {_proxy.Port}" + (_proxy.UpstreamHost != null ? $" → {_proxy.UpstreamHost}:{_proxy.UpstreamPort}" : "（直连）"));
            _connLine.Text = "● " + string.Join("   ", parts);
            bool ok = (_monitor?.SessionCount ?? 0) > 0 || _proxy != null;
            _connLine.ForeColor = ok ? Accent : Warn;
            _probe.Enabled = (_monitor?.SessionCount ?? 0) > 0;
            UpdateSideStatus(ok ? "监听中" : "等待 ChatGPT…");
        }

        void UpdateSideStatus(string s) => _sideStatus.Text = "引擎状态\r\n" + s;

        void ShowResult(PowResult r)
        {
            var level = Risk.Evaluate(r.Difficulty, out int digits);
            var c = LevelColor(level);
            var hc = Darken(c, 0.1f);
            switch (level)
            {
                case RiskLevel.VeryLow: _badge.Mode = BadgeMode.Ok; SetHero("状态正常，未降智", "PoW 难度很低，账号 / IP 的风控等级正常，ChatGPT 应当使用完整能力的模型。", hc); break;
                case RiskLevel.Low: _badge.Mode = BadgeMode.Low; SetHero("基本正常", "PoW 难度略有提高，目前影响不大。建议过一段时间再检测一次。", hc); break;
                case RiskLevel.Medium: _badge.Mode = BadgeMode.Warn; SetHero("存在降智风险", "PoW 难度偏高，可能被分配到较弱的模型。建议更换 IP / 节点后重新检测。", hc); break;
                case RiskLevel.High: _badge.Mode = BadgeMode.Danger; SetHero("高风险，大概率已降智", "PoW 难度极高，账号 / IP 处于严格风控。建议更换干净的 IP / 节点，避免使用共享代理。", hc); break;
                default:
                    _badge.Mode = BadgeMode.Unknown;
                    SetHero("无法判断", r.Required == false ? "本次请求没有要求 PoW（required = false），无法据此判断。再发一条消息试试。" : "返回的 difficulty 无法识别，详情见“运行日志”。");
                    break;
            }
            _cDiff.Set(r.Difficulty, r.Required == true ? "需要 PoW" : r.Required == false ? "不需要 PoW" : "", c);
            _cDigits.Set(digits < 0 ? "—" : digits + " 位", Risk.Describe(level).Split('：')[0], c);
            _cPersona.Set(PersonaName(r.Persona), r.Persona ?? "", Accent);
            _cTime.Set(r.Time.ToString("HH:mm:ss"), "来源：" + r.Source, Accent);
        }

        static string PersonaName(string p)
        {
            if (string.IsNullOrEmpty(p)) return "—";
            if (p.Contains("paid") || p.Contains("plus") || p.Contains("pro")) return "付费账户";
            if (p.Contains("free")) return "免费账户";
            if (p.Contains("anon") || p.Contains("logged-out") || p.Contains("noauth")) return "未登录";
            return p;
        }

        // ================= logic =================

        void AppendLog(string s)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(AppendLog), s); } catch { } return; }
            _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {s}\r\n");
        }

        async Task InitAsync()
        {
            var sys = ProxyCapture.DetectSystemProxy();
            _upstream.Text = sys ?? "";
            AppendLog("系统代理：" + (sys ?? "未开启（如使用 Clash TUN 模式可留空）"));
            await LoadInstallsAsync();
            // UI preview hooks (used for screenshots during development)
            var demo = Environment.GetEnvironmentVariable("GPTDC_DEMO");
            if (!string.IsNullOrEmpty(demo))
            {
                foreach (var d in new[] { "0x0fffff", "0x003a1", "0x0001f", demo })
                    OnResult(new PowResult { Difficulty = d, Required = true, Persona = "chatgpt-paid", Seed = d, Source = "本地代理", Url = "https://chatgpt.com/backend-api/sentinel/chat-requirements" });
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("GPTDC_PAGE"), out int pg) && pg >= 0 && pg < _nav.Count) Select(_nav[pg]);
            if (Environment.GetEnvironmentVariable("GPTDC_SCAN") == "1") { _running = true; SetScanning(null); }
        }

        async Task LoadInstallsAsync()
        {
            AppendLog("正在查找 ChatGPT 桌面版…");
            var list = await Task.Run(() => ChatGptLauncher.FindInstalls(AppendLog));
            _install.Items.Clear();
            foreach (var i in list) _install.Items.Add(i);
            if (list.Count > 0)
            {
                _install.SelectedIndex = 0;
                foreach (var i in list) AppendLog($"找到：{i.Display}（技术架构：{ChatGptLauncher.DetectTech(i)}）");
            }
            else AppendLog("没有自动找到 ChatGPT，请到“设置”页点“浏览…”手动选择 ChatGPT.exe。");
        }

        void BrowseExe()
        {
            using (var dlg = new OpenFileDialog { Filter = "ChatGPT.exe|*.exe", Title = "选择 ChatGPT.exe" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var inst = new ChatGptInstall { ExePath = dlg.FileName, Display = "手动选择 " + dlg.FileName };
                _install.Items.Add(inst);
                _install.SelectedItem = inst;
                AppendLog($"技术架构：{ChatGptLauncher.DetectTech(inst)}");
            }
        }

        bool UseCdp => _tCdp.Checked;
        bool UseProxy => _tProxy.Checked;

        async Task StartAsync()
        {
            if (!(_install.SelectedItem is ChatGptInstall inst))
            {
                MessageBox.Show(this, "没有找到 ChatGPT，请先在“设置”中选择 ChatGPT.exe。", AppName);
                Select(_nav[3]);
                return;
            }
            int cdpPort = (int)_cdpPort.Value;

            if (ChatGptLauncher.RunningProcesses().Length > 0)
            {
                if (UseCdp && !UseProxy)
                {
                    using (var probe = new CdpMonitor(cdpPort))
                        if (await probe.IsEndpointAliveAsync()) { AppendLog("ChatGPT 已在调试端口上运行，直接连接。"); await AttachOnlyAsync(); return; }
                }
                var r = MessageBox.Show(this, "ChatGPT 正在运行，需要先关闭再以监听模式重新启动。\n（未发送的输入内容可能会丢失）\n\n是否继续？", AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
                if (r != DialogResult.OK) return;
            }

            _running = true;
            _primary.Enabled = false;
            SetScanning("正在启动 ChatGPT…");
            _headline.Text = "正在启动…";
            try
            {
                var args = new List<string>();
                if (UseCdp) { args.Add($"--remote-debugging-port={cdpPort}"); args.Add("--remote-allow-origins=*"); }
                if (UseProxy)
                {
                    _proxy = CreateProxy();
                    args.Add($"--proxy-server=http://127.0.0.1:{_proxy.Port}");
                    args.Add("--ignore-certificate-errors");
                }
                string argLine = string.Join(" ", args);

                await Task.Run(() =>
                {
                    ChatGptLauncher.KillRunning(AppendLog);
                    _wv2Cleanup = ChatGptLauncher.ApplyWebView2Args(Path.GetFileName(inst.ExePath ?? "ChatGPT.exe"), argLine, AppendLog);
                    ChatGptLauncher.Launch(inst, argLine, AppendLog);
                });
                _ = VerifyLaunchAsync(argLine);

                if (UseCdp) await AttachMonitorAsync(25);
                SetScanning(null);
                UpdateConn();
            }
            catch (Exception ex)
            {
                AppendLog("启动失败：" + ex.Message);
                StopAll(true);
                _headline.Text = "启动失败";
                _subline.Text = ex.Message + "\r\n详情见“运行日志”。";
            }
            finally { _primary.Enabled = true; }
        }

        ProxyCapture CreateProxy()
        {
            ProxyCapture p;
            try { p = new ProxyCapture((int)_proxyPort.Value, _upstream.Text); p.Start(); }
            catch (Exception ex)
            {
                AppendLog($"端口 {(int)_proxyPort.Value} 无法使用（{ex.Message}），改用随机端口");
                p = new ProxyCapture(0, _upstream.Text); p.Start();
            }
            p.Log += AppendLog;
            p.Result += OnResult;
            AppendLog($"本地代理 127.0.0.1:{p.Port} → 上游 {(p.UpstreamHost == null ? "直连" : p.UpstreamHost + ":" + p.UpstreamPort)}");
            return p;
        }

        async Task VerifyLaunchAsync(string argLine)
        {
            await Task.Delay(5000);
            var lines = await Task.Run(() => ChatGptLauncher.CommandLines());
            if (lines.Count == 0) { AppendLog("诊断：5 秒后没有发现 ChatGPT.exe 进程。"); }
            else
            {
                bool got = lines.Any(l => l.Contains("--remote-debugging-port") || l.Contains("--proxy-server"));
                AppendLog(got ? "诊断：ChatGPT 进程已带上监听参数。" : "诊断：ChatGPT 进程的命令行里没有监听参数（主进程：" + CdpMonitor.Short(lines[0], 160) + "）。如果是 WebView2 版，参数会通过 WebView2 策略生效。");
            }
            await Task.Delay(15000);
            try { _wv2Cleanup?.Invoke(); _wv2Cleanup = null; } catch { }
        }

        async Task AttachOnlyAsync()
        {
            if (_running) StopAll(true);
            _running = true;
            SetScanning(null);
            await AttachMonitorAsync(3);
            UpdateConn();
        }

        async Task AttachMonitorAsync(int waitSeconds)
        {
            int port = (int)_cdpPort.Value;
            _monitor?.Dispose();
            _monitor = new CdpMonitor(port);
            _monitor.Log += AppendLog;
            _monitor.Result += OnResult;
            _monitor.SessionCountChanged += n => UpdateConn();

            bool alive = false;
            for (int i = 0; i < waitSeconds * 2 && !alive; i++)
            {
                alive = await _monitor.IsEndpointAliveAsync();
                if (!alive) await Task.Delay(500);
            }
            if (!alive)
                AppendLog($"调试端口 {port} 没有响应：这个版本的 ChatGPT 可能不接受远程调试参数。" + (_proxy != null ? "本地代理抓包仍在工作。" : "建议在“设置”里改用“自动”或“仅本地代理”。"));
            else AppendLog($"调试端口 {port} 已就绪。");
            _monitor.Start();
        }

        void StopAll(bool resetUi = false)
        {
            _running = false;
            try { _monitor?.Dispose(); } catch { }
            try { _proxy?.Dispose(); } catch { }
            try { _wv2Cleanup?.Invoke(); } catch { }
            _monitor = null; _proxy = null; _wv2Cleanup = null;
            if (resetUi && !IsDisposed)
            {
                AppendLog("已停止监听。" + (UseProxy ? "（ChatGPT 若是通过本地代理启动的，请重新打开它以恢复正常网络）" : ""));
                var keep = _badge.Mode;
                SetIdle();
                if (keep != BadgeMode.Scanning && keep != BadgeMode.Idle)
                {
                    _badge.Mode = keep;
                    _headline.Text += "";
                }
            }
        }

        void OnResult(PowResult r)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action<PowResult>(OnResult), r); return; }
            // the same response can be seen by both engines / several targets
            if (r.Seed != null && r.Seed == _lastSeed && (DateTime.Now - _lastSeedAt).TotalSeconds < 10) return;
            _lastSeed = r.Seed; _lastSeedAt = DateTime.Now;

            ShowResult(r);
            var level = Risk.Evaluate(r.Difficulty, out int digits);
            var item = new ListViewItem(r.Time.ToString("HH:mm:ss"));
            item.SubItems.Add(Risk.Describe(level).Split('：')[0]);
            item.SubItems.Add(r.Difficulty ?? "");
            item.SubItems.Add(digits < 0 ? "-" : digits.ToString());
            item.SubItems.Add(r.Persona ?? "");
            item.SubItems.Add(r.Source);
            item.SubItems.Add(r.Url);
            item.ForeColor = Theme.Darken(Theme.LevelColor(level), 0.1f);
            _history.Items.Insert(0, item);

            AppendLog($"★ proofofwork：difficulty={r.Difficulty} required={r.Required} persona={r.Persona}（{r.Source}）→ {Risk.Describe(level)}");
            try
            {
                var path = CsvPath();
                if (!File.Exists(path)) File.AppendAllText(path, "time,difficulty,digits,level,required,persona,source,url\r\n", System.Text.Encoding.UTF8);
                File.AppendAllText(path, $"{r.Time:yyyy-MM-dd HH:mm:ss},{r.Difficulty},{digits},{level},{r.Required},{r.Persona},{r.Source},{r.Url}\r\n", System.Text.Encoding.UTF8);
            }
            catch { }
        }

        static string CsvPath() => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "history.csv");
    }
}
