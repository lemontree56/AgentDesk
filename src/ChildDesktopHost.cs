using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("智境桌面 — 显示宿主")]
[assembly: AssemblyDescription("智境桌面 (AgentDesk) — Windows 子会话虚拟桌面渲染与控制宿主")]
[assembly: AssemblyProduct("智境桌面")]
[assembly: AssemblyVersion("2.1.0.0")]

namespace ChildDesktopHost
{
    [ComImport]
    [Guid("302D8188-0052-4807-806A-362B628F9AC5")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMsRdpExtendedSettings
    {
        void set_Property([In, MarshalAs(UnmanagedType.BStr)] string propertyName, [In, MarshalAs(UnmanagedType.Struct)] ref object value);
        [return: MarshalAs(UnmanagedType.Struct)] object get_Property([In, MarshalAs(UnmanagedType.BStr)] string propertyName);
    }

    [ComImport]
    [Guid("4606850E-76A7-4E28-A47E-C7174F619351")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMsRdpInputSink
    {
        [PreserveSig] int AddTouchInput([In] uint contactId, [In] uint eventType, [In] uint x, [In] uint y);
        [PreserveSig] int BeginTouchFrame();
        [PreserveSig] int EndTouchFrame();
        [PreserveSig] int SendKeyboardEvent([In] int codeType, [In] ushort keycode, [In, MarshalAs(UnmanagedType.VariantBool)] bool vbKeyUp, [In, MarshalAs(UnmanagedType.VariantBool)] bool vbRepeat, [In, MarshalAs(UnmanagedType.VariantBool)] bool vbExtended);
        [PreserveSig] int SendMouseButtonEvent([In] int buttonType, [In, MarshalAs(UnmanagedType.VariantBool)] bool vbButtonDown, [In] uint xPos, [In] uint yPos);
        [PreserveSig] int SendMouseMoveEvent([In] uint xPos, [In] uint yPos);
        [PreserveSig] int SendMouseWheelEvent([In] ushort wheelRotation);
        [PreserveSig] int SendSyncEvent([In] uint syncFlags);
    }

    [ComImport]
    [Guid("2F079C4C-87B2-4AFD-97AB-20CDB43038AE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMsRdpClientNonScriptable
    {
        void put_ClearTextPassword([In, MarshalAs(UnmanagedType.BStr)] string value);
        void put_PortablePassword([In, MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)] string get_PortablePassword();
        void put_PortableSalt([In, MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)] string get_PortableSalt();
        void put_BinaryPassword([In, MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)] string get_BinaryPassword();
        void put_BinarySalt([In, MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)] string get_BinarySalt();
        void ResetPassword();
        void NotifyRedirectDeviceChange(UIntPtr wParam, IntPtr lParam);
        void SendKeys(int numKeys, IntPtr pbArrayKeyUp, IntPtr plKeyData);
    }

    public sealed class RdpAx : AxHost
    {
        public RdpAx(string clsid) : base(clsid) { }
        public object GetOcxObject() { return GetOcx(); }
    }

    internal sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder { get { return Color.FromArgb(62, 74, 96); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(70, 128, 224); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(46, 62, 92); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(46, 62, 92); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(46, 62, 92); } }
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(30, 36, 48); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(30, 36, 48); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(30, 36, 48); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(30, 36, 48); } }
        public override Color SeparatorDark { get { return Color.FromArgb(54, 65, 86); } }
        public override Color SeparatorLight { get { return Color.FromArgb(54, 65, 86); } }
        public override Color CheckBackground { get { return Color.FromArgb(45, 95, 184); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(58, 114, 214); } }
        public override Color CheckPressedBackground { get { return Color.FromArgb(38, 82, 162); } }
    }

    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(236, 241, 250) : Color.FromArgb(132, 145, 168);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.FromArgb(175, 190, 215);
            base.OnRenderArrow(e);
        }
    }

    internal sealed class ResolutionDialog : Form
    {
        private readonly NumericUpDown numWidth;
        private readonly NumericUpDown numHeight;
        private readonly ComboBox cmbDpi;
        private readonly CheckBox chkAdjustWindow;
        private readonly CheckBox chkAutoResize;
        private readonly Label lblStatus;
        private readonly Action<int, int, int, bool, bool> applyAction;

        public ResolutionDialog(
            int curW, int curH, int curDpi, bool autoResize,
            Size currentCanvasSize, Size currentMonitorSize,
            Icon appIcon, Action<int, int, int, bool, bool> onApply)
        {
            applyAction = onApply;
            Text = "虚拟桌面分辨率与显示设置";
            Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(248, 250, 253);
            ForeColor = Color.FromArgb(28, 36, 51);
            Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(460, 390);
            TopMost = true;

            Label title = new Label();
            title.Text = "自定义分辨率与 DPI 缩放";
            title.Font = new Font("Microsoft YaHei UI", 11.5F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 52, 108);
            title.Location = new Point(20, 16);
            title.AutoSize = true;
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "修改后立即对虚拟桌面生效，并自动保存为默认配置（范围 640–3840 × 480–2160）。";
            sub.ForeColor = Color.FromArgb(95, 108, 128);
            sub.Font = new Font("Microsoft YaHei UI", 8.5F);
            sub.Location = new Point(20, 44);
            sub.Size = new Size(420, 20);
            Controls.Add(sub);

            Label lblPreset = new Label();
            lblPreset.Text = "快速预设：";
            lblPreset.Location = new Point(20, 74);
            lblPreset.AutoSize = true;
            Controls.Add(lblPreset);

            FlowLayoutPanel presetFlow = new FlowLayoutPanel();
            presetFlow.Location = new Point(20, 98);
            presetFlow.Size = new Size(422, 82);
            presetFlow.WrapContents = true;
            Controls.Add(presetFlow);

            int[][] presets = new int[][]
            {
                new int[] { 1280, 720 },
                new int[] { 1280, 800 },
                new int[] { 1366, 768 },
                new int[] { 1600, 900 },
                new int[] { 1920, 1080 },
                new int[] { 2560, 1440 },
                new int[] { 3840, 2160 }
            };
            foreach (int[] p in presets)
            {
                int pw = p[0], ph = p[1];
                Button b = MakePresetBtn(pw + "×" + ph, delegate
                {
                    numWidth.Value = ClampDec(pw, numWidth.Minimum, numWidth.Maximum);
                    numHeight.Value = ClampDec(ph, numHeight.Minimum, numHeight.Maximum);
                });
                presetFlow.Controls.Add(b);
            }
            if (currentCanvasSize.Width >= 640 && currentCanvasSize.Height >= 480)
            {
                int cw = (currentCanvasSize.Width / 2) * 2;
                int ch = (currentCanvasSize.Height / 2) * 2;
                Button bWin = MakePresetBtn("当前窗口(" + cw + "×" + ch + ")", delegate
                {
                    numWidth.Value = ClampDec(cw, numWidth.Minimum, numWidth.Maximum);
                    numHeight.Value = ClampDec(ch, numHeight.Minimum, numHeight.Maximum);
                });
                bWin.Width = 148;
                presetFlow.Controls.Add(bWin);
            }
            if (currentMonitorSize.Width >= 640 && currentMonitorSize.Height >= 480)
            {
                int mw = Math.Min(3840, (currentMonitorSize.Width / 2) * 2);
                int mh = Math.Min(2160, (currentMonitorSize.Height / 2) * 2);
                Button bMon = MakePresetBtn("本机屏幕(" + mw + "×" + mh + ")", delegate
                {
                    numWidth.Value = ClampDec(mw, numWidth.Minimum, numWidth.Maximum);
                    numHeight.Value = ClampDec(mh, numHeight.Minimum, numHeight.Maximum);
                });
                bMon.Width = 148;
                presetFlow.Controls.Add(bMon);
            }

            Label lblW = new Label();
            lblW.Text = "宽度 (px)：";
            lblW.Location = new Point(20, 192);
            lblW.AutoSize = true;
            Controls.Add(lblW);

            numWidth = new NumericUpDown();
            numWidth.Minimum = 640;
            numWidth.Maximum = 3840;
            numWidth.Increment = 2;
            numWidth.Value = ClampDec(curW, 640, 3840);
            numWidth.Location = new Point(98, 189);
            numWidth.Width = 96;
            Controls.Add(numWidth);

            Label lblH = new Label();
            lblH.Text = "高度 (px)：";
            lblH.Location = new Point(220, 192);
            lblH.AutoSize = true;
            Controls.Add(lblH);

            numHeight = new NumericUpDown();
            numHeight.Minimum = 480;
            numHeight.Maximum = 2160;
            numHeight.Increment = 2;
            numHeight.Value = ClampDec(curH, 480, 2160);
            numHeight.Location = new Point(298, 189);
            numHeight.Width = 96;
            Controls.Add(numHeight);

            Label lblDpi = new Label();
            lblDpi.Text = "桌面 DPI 缩放：";
            lblDpi.Location = new Point(20, 232);
            lblDpi.AutoSize = true;
            Controls.Add(lblDpi);

            cmbDpi = new ComboBox();
            cmbDpi.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbDpi.Location = new Point(132, 228);
            cmbDpi.Width = 120;
            int[] dpis = new int[] { 100, 125, 150, 175, 200 };
            int selIdx = 0;
            for (int i = 0; i < dpis.Length; i++)
            {
                cmbDpi.Items.Add(dpis[i] + "%");
                if (dpis[i] == curDpi) selIdx = i;
            }
            cmbDpi.SelectedIndex = selIdx;
            Controls.Add(cmbDpi);

            chkAdjustWindow = new CheckBox();
            chkAdjustWindow.Text = "应用后按新分辨率比例自动调整窗口大小（避免拉伸变形）";
            chkAdjustWindow.Checked = true;
            chkAdjustWindow.Location = new Point(20, 268);
            chkAdjustWindow.Size = new Size(420, 24);
            Controls.Add(chkAdjustWindow);

            chkAutoResize = new CheckBox();
            chkAutoResize.Text = "拖拽/缩放窗口时自动同步虚拟桌面分辨率（动态分辨率）";
            chkAutoResize.Checked = autoResize;
            chkAutoResize.Location = new Point(20, 296);
            chkAutoResize.Size = new Size(420, 24);
            Controls.Add(chkAutoResize);

            lblStatus = new Label();
            lblStatus.Text = "";
            lblStatus.ForeColor = Color.FromArgb(196, 48, 48);
            lblStatus.Location = new Point(20, 326);
            lblStatus.Size = new Size(420, 20);
            Controls.Add(lblStatus);

            Button btnApply = new Button();
            btnApply.Text = "立即应用";
            btnApply.Location = new Point(164, 350);
            btnApply.Size = new Size(86, 30);
            btnApply.FlatStyle = FlatStyle.System;
            btnApply.Click += delegate { TryApply(false); };
            Controls.Add(btnApply);

            Button btnOk = new Button();
            btnOk.Text = "确定";
            btnOk.Location = new Point(258, 350);
            btnOk.Size = new Size(86, 30);
            btnOk.BackColor = Color.FromArgb(34, 92, 204);
            btnOk.ForeColor = Color.White;
            btnOk.FlatStyle = FlatStyle.Flat;
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += delegate { TryApply(true); };
            Controls.Add(btnOk);

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(352, 350);
            btnCancel.Size = new Size(86, 30);
            btnCancel.FlatStyle = FlatStyle.System;
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private static decimal ClampDec(int v, decimal min, decimal max)
        {
            if (v < (int)min) return min;
            if (v > (int)max) return max;
            return v;
        }

        private static Button MakePresetBtn(string text, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(96, 26);
            b.Margin = new Padding(0, 0, 6, 6);
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(34, 62, 118);
            b.FlatAppearance.BorderColor = Color.FromArgb(196, 210, 232);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 241, 255);
            b.Font = new Font("Microsoft YaHei UI", 8.5F);
            b.Cursor = Cursors.Hand;
            b.Click += onClick;
            return b;
        }

        private void TryApply(bool closeOnOk)
        {
            try
            {
                lblStatus.ForeColor = Color.FromArgb(34, 92, 204);
                lblStatus.Text = "正在应用分辨率设置…";
                lblStatus.Refresh();
                int w = ((int)numWidth.Value / 2) * 2;
                int h = ((int)numHeight.Value / 2) * 2;
                int dpi = 100;
                string s = Convert.ToString(cmbDpi.SelectedItem);
                if (!string.IsNullOrEmpty(s)) int.TryParse(s.Replace("%", ""), out dpi);
                applyAction(w, h, dpi, chkAdjustWindow.Checked, chkAutoResize.Checked);
                lblStatus.ForeColor = Color.FromArgb(22, 138, 72);
                lblStatus.Text = "已应用：" + w + "×" + h + " (" + dpi + "% DPI)";
                if (closeOnOk)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
            }
            catch (Exception ex)
            {
                lblStatus.ForeColor = Color.FromArgb(196, 48, 48);
                lblStatus.Text = "应用失败：" + ex.Message;
            }
        }
    }

    internal sealed class FullscreenBarForm : Form
    {
        private readonly Screen targetScreen;
        private readonly System.Windows.Forms.Timer hoverTimer;
        private readonly FlowLayoutPanel flow;
        private readonly Button pinBtn;
        private bool pinned = false;
        private bool shown = true;
        private DateTime keepVisibleUntil;

        public FullscreenBarForm(Screen scr, Action onExitFullscreen, Action onOpenResolution, Action onHideToTray)
        {
            targetScreen = scr;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(24, 30, 42);
            ForeColor = Color.White;
            Opacity = 0.94;

            flow = new FlowLayoutPanel();
            flow.AutoSize = true;
            flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = false;
            flow.Location = new Point(0, 0);
            flow.Padding = new Padding(12, 5, 12, 5);
            flow.BackColor = Color.FromArgb(24, 30, 42);
            Controls.Add(flow);

            Label lbl = new Label();
            lbl.Text = "智境桌面";
            lbl.ForeColor = Color.FromArgb(148, 178, 232);
            lbl.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold);
            lbl.AutoSize = true;
            lbl.Margin = new Padding(0, 5, 10, 0);
            flow.Controls.Add(lbl);

            flow.Controls.Add(MakeBtn("分辨率", onOpenResolution));
            flow.Controls.Add(MakeBtn("后台托盘", onHideToTray));

            pinBtn = MakeBtn("固定", null);
            pinBtn.Click += delegate
            {
                pinned = !pinned;
                pinBtn.Text = pinned ? "已固定" : "固定";
                pinBtn.BackColor = pinned ? Color.FromArgb(34, 92, 204) : Color.FromArgb(40, 49, 66);
                RelayoutAndCenter();
            };
            flow.Controls.Add(pinBtn);

            Button exitBtn = MakeBtn("退出全屏", onExitFullscreen);
            exitBtn.BackColor = Color.FromArgb(42, 96, 196);
            flow.Controls.Add(exitBtn);

            Shown += delegate { RelayoutAndCenter(); };
            RelayoutAndCenter();

            // Show briefly when entering fullscreen, then auto-hide unless mouse touches top edge
            keepVisibleUntil = DateTime.UtcNow.AddSeconds(2.5);
            hoverTimer = new System.Windows.Forms.Timer();
            hoverTimer.Interval = 110;
            hoverTimer.Tick += OnHoverTick;
            hoverTimer.Start();
        }

        private void RelayoutAndCenter()
        {
            if (IsDisposed || flow == null) return;
            flow.PerformLayout();
            Size pref = flow.GetPreferredSize(Size.Empty);
            ClientSize = new Size(Math.Max(320, pref.Width + 4), Math.Max(32, pref.Height));
            Location = new Point(targetScreen.Bounds.Left + (targetScreen.Bounds.Width - Width) / 2, targetScreen.Bounds.Top);
        }

        private void OnHoverTick(object sender, EventArgs e)
        {
            if (IsDisposed) return;
            if (pinned)
            {
                if (!shown) { shown = true; Visible = true; }
                return;
            }
            Point pt = Cursor.Position;
            Rectangle sb = targetScreen.Bounds;
            bool inHorizZone = pt.X >= sb.Left + sb.Width / 6 && pt.X <= sb.Right - sb.Width / 6;
            bool atTopEdge = pt.Y >= sb.Top && pt.Y <= sb.Top + 3 && inHorizZone;
            bool overBar = shown && Bounds.InflateCopy(12, 16).Contains(pt);

            if (atTopEdge || overBar)
            {
                keepVisibleUntil = DateTime.UtcNow.AddMilliseconds(700);
                if (!shown)
                {
                    shown = true;
                    Visible = true;
                }
            }
            else if (shown && DateTime.UtcNow >= keepVisibleUntil)
            {
                shown = false;
                Visible = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && hoverTimer != null)
            {
                try { hoverTimer.Stop(); hoverTimer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        private static Button MakeBtn(string text, Action onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Color.FromArgb(40, 49, 66);
            b.ForeColor = Color.White;
            b.Font = new Font("Microsoft YaHei UI", 8.5F);
            b.Margin = new Padding(4, 0, 4, 0);
            b.Padding = new Padding(8, 3, 8, 3);
            b.Cursor = Cursors.Hand;
            b.Click += delegate { if (onClick != null) onClick(); };
            return b;
        }
    }

    internal static class RectExt
    {
        public static Rectangle InflateCopy(this Rectangle r, int dx, int dy)
        {
            return new Rectangle(r.X - dx, r.Y - dy, r.Width + dx * 2, r.Height + dy * 2);
        }
    }

    internal sealed class HostForm : Form
    {
        public bool Interactive = false;
        private FormWindowState prevWindowState = FormWindowState.Normal;

        protected override bool ShowWithoutActivation { get { return !Interactive; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (!Interactive)
                {
                    // Stealth mode: invisible to clicks, no activation, no taskbar entry.
                    cp.ExStyle |= 0x00000020 | 0x08000000 | 0x00000080;
                }
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Interactive)
            {
                if (WindowState == FormWindowState.Minimized && Program.MinimizeToTray)
                {
                    BeginInvoke(new Action(delegate { Program.HideViewer("minimize"); }));
                    return;
                }
                if (WindowState != prevWindowState && WindowState != FormWindowState.Minimized)
                {
                    prevWindowState = WindowState;
                    Program.ScheduleAutoResizeIfEnabled();
                }
            }
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            if (Interactive)
            {
                Program.SaveLastInteractiveBounds();
                Program.ScheduleAutoResizeIfEnabled();
            }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (Interactive && WindowState == FormWindowState.Normal)
            {
                Program.SaveLastInteractiveBounds();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Interactive && e.CloseReason == CloseReason.UserClosing)
            {
                if (Program.CloseToTray)
                {
                    e.Cancel = true;
                    Program.HideViewer("close");
                    return;
                }
                else
                {
                    e.Cancel = true;
                    Program.StopDesktop();
                    return;
                }
            }
            base.OnFormClosing(e);
        }
    }

    public static class Program
    {
        const string RDP_CLSID = "8b918b82-7985-4c24-89df-c33ad2bbfbcd";
        const int SW_RESTORE = 9;
        const int TOOLBAR_EXPANDED_HEIGHT = 36;
        const int TOOLBAR_COLLAPSED_HEIGHT = 16;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct WTS_SESSION_INFO
        {
            public int SessionId;
            [MarshalAs(UnmanagedType.LPWStr)] public string pWinStationName;
            public int State;
        }

        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder b, int n);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int nCmdShow);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSIsChildSessionsEnabled(out bool enabled);
        [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSEnableChildSessions(bool enable);
        [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSLogoffSession(IntPtr server, int sessionId, bool wait);
        [DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr ppSessionInfo, out int pCount);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredReadW(string target, int type, int flags, out IntPtr cred);
        [DllImport("advapi32.dll")] static extern bool CredFree(IntPtr cred);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public int Flags; public int Type; public string TargetName; public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public int CredentialBlobSize; public IntPtr CredentialBlob; public int Persist;
            public int AttributeCount; public IntPtr Attributes; public string TargetAlias; public string UserName;
        }

        delegate bool EnumProc(IntPtr h, IntPtr l);

        static HostForm form;
        static Panel topBar;
        static Panel rdpHostPanel;
        static Label lblStatusDot;
        static Label lblSessionInfo;
        static Button btnResMenu;
        static Button btnScaleMenu;
        static Button btnBrowser;
        static Button btnClipboard;
        static Button btnTopMost;
        static Button btnFullscreen;
        static Button btnTray;
        static Button btnCollapse;
        static Label lblCollapsedStrip;
        static ToolTip tip;
        static FullscreenBarForm fsBar;
        static Icon appIcon;
        static readonly Font SharedMenuFont = new Font("Microsoft YaHei UI", 9F);
        static readonly DarkMenuRenderer SharedDarkRenderer = new DarkMenuRenderer();
        static List<KeyValuePair<string, string>> cachedBrowsersHost;
        static DateTime cachedBrowsersHostAt = DateTime.MinValue;
        static bool reconnectingHost = false;

        static RdpAx ax;
        static object ocx;
        static System.Windows.Forms.Timer timer;
        static System.Windows.Forms.Timer autoResizeTimer;
        static HttpListener listener;
        static Thread listenerThread;

        static int port = 0;
        static int width = 1280;
        static int height = 800;
        static int dpiScale = 100;
        public static bool AutoResizeWithWindow = false;
        public static bool CloseToTray = true;
        public static bool MinimizeToTray = false;
        public static bool DisableClipboardSync = false;
        static bool alwaysOnTop = false;
        static bool isFullscreen = false;
        static bool toolbarCollapsed = false;

        static Rectangle lastNormalBounds = Rectangle.Empty;
        static FormWindowState preFsWindowState = FormWindowState.Normal;
        static Rectangle preFsBounds = Rectangle.Empty;

        static string logPath;
        static StreamWriter logw;
        static readonly object logLock = new object();
        static readonly object shotLock = new object();

        static volatile string state = "starting";
        static volatile int connected = 0;
        static int sessionId = -1;
        static string message = "";
        static DateTime readyAt = DateTime.MaxValue;
        static DateTime connectStart = DateTime.MinValue;
        static bool connectedOnce = false;
        static bool exiting = false;
        static volatile bool windowVisible = false;
        static volatile int hiddenCount = 0;
        static volatile string lastHideReason = "";
        static IntPtr inputWindow = IntPtr.Zero;
        static int shotWidth = 0;
        static int shotHeight = 0;
        static DateTime lastResizeUtc = DateTime.MinValue;

        static readonly int[][] ResolutionPresets = new int[][]
        {
            new int[] { 1280, 720 },
            new int[] { 1280, 800 },
            new int[] { 1366, 768 },
            new int[] { 1440, 900 },
            new int[] { 1600, 900 },
            new int[] { 1920, 1080 },
            new int[] { 1920, 1200 },
            new int[] { 2560, 1440 },
            new int[] { 3840, 2160 }
        };

        static readonly int[] ValidDpiScales = new int[] { 100, 125, 150, 175, 200 };

        static void EnableDpiAwareness()
        {
            try { SetProcessDpiAwarenessContext((IntPtr)(-4)); return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        static int NormalizeEven(int v, int min, int max)
        {
            if (v < min) v = min;
            if (v > max) v = max;
            v = (v / 2) * 2;
            if (v < min) v = min;
            return v;
        }

        static int NormalizeDpi(int d)
        {
            foreach (int valid in ValidDpiScales) if (valid == d) return d;
            return 100;
        }

        static void Log(string s)
        {
            try
            {
                lock (logLock)
                {
                    if (logw != null)
                    {
                        logw.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + s);
                        logw.Flush();
                    }
                }
            }
            catch { }
        }

        static bool IsAdmin()
        {
            try
            {
                using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                    return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static string QuoteArg(string a)
        {
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        static void Diag(string s)
        {
            try
            {
                string diagPath = logPath + ".diag";
                if (File.Exists(diagPath) && new FileInfo(diagPath).Length > 256 * 1024)
                {
                    string oldDiag = diagPath + ".old";
                    try { if (File.Exists(oldDiag)) File.Delete(oldDiag); File.Move(diagPath, oldDiag); } catch { }
                }
                File.AppendAllText(diagPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        static void Elevate()
        {
            try
            {
                string exe = Application.ExecutablePath;
                string[] argv = Environment.GetCommandLineArgs();
                var sb = new StringBuilder();
                for (int i = 1; i < argv.Length; i++)
                {
                    if (i > 1) sb.Append(' ');
                    sb.Append(QuoteArg(argv[i]));
                }
                Diag("elevate exe=" + exe + " args=" + sb.ToString());
                var psi = new System.Diagnostics.ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = sb.ToString();
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                var pr = System.Diagnostics.Process.Start(psi);
                Diag("elevate Process.Start ok pid=" + (pr == null ? -1 : pr.Id));
            }
            catch (Exception ex) { Diag("elevate EX " + ex); }
        }

        static Icon LoadAppIcon()
        {
            try
            {
                Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) return ic;
            }
            catch { }
            return SystemIcons.Application;
        }

        [STAThread]
        static void Main(string[] argv)
        {
            EnableDpiAwareness();

            int initWinX = int.MinValue, initWinY = int.MinValue, initWinW = 0, initWinH = 0;

            for (int i = 0; i < argv.Length - 1; i++)
            {
                if (argv[i] == "--port") int.TryParse(argv[i + 1], out port);
                else if (argv[i] == "--width") int.TryParse(argv[i + 1], out width);
                else if (argv[i] == "--height") int.TryParse(argv[i + 1], out height);
                else if (argv[i] == "--dpi") int.TryParse(argv[i + 1], out dpiScale);
                else if (argv[i] == "--auto-resize") AutoResizeWithWindow = (argv[i + 1] == "1" || argv[i + 1].Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (argv[i] == "--close-to-tray") CloseToTray = !(argv[i + 1] == "0" || argv[i + 1].Equals("false", StringComparison.OrdinalIgnoreCase));
                else if (argv[i] == "--minimize-to-tray") MinimizeToTray = (argv[i + 1] == "1" || argv[i + 1].Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (argv[i] == "--disable-clipboard") DisableClipboardSync = (argv[i + 1] == "1" || argv[i + 1].Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (argv[i] == "--topmost") alwaysOnTop = (argv[i + 1] == "1" || argv[i + 1].Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (argv[i] == "--toolbar-collapsed") toolbarCollapsed = (argv[i + 1] == "1" || argv[i + 1].Equals("true", StringComparison.OrdinalIgnoreCase));
                else if (argv[i] == "--win-x") int.TryParse(argv[i + 1], out initWinX);
                else if (argv[i] == "--win-y") int.TryParse(argv[i + 1], out initWinY);
                else if (argv[i] == "--win-w") int.TryParse(argv[i + 1], out initWinW);
                else if (argv[i] == "--win-h") int.TryParse(argv[i + 1], out initWinH);
                else if (argv[i] == "--log") logPath = argv[i + 1];
            }
            width = NormalizeEven(width, 640, 3840);
            height = NormalizeEven(height, 480, 2160);
            dpiScale = NormalizeDpi(dpiScale);
            if (initWinW >= 480 && initWinH >= 320 && initWinX > -30000 && initWinY > -30000)
            {
                lastNormalBounds = new Rectangle(initWinX, initWinY, initWinW, initWinH);
            }

            if (string.IsNullOrEmpty(logPath)) logPath = Path.Combine(Path.GetTempPath(), "dsh-child-desktop-host.log");
            try { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); } catch { }

            // Guard against nested child-session startup
            int curSessionId = System.Diagnostics.Process.GetCurrentProcess().SessionId;
            int activeConsoleId = (int)WTSGetActiveConsoleSessionId();
            if (activeConsoleId >= 0 && curSessionId != activeConsoleId)
            {
                Diag("refused nested host start in non-console session=" + curSessionId + " console=" + activeConsoleId);
                return;
            }

            try { logw = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(true)); } catch { }

            Log("start pid=" + System.Diagnostics.Process.GetCurrentProcess().Id + " port=" + port + " size=" + width + "x" + height + " dpi=" + dpiScale + " admin=" + IsAdmin());
            if (!IsAdmin())
            {
                Log("not elevated; re-launching elevated");
                Elevate();
                return;
            }

            if (port <= 0) { Log("no --port; exiting"); return; }

            bool childEnabled = false;
            if (!WTSIsChildSessionsEnabled(out childEnabled))
            {
                Log("WTSIsChildSessionsEnabled failed err=" + Marshal.GetLastWin32Error());
            }
            Log("childSessionsEnabled=" + childEnabled);
            if (!childEnabled)
            {
                bool ok = WTSEnableChildSessions(true);
                Log("WTSEnableChildSessions(true)=" + ok + " err=" + Marshal.GetLastWin32Error());
                if (!ok)
                {
                    state = "error"; message = "无法启用 Windows 子会话（WTSEnableChildSessions 失败）";
                    StartHttp();
                    Thread.Sleep(5000);
                    return;
                }
            }

            StartHttp();

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                appIcon = LoadAppIcon();

                form = new HostForm();
                form.Text = "智境桌面 Host";
                form.Icon = appIcon;
                form.ShowInTaskbar = false;
                form.FormBorderStyle = FormBorderStyle.None;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(0, 0);
                form.Opacity = 0.01;
                form.BackColor = Color.FromArgb(20, 24, 31);
                form.MinimumSize = new Size(480, 320);
                form.ClientSize = new Size(width, height);

                BuildToolbar();

                rdpHostPanel = new Panel();
                rdpHostPanel.Dock = DockStyle.Fill;
                rdpHostPanel.BackColor = Color.FromArgb(20, 24, 31);

                ax = new RdpAx(RDP_CLSID);
                ax.Dock = DockStyle.Fill;
                rdpHostPanel.Controls.Add(ax);

                // Dock order: Fill added first, Top added second (so Top reserves height cleanly above Fill)
                form.Controls.Add(rdpHostPanel);
                form.Controls.Add(topBar);

                form.Resize += delegate
                {
                    try { if (ax != null) { shotWidth = ax.Width; shotHeight = ax.Height; } } catch { }
                    UpdateToolbarInfo();
                };
                form.Shown += delegate { BeginConnect(); };

                timer = new System.Windows.Forms.Timer();
                timer.Interval = 200;
                timer.Tick += OnTick;
                timer.Start();

                autoResizeTimer = new System.Windows.Forms.Timer();
                autoResizeTimer.Interval = 420;
                autoResizeTimer.Tick += OnAutoResizeTick;

                Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
                Application.Run(form);
            }
            catch (Exception ex)
            {
                Log("Main EX " + ex);
                state = "error"; message = ex.Message;
            }
            finally
            {
                try { Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
                try { CloseFullscreenBar(); } catch { }
                try { if (listener != null) listener.Stop(); } catch { }
                Log("main exited");
                try { if (logw != null) { logw.Flush(); logw.Close(); } } catch { }
            }
        }

        static void OnSessionEnding(object sender, Microsoft.Win32.SessionEndingEventArgs e)
        {
            Log("Windows session ending (" + e.Reason + "); stopping child desktop cleanly");
            try { if (form != null) form.BeginInvoke(new Action(StopDesktop)); } catch { }
        }

        static void BuildToolbar()
        {
            tip = new ToolTip();
            tip.AutoPopDelay = 5000;
            tip.InitialDelay = 350;

            topBar = new Panel();
            topBar.Dock = DockStyle.Top;
            topBar.Height = TOOLBAR_EXPANDED_HEIGHT;
            topBar.BackColor = Color.FromArgb(26, 32, 44);
            topBar.Visible = false;
            topBar.Paint += delegate (object s, PaintEventArgs pe)
            {
                using (Pen p = new Pen(Color.FromArgb(48, 59, 80)))
                {
                    pe.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
                }
            };

            // Collapsed strip (shown only when toolbarCollapsed == true)
            lblCollapsedStrip = new Label();
            lblCollapsedStrip.Dock = DockStyle.Fill;
            lblCollapsedStrip.TextAlign = ContentAlignment.MiddleCenter;
            lblCollapsedStrip.Text = "▼ 展开控制栏（分辨率 · 缩放 · 托盘）";
            lblCollapsedStrip.Font = new Font("Microsoft YaHei UI", 7.5F);
            lblCollapsedStrip.ForeColor = Color.FromArgb(148, 166, 198);
            lblCollapsedStrip.BackColor = Color.FromArgb(24, 30, 42);
            lblCollapsedStrip.Cursor = Cursors.Hand;
            lblCollapsedStrip.Visible = false;
            lblCollapsedStrip.Click += delegate { ToggleToolbarCollapsed(); };
            topBar.Controls.Add(lblCollapsedStrip);

            // Left status panel
            FlowLayoutPanel leftFlow = new FlowLayoutPanel();
            leftFlow.Name = "leftFlow";
            leftFlow.Dock = DockStyle.Left;
            leftFlow.AutoSize = true;
            leftFlow.FlowDirection = FlowDirection.LeftToRight;
            leftFlow.WrapContents = false;
            leftFlow.Padding = new Padding(10, 5, 4, 4);
            leftFlow.BackColor = Color.Transparent;

            lblStatusDot = new Label();
            lblStatusDot.Text = "●";
            lblStatusDot.ForeColor = Color.FromArgb(52, 211, 153);
            lblStatusDot.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            lblStatusDot.AutoSize = true;
            lblStatusDot.Margin = new Padding(0, 4, 2, 0);
            leftFlow.Controls.Add(lblStatusDot);

            lblSessionInfo = new Label();
            lblSessionInfo.Text = "子会话";
            lblSessionInfo.ForeColor = Color.FromArgb(224, 232, 246);
            lblSessionInfo.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            lblSessionInfo.AutoSize = true;
            lblSessionInfo.Margin = new Padding(0, 4, 10, 0);
            leftFlow.Controls.Add(lblSessionInfo);

            btnResMenu = MakeToolbarBtn(width + "×" + height + " ▾", Color.FromArgb(37, 50, 74));
            btnResMenu.ForeColor = Color.FromArgb(156, 200, 255);
            btnResMenu.Click += delegate { ShowResolutionDropdown(); };
            tip.SetToolTip(btnResMenu, "修改虚拟桌面分辨率、DPI 缩放或开启跟随窗口自适应");
            leftFlow.Controls.Add(btnResMenu);

            btnScaleMenu = MakeToolbarBtn("缩放 100% ▾", Color.FromArgb(35, 43, 58));
            btnScaleMenu.Click += delegate { ShowScaleDropdown(); };
            tip.SetToolTip(btnScaleMenu, "调整窗口显示缩放比例或适应屏幕");
            leftFlow.Controls.Add(btnScaleMenu);

            btnBrowser = MakeToolbarBtn("独立浏览器 ▾", Color.FromArgb(35, 48, 66));
            btnBrowser.ForeColor = Color.FromArgb(142, 224, 200);
            btnBrowser.Click += delegate { ShowBrowserDropdown(); };
            tip.SetToolTip(btnBrowser, "在虚拟桌面内启动独立用户目录的浏览器（支持 ego / Chrome 等，互不冲突）");
            leftFlow.Controls.Add(btnBrowser);

            btnClipboard = MakeToolbarBtn("剪贴板:互通", Color.FromArgb(35, 43, 58));
            btnClipboard.Click += delegate { ToggleClipboardSync(!DisableClipboardSync); };
            tip.SetToolTip(btnClipboard, "切换是否禁用主桌面与虚拟桌面之间的剪贴板共享（切换时自动无缝重连，不关闭虚拟桌面内程序）");
            leftFlow.Controls.Add(btnClipboard);

            // Right actions panel
            FlowLayoutPanel rightFlow = new FlowLayoutPanel();
            rightFlow.Name = "rightFlow";
            rightFlow.Dock = DockStyle.Right;
            rightFlow.AutoSize = true;
            rightFlow.FlowDirection = FlowDirection.LeftToRight;
            rightFlow.WrapContents = false;
            rightFlow.Padding = new Padding(4, 5, 8, 4);
            rightFlow.BackColor = Color.Transparent;

            btnTopMost = MakeToolbarBtn("置顶", Color.FromArgb(35, 43, 58));
            btnTopMost.Click += delegate { SetAlwaysOnTop(!alwaysOnTop); };
            tip.SetToolTip(btnTopMost, "切换窗口始终置顶");
            rightFlow.Controls.Add(btnTopMost);

            btnFullscreen = MakeToolbarBtn("全屏", Color.FromArgb(35, 43, 58));
            btnFullscreen.Click += delegate { SetFullscreen(!isFullscreen); };
            tip.SetToolTip(btnFullscreen, "切换无边框全屏模式");
            rightFlow.Controls.Add(btnFullscreen);

            btnTray = MakeToolbarBtn("后台托盘", Color.FromArgb(34, 86, 178));
            btnTray.ForeColor = Color.White;
            btnTray.Click += delegate { HideViewer("toolbar"); };
            tip.SetToolTip(btnTray, "隐藏窗口到后台系统托盘（虚拟桌面继续在后台运行）");
            rightFlow.Controls.Add(btnTray);

            btnCollapse = MakeToolbarBtn("▲", Color.FromArgb(35, 43, 58));
            btnCollapse.Width = 28;
            btnCollapse.Click += delegate { ToggleToolbarCollapsed(); };
            tip.SetToolTip(btnCollapse, "收起顶部控制栏");
            rightFlow.Controls.Add(btnCollapse);

            topBar.Controls.Add(leftFlow);
            topBar.Controls.Add(rightFlow);
        }

        static Button MakeToolbarBtn(string text, Color bg)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Height = 25;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(56, 69, 94);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 68, 98);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(38, 86, 174);
            b.BackColor = bg;
            b.ForeColor = Color.FromArgb(228, 235, 247);
            b.Font = new Font("Microsoft YaHei UI", 8.5F);
            b.Margin = new Padding(3, 0, 3, 0);
            b.Padding = new Padding(6, 0, 6, 0);
            b.Cursor = Cursors.Hand;
            b.TabStop = false;
            return b;
        }

        static int CurrentToolbarHeight()
        {
            if (form == null || !form.Interactive || isFullscreen || topBar == null || !topBar.Visible) return 0;
            return topBar.Height;
        }

        static void ToggleToolbarCollapsed()
        {
            toolbarCollapsed = !toolbarCollapsed;
            ApplyToolbarLayout();
        }

        static void ApplyToolbarLayout()
        {
            if (topBar == null) return;
            foreach (Control c in topBar.Controls)
            {
                if (c == lblCollapsedStrip) c.Visible = toolbarCollapsed;
                else c.Visible = !toolbarCollapsed;
            }
            topBar.Height = toolbarCollapsed ? TOOLBAR_COLLAPSED_HEIGHT : TOOLBAR_EXPANDED_HEIGHT;
            topBar.Visible = (form != null && form.Interactive && !isFullscreen);
        }

        static void UpdateToolbarInfo()
        {
            if (form == null || topBar == null) return;
            if (form.InvokeRequired)
            {
                try { form.BeginInvoke(new Action(UpdateToolbarInfo)); } catch { }
                return;
            }
            try
            {
                if (state == "connected")
                {
                    lblStatusDot.ForeColor = Color.FromArgb(52, 211, 153);
                    lblSessionInfo.Text = sessionId >= 0 ? ("子会话 #" + sessionId) : "已连接";
                }
                else if (state == "connecting" || state == "starting")
                {
                    lblStatusDot.ForeColor = Color.FromArgb(251, 191, 36);
                    lblSessionInfo.Text = "连接中…";
                }
                else
                {
                    lblStatusDot.ForeColor = Color.FromArgb(248, 113, 113);
                    lblSessionInfo.Text = "已断开";
                }

                string dpiTag = dpiScale != 100 ? (" · " + dpiScale + "%") : "";
                string autoTag = AutoResizeWithWindow ? " [自适应]" : "";
                btnResMenu.Text = width + "×" + height + dpiTag + autoTag + " ▾";

                int z = (width > 0 && ax != null && ax.Width > 0) ? (int)Math.Round(ax.Width * 100.0 / width) : 100;
                btnScaleMenu.Text = "缩放 " + z + "% ▾";

                btnTopMost.BackColor = alwaysOnTop ? Color.FromArgb(34, 92, 204) : Color.FromArgb(35, 43, 58);
                btnTopMost.ForeColor = alwaysOnTop ? Color.White : Color.FromArgb(228, 235, 247);

                if (btnClipboard != null)
                {
                    btnClipboard.Text = DisableClipboardSync ? "剪贴板:已隔离" : "剪贴板:互通";
                    btnClipboard.BackColor = DisableClipboardSync ? Color.FromArgb(146, 84, 22) : Color.FromArgb(35, 43, 58);
                    btnClipboard.ForeColor = DisableClipboardSync ? Color.FromArgb(255, 244, 214) : Color.FromArgb(228, 235, 247);
                }

                if (form.Interactive)
                {
                    form.Text = "智境桌面 — 子会话 #" + (sessionId >= 0 ? sessionId.ToString() : "?") + " (" + width + "×" + height + ")";
                }
            }
            catch { }
        }

        static ContextMenuStrip CreateStyledMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Renderer = SharedDarkRenderer;
            m.Font = SharedMenuFont;
            m.ShowImageMargin = true;
            m.Closed += delegate
            {
                try { if (form != null && !form.IsDisposed) form.BeginInvoke(new Action(delegate { try { m.Dispose(); } catch { } })); }
                catch { }
            };
            return m;
        }

        static void ShowResolutionDropdown()
        {
            ContextMenuStrip m = CreateStyledMenu();

            foreach (int[] p in ResolutionPresets)
            {
                int pw = p[0], ph = p[1];
                string tag = "";
                if (pw == 1280 && ph == 720) tag = "  HD 16:9";
                else if (pw == 1280 && ph == 800) tag = "  16:10";
                else if (pw == 1600 && ph == 900) tag = "  HD+";
                else if (pw == 1920 && ph == 1080) tag = "  Full HD";
                else if (pw == 2560 && ph == 1440) tag = "  2K QHD";
                else if (pw == 3840 && ph == 2160) tag = "  4K UHD";

                ToolStripMenuItem it = new ToolStripMenuItem(pw + " × " + ph + tag);
                it.Checked = (width == pw && height == ph);
                it.Click += delegate
                {
                    try { DoResizeCore(pw, ph, dpiScale, true); }
                    catch (Exception ex) { MessageBox.Show(form, "修改分辨率失败：\n" + ex.Message, "智境桌面", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                m.Items.Add(it);
            }

            m.Items.Add(new ToolStripSeparator());

            int cw = ax != null ? NormalizeEven(ax.Width, 640, 3840) : width;
            int ch = ax != null ? NormalizeEven(ax.Height, 480, 2160) : height;
            ToolStripMenuItem matchWin = new ToolStripMenuItem("匹配当前窗口大小 (" + cw + "×" + ch + ")");
            matchWin.Click += delegate
            {
                try { DoResizeCore(cw, ch, dpiScale, false); }
                catch (Exception ex) { MessageBox.Show(form, "匹配窗口分辨率失败：\n" + ex.Message, "智境桌面", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            m.Items.Add(matchWin);

            ToolStripMenuItem autoItem = new ToolStripMenuItem("拖拽窗口时自动调整分辨率");
            autoItem.Checked = AutoResizeWithWindow;
            autoItem.Click += delegate
            {
                AutoResizeWithWindow = !AutoResizeWithWindow;
                UpdateToolbarInfo();
                if (AutoResizeWithWindow) ScheduleAutoResizeIfEnabled();
            };
            m.Items.Add(autoItem);

            ToolStripMenuItem dpiMenu = new ToolStripMenuItem("虚拟桌面 DPI 缩放 (" + dpiScale + "%)");
            foreach (int d in ValidDpiScales)
            {
                int dv = d;
                ToolStripMenuItem di = new ToolStripMenuItem(dv + "%");
                di.Checked = (dpiScale == dv);
                di.Click += delegate
                {
                    try { DoResizeCore(width, height, dv, false); }
                    catch (Exception ex) { MessageBox.Show(form, "修改 DPI 失败：\n" + ex.Message, "智境桌面", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                dpiMenu.DropDownItems.Add(di);
            }
            m.Items.Add(dpiMenu);

            m.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem custom = new ToolStripMenuItem("自定义分辨率与 DPI…");
            custom.Click += delegate { OpenResolutionDialog(); };
            m.Items.Add(custom);

            m.Show(btnResMenu, new Point(0, btnResMenu.Height));
        }

        static void ShowScaleDropdown()
        {
            ContextMenuStrip m = CreateStyledMenu();

            ToolStripMenuItem fit = new ToolStripMenuItem("适应当前屏幕（等比居中）");
            fit.Click += delegate { FitWindowToScreen(); };
            m.Items.Add(fit);

            ToolStripMenuItem oneToOne = new ToolStripMenuItem("1:1 原始像素 (100%)");
            oneToOne.Click += delegate { ApplyWindowScale(100); };
            m.Items.Add(oneToOne);

            m.Items.Add(new ToolStripSeparator());

            int curZoom = (width > 0 && ax != null && ax.Width > 0) ? (int)Math.Round(ax.Width * 100.0 / width) : 100;
            int[] percents = new int[] { 50, 75, 100, 125, 150, 200 };
            foreach (int p in percents)
            {
                int pv = p;
                ToolStripMenuItem it = new ToolStripMenuItem(pv + "%");
                it.Checked = (Math.Abs(curZoom - pv) <= 2);
                it.Click += delegate { ApplyWindowScale(pv); };
                m.Items.Add(it);
            }

            m.Show(btnScaleMenu, new Point(0, btnScaleMenu.Height));
        }

        static List<KeyValuePair<string, string>> DetectInstalledBrowsersHost()
        {
            if (cachedBrowsersHost != null && (DateTime.UtcNow - cachedBrowsersHostAt).TotalSeconds < 60)
                return cachedBrowsersHost;
            var list = new List<KeyValuePair<string, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[][] cands = new string[][]
            {
                new string[] { "Google Chrome", Path.Combine(pf ?? "", "Google\\Chrome\\Application\\chrome.exe") },
                new string[] { "Google Chrome (x86)", Path.Combine(pf86 ?? "", "Google\\Chrome\\Application\\chrome.exe") },
                new string[] { "Google Chrome (用户目录)", Path.Combine(la ?? "", "Google\\Chrome\\Application\\chrome.exe") },
                new string[] { "ego 浏览器 (lite)", Path.Combine(pf ?? "", "Citro Labs\\ego lite\\Application\\ego.exe") },
                new string[] { "ego 浏览器 (用户目录)", Path.Combine(la ?? "", "Citro Labs\\ego lite\\Application\\ego.exe") },
                new string[] { "Microsoft Edge", Path.Combine(pf86 ?? "", "Microsoft\\Edge\\Application\\msedge.exe") },
                new string[] { "Microsoft Edge", Path.Combine(pf ?? "", "Microsoft\\Edge\\Application\\msedge.exe") },
                new string[] { "Brave 浏览器", Path.Combine(pf ?? "", "BraveSoftware\\Brave-Browser\\Application\\brave.exe") },
                new string[] { "Mozilla Firefox", Path.Combine(pf ?? "", "Mozilla Firefox\\firefox.exe") }
            };
            foreach (string[] c in cands)
            {
                if (!string.IsNullOrEmpty(c[1]) && File.Exists(c[1]) && seen.Add(c[1]))
                    list.Add(new KeyValuePair<string, string>(c[0], c[1]));
            }
            cachedBrowsersHost = list;
            cachedBrowsersHostAt = DateTime.UtcNow;
            return list;
        }

        static void ShowBrowserDropdown()
        {
            ContextMenuStrip m = CreateStyledMenu();

            ToolStripMenuItem clashItem = new ToolStripMenuItem("打开 Clash 代理控制面板 (同步主桌面)");
            clashItem.Click += delegate
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string r = LaunchClashPanel();
                    if (r != "ok")
                    {
                        try { form.BeginInvoke(new Action(delegate { MessageBox.Show(form, "打开 Clash 面板失败：\n" + r, "智境桌面", MessageBoxButtons.OK, MessageBoxIcon.Warning); })); }
                        catch { }
                    }
                });
            };
            m.Items.Add(clashItem);
            m.Items.Add(new ToolStripSeparator());

            List<KeyValuePair<string, string>> browsers = DetectInstalledBrowsersHost();
            if (browsers.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem("未检测到已安装浏览器（请在托盘菜单手动指定）");
                none.Enabled = false;
                m.Items.Add(none);
            }
            else
            {
                foreach (KeyValuePair<string, string> kv in browsers)
                {
                    string bPath = kv.Value;
                    ToolStripMenuItem it = new ToolStripMenuItem("打开独立 " + kv.Key);
                    it.Click += delegate
                    {
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try { LaunchIsolatedBrowser("", bPath); }
                            catch (Exception ex) { Log("toolbar launch browser EX " + ex.Message); }
                        });
                    };
                    m.Items.Add(it);
                }
            }
            m.Show(btnBrowser, new Point(0, btnBrowser.Height));
        }

        static void OpenResolutionDialog()
        {
            if (form == null) return;
            if (form.InvokeRequired)
            {
                try { form.BeginInvoke(new Action(OpenResolutionDialog)); } catch { }
                return;
            }
            try
            {
                Screen scr = Screen.FromControl(form);
                Size canvas = (ax != null && ax.Width > 0 && ax.Height > 0) ? new Size(ax.Width, ax.Height) : new Size(width, height);
                using (ResolutionDialog dlg = new ResolutionDialog(
                    width, height, dpiScale, AutoResizeWithWindow,
                    canvas, scr.Bounds.Size, appIcon,
                    delegate (int nw, int nh, int ndpi, bool adjWin, bool autoRes)
                    {
                        AutoResizeWithWindow = autoRes;
                        DoResizeCore(nw, nh, ndpi, adjWin);
                    }))
                {
                    if (form.Interactive && form.Visible) dlg.ShowDialog(form);
                    else
                    {
                        dlg.StartPosition = FormStartPosition.CenterScreen;
                        dlg.ShowDialog();
                    }
                }
            }
            catch (Exception ex) { Log("OpenResolutionDialog EX " + ex); }
        }

        public static void SaveLastInteractiveBounds()
        {
            if (form != null && form.Interactive && !isFullscreen && form.WindowState == FormWindowState.Normal)
            {
                lastNormalBounds = form.Bounds;
            }
        }

        public static void ScheduleAutoResizeIfEnabled()
        {
            if (!AutoResizeWithWindow || !windowVisible || state != "connected" || form == null || !form.Interactive) return;
            if (form.WindowState == FormWindowState.Minimized) return;
            try
            {
                autoResizeTimer.Stop();
                autoResizeTimer.Start();
            }
            catch { }
        }

        static void OnAutoResizeTick(object sender, EventArgs e)
        {
            autoResizeTimer.Stop();
            if (!AutoResizeWithWindow || !windowVisible || state != "connected" || form == null || !form.Interactive || ax == null) return;
            if (form.WindowState == FormWindowState.Minimized) return;

            int tw = NormalizeEven(ax.Width, 640, 3840);
            int th = NormalizeEven(ax.Height, 480, 2160);
            if (Math.Abs(tw - width) < 4 && Math.Abs(th - height) < 4) return;
            try
            {
                Log("auto-resize window -> " + tw + "x" + th);
                DoResizeCore(tw, th, dpiScale, false);
            }
            catch (Exception ex) { Log("auto-resize EX " + ex.Message); }
        }

        static void SetAlwaysOnTop(bool on)
        {
            if (form == null) return;
            if (form.InvokeRequired) { try { form.BeginInvoke(new Action(delegate { SetAlwaysOnTop(on); })); } catch { } return; }
            alwaysOnTop = on;
            if (form.Interactive) form.TopMost = alwaysOnTop;
            UpdateToolbarInfo();
        }

        static void SetFullscreen(bool on)
        {
            if (form == null) return;
            if (form.InvokeRequired) { try { form.BeginInvoke(new Action(delegate { SetFullscreen(on); })); } catch { } return; }
            if (!form.Interactive) ShowViewer();
            if (isFullscreen == on) return;

            if (on)
            {
                preFsWindowState = form.WindowState;
                preFsBounds = form.Bounds;
                Screen scr = Screen.FromControl(form);
                isFullscreen = true;
                topBar.Visible = false;
                form.WindowState = FormWindowState.Normal;
                form.FormBorderStyle = FormBorderStyle.None;
                form.Bounds = scr.Bounds;
                form.TopMost = true;
                ShowFullscreenBar(scr);
                if (AutoResizeWithWindow) ScheduleAutoResizeIfEnabled();
            }
            else
            {
                isFullscreen = false;
                CloseFullscreenBar();
                form.TopMost = alwaysOnTop;
                form.FormBorderStyle = FormBorderStyle.Sizable;
                ApplyToolbarLayout();
                if (!preFsBounds.IsEmpty) form.Bounds = preFsBounds;
                form.WindowState = preFsWindowState;
                if (AutoResizeWithWindow) ScheduleAutoResizeIfEnabled();
            }
            UpdateToolbarInfo();
        }

        static void ShowFullscreenBar(Screen scr)
        {
            CloseFullscreenBar();
            fsBar = new FullscreenBarForm(
                scr,
                delegate { SetFullscreen(false); },
                delegate { OpenResolutionDialog(); },
                delegate { SetFullscreen(false); HideViewer("toolbar"); });
            fsBar.Show(form);
        }

        static void CloseFullscreenBar()
        {
            if (fsBar != null)
            {
                try { fsBar.Close(); fsBar.Dispose(); } catch { }
                fsBar = null;
            }
        }

        static void BeginConnect()
        {
            try
            {
                ocx = ax.GetOcxObject();
                if (ocx == null) { state = "error"; message = "RDP ActiveX 控件未创建"; return; }

                SetProp(ocx, "Server", "localhost");
                string userName = Environment.UserName;
                if (!string.IsNullOrEmpty(userName)) SetProp(ocx, "UserName", userName);
                SetProp(ocx, "DesktopWidth", width);
                SetProp(ocx, "DesktopHeight", height);

                object adv = GetProp(ocx, "AdvancedSettings9");
                SetProp(adv, "EnableCredSspSupport", true);
                SetProp(adv, "RedirectClipboard", !DisableClipboardSync);
                SetProp(adv, "SmartSizing", true);
                Log("RedirectClipboard=" + (!DisableClipboardSync));

                string pw = ReadPassword();
                if (pw != null)
                {
                    try { SetProp(adv, "ClearTextPassword", pw); Log("password set len=" + pw.Length); }
                    catch (Exception ex) { Log("set password EX " + ex.Message); }
                }
                else Log("no stored TERMSRV credential");

                try
                {
                    var ext = (IMsRdpExtendedSettings)ocx;
                    object val = true;
                    ext.set_Property("ConnectToChildSession", ref val);
                    try { object bg = true; ext.set_Property("AllowBackgroundInput", ref bg); } catch { }
                    if (dpiScale != 100)
                    {
                        try
                        {
                            object dVal = (uint)dpiScale;
                            ext.set_Property("DesktopScaleFactor", ref dVal);
                            object devVal = (uint)100;
                            ext.set_Property("DeviceScaleFactor", ref devVal);
                        }
                        catch (Exception dex) { Log("initial dpi prop EX " + dex.Message); }
                    }
                    Log("ConnectToChildSession set");
                }
                catch (Exception ex) { Log("extended EX " + ex); }

                connectStart = DateTime.UtcNow;
                state = "connecting";
                UpdateToolbarInfo();
                try { InvokeMethod(ocx, "Connect"); Log("Connect returned"); }
                catch (Exception ex) { state = "error"; message = "Connect 失败: " + ex.Message; Log("Connect EX " + ex); UpdateToolbarInfo(); }
            }
            catch (Exception ex) { state = "error"; message = ex.Message; Log("BeginConnect EX " + ex); UpdateToolbarInfo(); }
        }

        static void ToggleClipboardSync(bool disableSync)
        {
            if (form == null) return;
            if (form.InvokeRequired) { try { form.BeginInvoke(new Action(delegate { ToggleClipboardSync(disableSync); })); } catch { } return; }
            if (DisableClipboardSync == disableSync) return;
            DisableClipboardSync = disableSync;
            Log("DisableClipboardSync changed -> " + DisableClipboardSync);
            UpdateToolbarInfo();
            if (state == "connected" || connected == 1)
            {
                ReconnectDesktop();
            }
        }

        static void RecreateRdpControl()
        {
            try
            {
                if (ax != null)
                {
                    rdpHostPanel.Controls.Remove(ax);
                    try { ax.Dispose(); } catch { }
                    ax = null;
                }
                ocx = null;
                inputWindow = IntPtr.Zero;
                ax = new RdpAx(RDP_CLSID);
                ax.Dock = DockStyle.Fill;
                rdpHostPanel.Controls.Add(ax);
                ax.CreateControl();
                Log("RdpAx control recreated cleanly");
            }
            catch (Exception ex) { Log("RecreateRdpControl EX " + ex.Message); }
        }

        static void ReconnectDesktop()
        {
            if (form == null) return;
            if (form.InvokeRequired) { try { form.BeginInvoke(new Action(ReconnectDesktop)); } catch { } return; }
            if (reconnectingHost) { Log("reconnect already in progress; skipped"); return; }
            reconnectingHost = true;
            Log("reconnect requested");
            state = "connecting";
            UpdateToolbarInfo();
            try
            {
                if (ocx != null && Convert.ToInt32(GetProp(ocx, "Connected")) != 0)
                {
                    InvokeMethod(ocx, "Disconnect");
                }
            }
            catch (Exception ex) { Log("reconnect Disconnect EX " + ex.Message); }
            connectedOnce = false;
            connected = 0;
            sessionId = -1;
            inputWindow = IntPtr.Zero;
            message = "";

            int totalTicks = 0;
            int zeroTicks = 0;
            System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
            poll.Interval = 150;
            poll.Tick += delegate
            {
                totalTicks++;
                int c = 0;
                try { if (ocx != null) c = Convert.ToInt32(GetProp(ocx, "Connected")); } catch { c = 0; }
                if (c == 0) zeroTicks++; else zeroTicks = 0;
                // Wait at least 5 consecutive ticks (750ms) after Connected==0 so WTS child session finishes teardown
                if (zeroTicks >= 5 || totalTicks >= 35)
                {
                    poll.Stop();
                    poll.Dispose();
                    reconnectingHost = false;
                    // Recreate ActiveX control cleanly so stale disconnected COM state never wedges Connect()
                    RecreateRdpControl();
                    BeginConnect();
                }
            };
            poll.Start();
        }

        static string ReadPassword()
        {
            string[] targets = new string[] { "TERMSRV/localhost", "TERMSRV/127.0.0.1", "TERMSRV/" + Environment.MachineName };
            foreach (string t in targets)
            {
                try
                {
                    IntPtr p;
                    if (!CredReadW(t, 1, 0, out p)) continue;
                    try
                    {
                        var c = (CREDENTIAL)Marshal.PtrToStructure(p, typeof(CREDENTIAL));
                        if (c.CredentialBlobSize > 0 && c.CredentialBlob != IntPtr.Zero)
                        {
                            return Marshal.PtrToStringUni(c.CredentialBlob, c.CredentialBlobSize / 2);
                        }
                    }
                    finally { CredFree(p); }
                }
                catch { }
            }
            return null;
        }

        static object GetProp(object o, string name)
        {
            return o.GetType().InvokeMember(name, System.Reflection.BindingFlags.GetProperty, null, o, null);
        }

        static void SetProp(object o, string name, object v)
        {
            o.GetType().InvokeMember(name, System.Reflection.BindingFlags.SetProperty, null, o, new object[] { v });
        }

        static object InvokeMethod(object o, string name, params object[] args)
        {
            return o.GetType().InvokeMember(name, System.Reflection.BindingFlags.InvokeMethod, null, o, args);
        }

        static void OnTick(object sender, EventArgs e)
        {
            try
            {
                if (ocx == null) return;
                int c = Convert.ToInt32(GetProp(ocx, "Connected"));
                connected = c;
                if (c == 1 && !connectedOnce)
                {
                    connectedOnce = true;
                    state = "connected";
                    message = "";
                    sessionId = FindChildSessionId();
                    readyAt = DateTime.UtcNow.AddSeconds(3);
                    shotWidth = ax.Width; shotHeight = ax.Height;
                    Log("connected sessionId=" + sessionId + " shot=" + shotWidth + "x" + shotHeight);
                    UpdateToolbarInfo();
                }
                if (connected == 1 && sessionId < 0)
                {
                    sessionId = FindChildSessionId();
                    if (sessionId >= 0)
                    {
                        Log("sessionId found=" + sessionId);
                        UpdateToolbarInfo();
                    }
                }
                else if (connectedOnce && c == 0)
                {
                    connectedOnce = false;
                    state = "disconnected";
                    message = "与子会话的连接已断开";
                    Log("disconnected");
                    UpdateToolbarInfo();
                }
                if (state == "connecting" && (DateTime.UtcNow - connectStart).TotalSeconds > 45)
                {
                    state = "error";
                    message = "连接子会话超时（45 秒）";
                    Log("connect timeout");
                    UpdateToolbarInfo();
                }
            }
            catch (Exception ex) { Log("tick EX " + ex.Message); }
        }

        static int FindChildSessionId()
        {
            IntPtr p = IntPtr.Zero; int count = 0;
            try
            {
                if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out p, out count)) return -1;
                int size = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                int mine = System.Diagnostics.Process.GetCurrentProcess().SessionId;
                for (int i = 0; i < count; i++)
                {
                    var info = (WTS_SESSION_INFO)Marshal.PtrToStructure(IntPtr.Add(p, i * size), typeof(WTS_SESSION_INFO));
                    if (info.SessionId != mine && info.State == 0) return info.SessionId;
                }
            }
            catch (Exception ex) { Log("FindChildSession EX " + ex.Message); }
            finally { if (p != IntPtr.Zero) WTSFreeMemory(p); }
            return -1;
        }

        static void StartHttp()
        {
            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
                listener.Start();
                listenerThread = new Thread(HttpLoop);
                listenerThread.IsBackground = true;
                listenerThread.Start();
                Log("http listening on " + port);
            }
            catch (Exception ex)
            {
                Log("HttpListener start EX " + ex);
                state = "error"; message = "本地 HTTP 服务启动失败: " + ex.Message;
            }
        }

        static void HttpLoop()
        {
            while (listener != null && listener.IsListening)
            {
                try
                {
                    HttpListenerContext c = listener.GetContext();
                    ThreadPool.QueueUserWorkItem(delegate (object _) { HandleHttp(c); });
                }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { Log("HttpLoop EX " + ex.Message); }
            }
        }

        static void WriteJson(HttpListenerContext c, Dictionary<string, object> o)
        {
            var js = new JavaScriptSerializer();
            byte[] b = Encoding.UTF8.GetBytes(js.Serialize(o));
            c.Response.StatusCode = 200;
            c.Response.ContentType = "application/json; charset=utf-8";
            c.Response.ContentLength64 = b.Length;
            c.Response.OutputStream.Write(b, 0, b.Length);
            c.Response.Close();
        }

        static Dictionary<string, object> StatusMap()
        {
            var d = new Dictionary<string, object>();
            d["state"] = state;
            d["connected"] = connected;
            d["sessionId"] = sessionId;
            d["width"] = width;
            d["height"] = height;
            d["dpiScale"] = dpiScale;
            d["screenWidth"] = shotWidth > 0 ? shotWidth : width;
            d["screenHeight"] = shotHeight > 0 ? shotHeight : height;
            d["zoomPercent"] = (width > 0 && shotWidth > 0) ? (int)Math.Round(shotWidth * 100.0 / width) : 100;
            d["message"] = message;
            d["ready"] = (state == "connected" && DateTime.UtcNow >= readyAt);
            d["guiReady"] = (state == "connected" && sessionId >= 0);
            d["windowVisible"] = windowVisible;
            d["minimized"] = (form != null && form.Interactive && form.WindowState == FormWindowState.Minimized);
            d["hiddenCount"] = hiddenCount;
            d["lastHideReason"] = lastHideReason;
            d["autoResizeWithWindow"] = AutoResizeWithWindow;
            d["closeToTray"] = CloseToTray;
            d["minimizeToTray"] = MinimizeToTray;
            d["disableClipboardSync"] = DisableClipboardSync;
            d["alwaysOnTop"] = alwaysOnTop;
            d["fullscreen"] = isFullscreen;
            d["toolbarCollapsed"] = toolbarCollapsed;
            d["windowX"] = lastNormalBounds.IsEmpty ? int.MinValue : lastNormalBounds.X;
            d["windowY"] = lastNormalBounds.IsEmpty ? int.MinValue : lastNormalBounds.Y;
            d["windowW"] = lastNormalBounds.IsEmpty ? 0 : lastNormalBounds.Width;
            d["windowH"] = lastNormalBounds.IsEmpty ? 0 : lastNormalBounds.Height;
            d["pid"] = System.Diagnostics.Process.GetCurrentProcess().Id;
            d["port"] = port;
            return d;
        }

        static void HandleHttp(HttpListenerContext c)
        {
            try
            {
                string path = c.Request.Url.AbsolutePath;
                if (path.EndsWith("/")) path = path.TrimEnd('/');
                string sub = path.Substring(path.LastIndexOf('/') + 1);
                if (c.Request.HttpMethod == "GET" && (sub == "health" || sub == "status"))
                {
                    WriteJson(c, StatusMap());
                    return;
                }
                if (c.Request.HttpMethod == "GET" && sub == "screenshot")
                {
                    byte[] jpg = GetShot();
                    if (jpg == null)
                    {
                        var err = new Dictionary<string, object>(); err["error"] = "not ready: " + state;
                        WriteJson(c, err); return;
                    }
                    c.Response.StatusCode = 200;
                    c.Response.ContentType = "image/jpeg";
                    c.Response.ContentLength64 = jpg.Length;
                    c.Response.OutputStream.Write(jpg, 0, jpg.Length);
                    c.Response.Close();
                    return;
                }
                if (c.Request.HttpMethod == "POST" && sub == "input")
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    string reply = RunInput(body);
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && sub == "stop")
                {
                    var d = new Dictionary<string, object>(); d["ok"] = true; WriteJson(c, d);
                    try { form.BeginInvoke(new Action(StopDesktop)); } catch { }
                    return;
                }
                if (c.Request.HttpMethod == "POST" && sub == "reconnect")
                {
                    ReconnectDesktop();
                    var d = new Dictionary<string, object>(); d["ok"] = true; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/show"))
                {
                    ShowViewer();
                    var d = new Dictionary<string, object>(); d["ok"] = true; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/hide"))
                {
                    HideViewer("api");
                    var d = new Dictionary<string, object>(); d["ok"] = true; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/toggle"))
                {
                    bool nowVisible = false;
                    RunOnUi(delegate
                    {
                        if (form != null && form.Interactive && windowVisible && form.WindowState != FormWindowState.Minimized)
                        {
                            HideViewer("toggle");
                            nowVisible = false;
                        }
                        else
                        {
                            ShowViewer();
                            nowVisible = true;
                        }
                        return "ok";
                    }, 5000);
                    var d = new Dictionary<string, object>(); d["ok"] = true; d["windowVisible"] = nowVisible; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/fit"))
                {
                    RunOnUi(delegate { FitWindowToScreen(); return "ok"; }, 5000);
                    var d = new Dictionary<string, object>(); d["ok"] = true; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/topmost"))
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    var ser = new JavaScriptSerializer();
                    var req = string.IsNullOrEmpty(body) ? new Dictionary<string, object>() : (Dictionary<string, object>)ser.DeserializeObject(body);
                    bool val = req.ContainsKey("enabled") ? Bool(req, "enabled", !alwaysOnTop) : !alwaysOnTop;
                    SetAlwaysOnTop(val);
                    var d = new Dictionary<string, object>(); d["ok"] = true; d["alwaysOnTop"] = val; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/fullscreen"))
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    var ser = new JavaScriptSerializer();
                    var req = string.IsNullOrEmpty(body) ? new Dictionary<string, object>() : (Dictionary<string, object>)ser.DeserializeObject(body);
                    bool val = req.ContainsKey("enabled") ? Bool(req, "enabled", !isFullscreen) : !isFullscreen;
                    SetFullscreen(val);
                    var d = new Dictionary<string, object>(); d["ok"] = true; d["fullscreen"] = val; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/dialog/resolution"))
                {
                    OpenResolutionDialog();
                    var d = new Dictionary<string, object>(); d["ok"] = true; WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/launch/browser"))
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    string extraArgs = "";
                    string overrideExe = "";
                    try
                    {
                        if (!string.IsNullOrEmpty(body))
                        {
                            var ser = new JavaScriptSerializer();
                            var req = (Dictionary<string, object>)ser.DeserializeObject(body);
                            extraArgs = Str(req, "url");
                            overrideExe = Str(req, "browserPath");
                        }
                    }
                    catch { }
                    string reply = LaunchIsolatedBrowser(extraArgs, overrideExe);
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/launch/clash-panel"))
                {
                    string reply = LaunchClashPanel();
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/launch/cmd"))
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    string cmd = "";
                    try
                    {
                        var ser = new JavaScriptSerializer();
                        var req = (Dictionary<string, object>)ser.DeserializeObject(body);
                        cmd = Str(req, "command");
                    }
                    catch { }
                    string reply = LaunchCommandInChildSession(cmd);
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && sub == "settings")
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    string reply = RunOnUi(delegate { return ApplySettingsJson(body); }, 5000);
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && sub == "resize")
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    string reply = RunOnUi(delegate { return DoResize(body); }, 10000);
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    d["width"] = width; d["height"] = height; d["dpiScale"] = dpiScale;
                    WriteJson(c, d); return;
                }
                if (c.Request.HttpMethod == "POST" && path.EndsWith("/window/scale"))
                {
                    string body; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = r.ReadToEnd();
                    string reply = RunOnUi(delegate { return DoScale(body); }, 5000);
                    var d = new Dictionary<string, object>(); d["ok"] = reply == "ok"; d["reply"] = reply;
                    WriteJson(c, d); return;
                }
                var nf = new Dictionary<string, object>(); nf["error"] = "not found";
                WriteJson(c, nf);
            }
            catch (Exception ex)
            {
                try { Log("HandleHttp EX " + ex.Message); } catch { }
                try { c.Response.StatusCode = 500; c.Response.Close(); } catch { }
            }
        }

        static string RunOnUi(Func<string> work, int timeoutMs)
        {
            string reply = "ok";
            try
            {
                var done = new ManualResetEvent(false);
                form.BeginInvoke(new Action(delegate
                {
                    try { reply = work(); }
                    catch (Exception ex) { reply = "err: " + ex.Message; }
                    finally { done.Set(); }
                }));
                if (!done.WaitOne(timeoutMs)) return "err: ui timeout";
            }
            catch (Exception ex) { return "err: " + ex.Message; }
            return reply;
        }

        static string ApplySettingsJson(string body)
        {
            var ser = new JavaScriptSerializer();
            var d = (Dictionary<string, object>)ser.DeserializeObject(body);
            if (d == null) return "ok";
            if (d.ContainsKey("autoResizeWithWindow")) AutoResizeWithWindow = Bool(d, "autoResizeWithWindow", AutoResizeWithWindow);
            if (d.ContainsKey("closeToTray")) CloseToTray = Bool(d, "closeToTray", CloseToTray);
            if (d.ContainsKey("minimizeToTray")) MinimizeToTray = Bool(d, "minimizeToTray", MinimizeToTray);
            if (d.ContainsKey("disableClipboardSync")) ToggleClipboardSync(Bool(d, "disableClipboardSync", DisableClipboardSync));
            if (d.ContainsKey("alwaysOnTop")) SetAlwaysOnTop(Bool(d, "alwaysOnTop", alwaysOnTop));
            if (d.ContainsKey("toolbarCollapsed"))
            {
                toolbarCollapsed = Bool(d, "toolbarCollapsed", toolbarCollapsed);
                ApplyToolbarLayout();
            }
            UpdateToolbarInfo();
            if (AutoResizeWithWindow) ScheduleAutoResizeIfEnabled();
            return "ok";
        }

        static byte[] GetShot()
        {
            if (state != "connected" || DateTime.UtcNow < readyAt) return null;
            lock (shotLock)
            {
                byte[] result = null;
                try
                {
                    form.Invoke(new MethodInvoker(delegate
                    {
                        try { result = ShotUi(); } catch (Exception ex) { Log("ShotUi EX " + ex.Message); }
                    }));
                }
                catch (Exception ex) { Log("GetShot invoke EX " + ex.Message); }
                return result;
            }
        }

        static byte[] ShotUi()
        {
            int w = ax.Width, h = ax.Height;
            if (w <= 0 || h <= 0) return null;
            using (var bmp = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    try { PrintWindow(ax.Handle, hdc, 2); } finally { g.ReleaseHdc(hdc); }
                }
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Jpeg);
                    return ms.ToArray();
                }
            }
        }

        static string RunInput(string body)
        {
            return RunOnUi(delegate { return DoInput(body); }, 5000);
        }

        static void BringWindowToFront()
        {
            if (form == null) return;
            if (form.WindowState == FormWindowState.Minimized)
            {
                ShowWindow(form.Handle, SW_RESTORE);
                form.WindowState = FormWindowState.Normal;
            }
            bool prevTop = form.TopMost;
            if (!prevTop)
            {
                form.TopMost = true;
                form.TopMost = false;
            }
            form.BringToFront();
            SetForegroundWindow(form.Handle);
            form.Activate();
        }

        static void ShowViewer()
        {
            if (form == null) return;
            if (form.InvokeRequired)
            {
                try { form.BeginInvoke(new Action(ShowViewer)); } catch { }
                return;
            }
            try
            {
                if (state != "connected" && state != "disconnected") { Log("show viewer ignored: state=" + state); return; }
                if (form.Interactive)
                {
                    BringWindowToFront();
                    windowVisible = true;
                    UpdateToolbarInfo();
                    return;
                }
                form.Interactive = true;
                form.FormBorderStyle = isFullscreen ? FormBorderStyle.None : FormBorderStyle.Sizable;
                form.ShowInTaskbar = true;
                form.MinimizeBox = true;
                form.MaximizeBox = true;
                form.ControlBox = true;
                form.Opacity = 1.0;
                form.TopMost = alwaysOnTop || isFullscreen;
                ApplyToolbarLayout();

                if (!lastNormalBounds.IsEmpty && !isFullscreen)
                {
                    Rectangle wa = Screen.FromRectangle(lastNormalBounds).WorkingArea;
                    int w = Math.Min(lastNormalBounds.Width, wa.Width);
                    int h = Math.Min(lastNormalBounds.Height, wa.Height);
                    int x = Math.Max(wa.Left, Math.Min(lastNormalBounds.Left, wa.Right - w));
                    int y = Math.Max(wa.Top, Math.Min(lastNormalBounds.Top, wa.Bottom - h));
                    form.StartPosition = FormStartPosition.Manual;
                    form.WindowState = FormWindowState.Normal;
                    form.Bounds = new Rectangle(x, y, Math.Max(640, w), Math.Max(420, h));
                }
                else
                {
                    FitWindowToScreenCore(width, height, true);
                }

                form.Show();
                BringWindowToFront();
                windowVisible = true;
                shotWidth = ax.Width; shotHeight = ax.Height;
                UpdateToolbarInfo();
                Log("viewer shown window=" + form.Width + "x" + form.Height + " ax=" + ax.Width + "x" + ax.Height);
            }
            catch (Exception ex) { Log("ShowViewer EX " + ex); }
        }

        public static void HideViewer() { HideViewer("unknown"); }

        public static void HideViewer(string reason)
        {
            if (form == null) return;
            if (form.InvokeRequired)
            {
                try { form.BeginInvoke(new Action(delegate { HideViewer(reason); })); } catch { }
                return;
            }
            try
            {
                if (!form.Interactive) return;
                if (isFullscreen)
                {
                    isFullscreen = false;
                    CloseFullscreenBar();
                }
                SaveLastInteractiveBounds();
                form.Interactive = false;
                form.TopMost = false;
                topBar.Visible = false;
                form.Hide();
                form.FormBorderStyle = FormBorderStyle.None;
                form.ShowInTaskbar = false;
                form.Opacity = 0.01;
                form.Text = "智境桌面 Host";
                form.WindowState = FormWindowState.Normal;
                form.Location = new Point(0, 0);
                form.ClientSize = new Size(width, height);
                form.Show();
                windowVisible = false;
                hiddenCount++;
                lastHideReason = reason ?? "";
                shotWidth = ax.Width; shotHeight = ax.Height;
                Log("viewer hidden reason=" + lastHideReason);
            }
            catch (Exception ex) { Log("HideViewer EX " + ex); }
        }

        static void FitWindowToScreen()
        {
            if (form == null || !form.Interactive) return;
            if (isFullscreen) SetFullscreen(false);
            FitWindowToScreenCore(width, height, true);
        }

        static void FitWindowToScreenCore(int targetDeskW, int targetDeskH, bool centerOnScreen)
        {
            if (form == null) return;
            Screen scr = Screen.FromControl(form);
            Rectangle wa = scr.WorkingArea;
            int chromeW = Math.Max(16, form.Width - form.ClientSize.Width);
            int chromeH = Math.Max(38, form.Height - form.ClientSize.Height);
            int barH = CurrentToolbarHeight();

            int maxCanvasW = Math.Max(640, wa.Width - chromeW - 32);
            int maxCanvasH = Math.Max(420, wa.Height - chromeH - barH - 32);

            double scale = Math.Min(1.0, Math.Min((double)maxCanvasW / targetDeskW, (double)maxCanvasH / targetDeskH));
            int canvasW = Math.Max(480, (int)Math.Round(targetDeskW * scale));
            int canvasH = Math.Max(320, (int)Math.Round(targetDeskH * scale));

            form.WindowState = FormWindowState.Normal;
            form.ClientSize = new Size(canvasW, canvasH + barH);

            if (centerOnScreen)
            {
                int x = wa.Left + Math.Max(0, (wa.Width - form.Width) / 2);
                int y = wa.Top + Math.Max(0, (wa.Height - form.Height) / 2);
                form.Location = new Point(x, y);
            }
            else
            {
                int x = Math.Max(wa.Left, Math.Min(form.Left, wa.Right - form.Width));
                int y = Math.Max(wa.Top, Math.Min(form.Top, wa.Bottom - form.Height));
                form.Location = new Point(x, y);
            }

            SaveLastInteractiveBounds();
            shotWidth = ax.Width; shotHeight = ax.Height;
            UpdateToolbarInfo();
        }

        static string DoResize(string body)
        {
            var ser = new JavaScriptSerializer();
            var d = (Dictionary<string, object>)ser.DeserializeObject(body);
            int nw = Int(d, "width", 0);
            int nh = Int(d, "height", 0);
            int ndpi = d.ContainsKey("dpiScale") ? NormalizeDpi(Int(d, "dpiScale", dpiScale)) : dpiScale;
            bool adjWin = d.ContainsKey("adjustWindow") ? Bool(d, "adjustWindow", true) : true;
            if (d.ContainsKey("matchWindow") && Bool(d, "matchWindow", false))
            {
                if (ax == null || ax.Width < 640 || ax.Height < 480) throw new Exception("当前窗口尺寸过小（需至少 640×480）");
                nw = ax.Width;
                nh = ax.Height;
                adjWin = false;
            }
            DoResizeCore(nw, nh, ndpi, adjWin);
            return "ok";
        }

        static void DoResizeCore(int nw, int nh, int newDpi, bool adjustWindow)
        {
            if (nw < 640 || nw > 3840 || nh < 480 || nh > 2160)
                throw new Exception("分辨率超出范围（640–3840 × 480–2160）");
            if (state != "connected")
                throw new Exception("虚拟桌面未连接");

            nw = NormalizeEven(nw, 640, 3840);
            nh = NormalizeEven(nh, 480, 2160);
            newDpi = NormalizeDpi(newDpi);

            // Physical size in millimeters (~96 DPI baseline), clamped to valid RDP range [200..10000]
            uint physW = (uint)Math.Max(200, Math.Min(10000, (int)Math.Round(nw * 25.4 / 96.0)));
            uint physH = (uint)Math.Max(200, Math.Min(10000, (int)Math.Round(nh * 25.4 / 96.0)));

            Log("resize request " + nw + "x" + nh + " dpi=" + newDpi + " phys=" + physW + "x" + physH + " adjustWin=" + adjustWindow);

            Exception lastEx = null;
            bool ok = false;
            for (int attempt = 0; attempt < 2 && !ok; attempt++)
            {
                try
                {
                    if (attempt > 0) Thread.Sleep(350);
                    object st = InvokeMethod(ocx, "UpdateSessionDisplaySettings",
                        (uint)nw, (uint)nh, physW, physH, (uint)0, (uint)newDpi, (uint)100);
                    Log("UpdateSessionDisplaySettings ok attempt=" + attempt + " ret=" + Convert.ToString(st));
                    ok = true;
                }
                catch (Exception ex)
                {
                    lastEx = ex.InnerException ?? ex;
                    Log("UpdateSessionDisplaySettings attempt=" + attempt + " EX " + lastEx.Message);
                    // Fallback: if non-100 DPI caused E_INVALIDARG, try 100% DPI once
                    if (attempt == 0 && newDpi != 100)
                    {
                        try
                        {
                            object st2 = InvokeMethod(ocx, "UpdateSessionDisplaySettings",
                                (uint)nw, (uint)nh, physW, physH, (uint)0, (uint)100, (uint)100);
                            Log("UpdateSessionDisplaySettings fallback dpi=100 ok ret=" + Convert.ToString(st2));
                            newDpi = 100;
                            ok = true;
                        }
                        catch (Exception ex2)
                        {
                            lastEx = ex2.InnerException ?? ex2;
                            Log("UpdateSessionDisplaySettings fallback EX " + lastEx.Message);
                        }
                    }
                }
            }

            if (!ok) throw (lastEx ?? new Exception("UpdateSessionDisplaySettings 调用失败"));

            width = nw;
            height = nh;
            dpiScale = newDpi;
            message = "";
            lastResizeUtc = DateTime.UtcNow;
            readyAt = DateTime.UtcNow.AddSeconds(2);

            if (form.Interactive)
            {
                if (adjustWindow && !isFullscreen && form.WindowState == FormWindowState.Normal)
                {
                    FitWindowToScreenCore(width, height, false);
                }
                else
                {
                    UpdateToolbarInfo();
                }
            }
            else
            {
                form.ClientSize = new Size(width, height);
                shotWidth = ax.Width; shotHeight = ax.Height;
            }
        }

        static string DoScale(string body)
        {
            var ser = new JavaScriptSerializer();
            var d = (Dictionary<string, object>)ser.DeserializeObject(body);
            int percent = Int(d, "percent", 100);
            ApplyWindowScale(percent);
            return "ok";
        }

        static void ApplyWindowScale(int percent)
        {
            if (percent < 30 || percent > 200) throw new Exception("缩放比例超出范围（30–200%）");
            if (state != "connected") throw new Exception("虚拟桌面未连接");
            if (!form.Interactive) ShowViewer();
            if (isFullscreen) SetFullscreen(false);

            Screen scr = Screen.FromControl(form);
            Rectangle wa = scr.WorkingArea;
            int chromeW = Math.Max(16, form.Width - form.ClientSize.Width);
            int chromeH = Math.Max(38, form.Height - form.ClientSize.Height);
            int barH = CurrentToolbarHeight();

            int cw = Math.Max(320, (int)Math.Round(width * percent / 100.0));
            int ch = Math.Max(240, (int)Math.Round(height * percent / 100.0));
            cw = Math.Min(cw, Math.Max(320, wa.Width - chromeW));
            ch = Math.Min(ch, Math.Max(240, wa.Height - chromeH - barH));

            form.WindowState = FormWindowState.Normal;
            form.ClientSize = new Size(cw, ch + barH);
            int x = Math.Max(wa.Left, Math.Min(form.Left, wa.Right - form.Width));
            int y = Math.Max(wa.Top, Math.Min(form.Top, wa.Bottom - form.Height));
            form.Location = new Point(x, y);
            SaveLastInteractiveBounds();
            shotWidth = ax.Width; shotHeight = ax.Height;
            UpdateToolbarInfo();
            Log("window scale " + percent + "% -> canvas " + cw + "x" + ch + " ax " + ax.Width + "x" + ax.Height);
        }

        static int Int(Dictionary<string, object> d, string k, int defv)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToInt32(d[k]); } catch { }
            return defv;
        }

        static bool Bool(Dictionary<string, object> d, string k, bool defv)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToBoolean(d[k]); } catch { }
            return defv;
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToString(d[k]); } catch { }
            return "";
        }

        static IntPtr GetInputWindow()
        {
            if (inputWindow != IntPtr.Zero) return inputWindow;
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(ax.Handle, delegate (IntPtr h, IntPtr l)
            {
                var sb = new StringBuilder(256);
                GetClassName(h, sb, 256);
                if (sb.ToString() == "IHWindowClass") { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            inputWindow = found;
            Log("inputWindow=" + found);
            return found;
        }

        static Point ToInputPoint(int x, int y)
        {
            Point p = ax.PointToScreen(new Point(x, y));
            POINT pt; pt.X = p.X; pt.Y = p.Y;
            IntPtr h = GetInputWindow();
            ScreenToClient(h, ref pt);
            return new Point(pt.X, pt.Y);
        }

        static void PostMouse(int x, int y, uint msg, int wparam)
        {
            Point p = ToInputPoint(x, y);
            IntPtr lp = (IntPtr)((p.Y << 16) | (p.X & 0xffff));
            PostMessage(GetInputWindow(), msg, (IntPtr)wparam, lp);
        }

        static void MouseMove(int x, int y) { PostMouse(x, y, 0x0200, 0); }
        static void MouseDown(int x, int y) { PostMouse(x, y, 0x0201, 1); }
        static void MouseUp(int x, int y) { PostMouse(x, y, 0x0202, 0); }
        static void RightDown(int x, int y) { PostMouse(x, y, 0x0204, 2); }
        static void RightUp(int x, int y) { PostMouse(x, y, 0x0205, 0); }
        static void MiddleDown(int x, int y) { PostMouse(x, y, 0x0207, 0x10); }
        static void MiddleUp(int x, int y) { PostMouse(x, y, 0x0208, 0); }

        static void ClickAt(int x, int y)
        {
            MouseMove(x, y); MouseDown(x, y); MouseUp(x, y);
        }

        static void DoubleClickAt(int x, int y)
        {
            MouseMove(x, y);
            MouseDown(x, y); MouseUp(x, y); MouseDown(x, y); MouseUp(x, y);
        }

        static void ScrollAt(int x, int y, int delta)
        {
            Point p = ToInputPoint(x, y);
            IntPtr lp = (IntPtr)((p.Y << 16) | (p.X & 0xffff));
            int wp = ((delta & 0xffff) << 16);
            PostMessage(GetInputWindow(), 0x020A, (IntPtr)wp, lp);
        }

        static void DragFromTo(int x1, int y1, int x2, int y2)
        {
            MouseMove(x1, y1); MouseDown(x1, y1);
            for (int i = 1; i <= 12; i++)
            {
                int x = x1 + (x2 - x1) * i / 12;
                int y = y1 + (y2 - y1) * i / 12;
                PostMouse(x, y, 0x0200, 1);
            }
            MouseUp(x2, y2);
        }

        struct KeyInfo { public int Scan; public bool Ext; public KeyInfo(int s, bool e) { Scan = s; Ext = e; } }

        static KeyInfo? LookupKey(string name)
        {
            name = name.ToLowerInvariant();
            switch (name)
            {
                case "ctrl": case "control": return new KeyInfo(0x1D, false);
                case "shift": return new KeyInfo(0x2A, false);
                case "alt": return new KeyInfo(0x38, false);
                case "win": case "windows": return new KeyInfo(0x5B, true);
                case "enter": return new KeyInfo(0x1C, false);
                case "esc": case "escape": return new KeyInfo(0x01, false);
                case "tab": return new KeyInfo(0x0F, false);
                case "space": return new KeyInfo(0x39, false);
                case "backspace": return new KeyInfo(0x0E, false);
                case "delete": case "del": return new KeyInfo(0x53, true);
                case "insert": case "ins": return new KeyInfo(0x52, true);
                case "home": return new KeyInfo(0x47, true);
                case "end": return new KeyInfo(0x4F, true);
                case "pageup": case "pgup": return new KeyInfo(0x49, true);
                case "pagedown": case "pgdn": return new KeyInfo(0x51, true);
                case "up": return new KeyInfo(0x48, true);
                case "down": return new KeyInfo(0x50, true);
                case "left": return new KeyInfo(0x4B, true);
                case "right": return new KeyInfo(0x4D, true);
                case "f1": return new KeyInfo(0x3B, false); case "f2": return new KeyInfo(0x3C, false);
                case "f3": return new KeyInfo(0x3D, false); case "f4": return new KeyInfo(0x3E, false);
                case "f5": return new KeyInfo(0x3F, false); case "f6": return new KeyInfo(0x40, false);
                case "f7": return new KeyInfo(0x41, false); case "f8": return new KeyInfo(0x42, false);
                case "f9": return new KeyInfo(0x43, false); case "f10": return new KeyInfo(0x44, false);
                case "f11": return new KeyInfo(0x57, false); case "f12": return new KeyInfo(0x58, false);
            }
            if (name.Length == 1)
            {
                char ch = name[0];
                uint vk = (uint)Char.ToUpperInvariant(ch);
                int sc = (int)MapVirtualKey(vk, 0);
                if (sc > 0) return new KeyInfo(sc, false);
            }
            return null;
        }

        static readonly int[] NumpadScans = new int[] { 0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49 };
        static readonly int[] NumpadVks   = new int[] { 0x60, 0x61, 0x62, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69 };

        static int KeyInfoToVk(KeyInfo k)
        {
            if (k.Ext)
            {
                if (k.Scan == 0x5B) return 0x5B; // VK_LWIN
                if (k.Scan == 0x53) return 0x2E; // VK_DELETE
                if (k.Scan == 0x52) return 0x2D; // VK_INSERT
                if (k.Scan == 0x47) return 0x24; // VK_HOME
                if (k.Scan == 0x4F) return 0x23; // VK_END
                if (k.Scan == 0x49) return 0x21; // VK_PRIOR
                if (k.Scan == 0x51) return 0x22; // VK_NEXT
                if (k.Scan == 0x48) return 0x26; // VK_UP
                if (k.Scan == 0x50) return 0x28; // VK_DOWN
                if (k.Scan == 0x4B) return 0x25; // VK_LEFT
                if (k.Scan == 0x4D) return 0x27; // VK_RIGHT
            }
            if (k.Scan == 0x1D) return 0x11; // VK_CONTROL
            if (k.Scan == 0x2A) return 0x10; // VK_SHIFT
            if (k.Scan == 0x38) return 0x12; // VK_MENU
            if (k.Scan == 0x1C) return 0x0D; // VK_RETURN
            if (k.Scan == 0x01) return 0x1B; // VK_ESCAPE
            if (k.Scan == 0x0F) return 0x09; // VK_TAB
            if (k.Scan == 0x39) return 0x20; // VK_SPACE
            if (k.Scan == 0x0E) return 0x08; // VK_BACK
            return (int)MapVirtualKey((uint)k.Scan, 1); // MAPVK_VSC_TO_VK
        }

        static void SendCombo(string combo)
        {
            string[] parts = combo.ToLowerInvariant().Split('+');
            var down = new List<KeyInfo>();
            for (int i = 0; i < parts.Length - 1; i++)
            {
                var k = LookupKey(parts[i].Trim());
                if (k.HasValue) down.Add(k.Value);
            }
            var last = LookupKey(parts[parts.Length - 1].Trim());
            if (!last.HasValue) throw new Exception("未知按键: " + parts[parts.Length - 1]);
            down.Add(last.Value);

            var seq = new List<KeyInfo>(); seq.AddRange(down);
            var ups = new List<KeyInfo>(); for (int i = down.Count - 1; i >= 0; i--) ups.Add(down[i]);

            IntPtr ih = GetInputWindow();
            SetFocus(ih);

            // 1) Preferred: IMsRdpInputSink.SendKeyboardEvent (works reliably even without foreground focus)
            var sink = ocx as IMsRdpInputSink;
            if (sink != null)
            {
                bool sinkOk = true;
                for (int i = 0; i < seq.Count; i++)
                {
                    int hr = sink.SendKeyboardEvent(0, (ushort)seq[i].Scan, false, false, seq[i].Ext);
                    if (hr != 0) { Log("SendCombo sink down hr=" + hr.ToString("X")); sinkOk = false; break; }
                }
                if (sinkOk)
                {
                    Thread.Sleep(25);
                    for (int i = 0; i < ups.Count; i++)
                    {
                        int hr = sink.SendKeyboardEvent(0, (ushort)ups[i].Scan, true, false, ups[i].Ext);
                        if (hr != 0) { Log("SendCombo sink up hr=" + hr.ToString("X")); sinkOk = false; break; }
                    }
                }
                if (sinkOk) return;
            }

            // 2) Second: IMsRdpClientNonScriptable.SendKeys
            try
            {
                int count = seq.Count + ups.Count;
                short[] keyUp = new short[count]; int[] keyData = new int[count];
                for (int i = 0; i < count; i++)
                {
                    var k = i < seq.Count ? seq[i] : ups[i - seq.Count];
                    keyUp[i] = (short)(i < seq.Count ? 0 : -1);
                    keyData[i] = k.Scan | (k.Ext ? 0x100 : 0);
                }
                var h1 = GCHandle.Alloc(keyUp, GCHandleType.Pinned);
                var h2 = GCHandle.Alloc(keyData, GCHandleType.Pinned);
                try
                {
                    var ns = (IMsRdpClientNonScriptable)ocx;
                    ns.SendKeys(count, h1.AddrOfPinnedObject(), h2.AddrOfPinnedObject());
                    return;
                }
                finally { h1.Free(); h2.Free(); }
            }
            catch (Exception ex)
            {
                Log("SendCombo SendKeys EX (" + combo + "): " + ex.Message + "; falling back to PostMessage");
            }

            // 3) Third: PostMessage WM_KEYDOWN / WM_KEYUP directly to IHWindowClass
            const uint WM_KEYDOWN = 0x0100;
            const uint WM_KEYUP = 0x0101;
            for (int i = 0; i < seq.Count; i++)
            {
                int vk = KeyInfoToVk(seq[i]);
                int lp = 1 | (seq[i].Scan << 16) | (seq[i].Ext ? (1 << 24) : 0);
                PostMessage(ih, WM_KEYDOWN, (IntPtr)vk, (IntPtr)lp);
                Thread.Sleep(15);
            }
            Thread.Sleep(25);
            for (int i = 0; i < ups.Count; i++)
            {
                int vk = KeyInfoToVk(ups[i]);
                int lp = 1 | (ups[i].Scan << 16) | (ups[i].Ext ? (1 << 24) : 0) | unchecked((int)0xC0000000);
                PostMessage(ih, WM_KEYUP, (IntPtr)vk, (IntPtr)lp);
                Thread.Sleep(15);
            }
        }

        static void SendAsciiBypassIme(string ascii)
        {
            if (string.IsNullOrEmpty(ascii)) return;
            IntPtr ih = GetInputWindow();
            SetFocus(ih);

            // 1) Preferred: IMsRdpInputSink Unicode events (bypasses both IME and clipboard cleanly)
            var sink = ocx as IMsRdpInputSink;
            if (sink != null)
            {
                bool sinkOk = true;
                for (int i = 0; i < ascii.Length; i++)
                {
                    ushort u = (ushort)ascii[i];
                    int hr1 = sink.SendKeyboardEvent(1, u, false, false, false);
                    int hr2 = sink.SendKeyboardEvent(1, u, true, false, false);
                    if (hr1 != 0 || hr2 != 0)
                    {
                        Log("SendKeyboardEvent(Unicode) hr=" + hr1.ToString("X") + "/" + hr2.ToString("X") + "; falling back to Alt+Numpad");
                        sinkOk = false;
                        break;
                    }
                    Thread.Sleep(4);
                }
                if (sinkOk) return;
            }

            // 2) Fallback: Alt + Numpad decimal via WM_SYSKEYDOWN/WM_KEYUP on IHWindowClass (bypasses IME & clipboard)
            try { if (sink != null) sink.SendSyncEvent(0x00000004); } catch { }
            const uint WM_KEYUP = 0x0101;
            const uint WM_SYSKEYDOWN = 0x0104;
            const uint WM_SYSKEYUP = 0x0105;

            foreach (char ch in ascii)
            {
                int code = (int)ch;
                if (code < 32 || code > 126) continue;
                string digits = code.ToString(System.Globalization.CultureInfo.InvariantCulture);

                IntPtr lpAltDown = (IntPtr)(1 | (0x38 << 16) | (1 << 29));
                PostMessage(ih, WM_SYSKEYDOWN, (IntPtr)0x12, lpAltDown);
                Thread.Sleep(4);

                for (int i = 0; i < digits.Length; i++)
                {
                    int d = digits[i] - '0';
                    int scan = NumpadScans[d];
                    int vk = NumpadVks[d];
                    IntPtr lpDown = (IntPtr)(1 | (scan << 16) | (1 << 29));
                    IntPtr lpUp   = (IntPtr)(1 | (scan << 16) | (1 << 29) | unchecked((int)0xC0000000));
                    PostMessage(ih, WM_SYSKEYDOWN, (IntPtr)vk, lpDown);
                    Thread.Sleep(4);
                    PostMessage(ih, WM_SYSKEYUP, (IntPtr)vk, lpUp);
                    Thread.Sleep(4);
                }

                IntPtr lpAltUp = (IntPtr)(1 | (0x38 << 16) | unchecked((int)0xC0000000));
                PostMessage(ih, WM_KEYUP, (IntPtr)0x12, lpAltUp);
                Thread.Sleep(10);
            }
        }

        static string ResolveBrowserCommand(string url, string overrideExe)
        {
            string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string dataDir = Path.Combine(appDir, "data");
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = string.IsNullOrEmpty(la) ? dataDir : Path.Combine(la, "DSH Virtual Desktop");
            string cfgPath = File.Exists(Path.Combine(dataDir, "settings.json"))
                ? Path.Combine(dataDir, "settings.json")
                : Path.Combine(appData, "settings.json");

            string browserExe = !string.IsNullOrEmpty(overrideExe) ? overrideExe.Trim() : "";
            string customProfileRoot = "";
            try
            {
                if (File.Exists(cfgPath))
                {
                    var ser = new JavaScriptSerializer();
                    var cfg = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath, Encoding.UTF8));
                    if (string.IsNullOrEmpty(browserExe)) browserExe = Str(cfg, "browserPath").Trim();
                    customProfileRoot = Str(cfg, "browserProfileDir").Trim();
                }
            }
            catch { }

            if (string.IsNullOrEmpty(browserExe) || !File.Exists(browserExe))
            {
                List<KeyValuePair<string, string>> all = DetectInstalledBrowsersHost();
                if (all.Count > 0) browserExe = all[0].Value;
            }

            if (string.IsNullOrEmpty(browserExe) || !File.Exists(browserExe))
                throw new Exception("未找到可用的浏览器（ego / Chrome / Edge / Brave / Firefox）");

            string exeKey = Path.GetFileNameWithoutExtension(browserExe).ToLowerInvariant();
            if (string.IsNullOrEmpty(exeKey)) exeKey = "browser";
            string profileDir;
            if (!string.IsNullOrEmpty(customProfileRoot) && string.IsNullOrEmpty(overrideExe))
            {
                profileDir = customProfileRoot;
            }
            else
            {
                profileDir = Path.Combine(Path.Combine(dataDir, "browser-profiles"), exeKey);
            }
            try { Directory.CreateDirectory(profileDir); } catch { }

            string exeName = Path.GetFileName(browserExe).ToLowerInvariant();
            string args;
            if (exeName.Contains("firefox"))
            {
                args = "-no-remote -profile \"" + profileDir + "\"";
            }
            else if (exeName.Contains("ego"))
            {
                args = "--user-data-dir=\"" + profileDir + "\" --ego-server-name=dsh-vd --no-first-run --no-default-browser-check --new-window";
            }
            else
            {
                args = "--user-data-dir=\"" + profileDir + "\" --no-first-run --no-default-browser-check --new-window";
            }
            if (!string.IsNullOrEmpty(url)) args += " \"" + url + "\"";
            return "\"" + browserExe + "\" " + args;
        }

        static string LaunchIsolatedBrowser() { return LaunchIsolatedBrowser("", ""); }

        static string LaunchIsolatedBrowser(string url, string overrideExe)
        {
            try
            {
                string cmd = ResolveBrowserCommand(url, overrideExe);
                return LaunchCommandInChildSession(cmd);
            }
            catch (Exception ex)
            {
                return "err: " + ex.Message;
            }
        }

        static string LaunchClashPanel()
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string clashDir = Path.Combine(appData ?? "", "io.github.clash-verge-rev.clash-verge-rev");
                string host = "127.0.0.1";
                int ctrlPort = 9097;
                string secret = "";

                string[] yamlFiles = new string[] { Path.Combine(clashDir, "clash-verge.yaml"), Path.Combine(clashDir, "config.yaml") };
                foreach (string yf in yamlFiles)
                {
                    if (!File.Exists(yf)) continue;
                    try
                    {
                        int linesRead = 0;
                        foreach (string rawLine in File.ReadLines(yf, Encoding.UTF8))
                        {
                            linesRead++;
                            if (linesRead > 200) break;
                            string line = rawLine.Trim();
                            if (line.StartsWith("external-controller:") && host == "127.0.0.1" && ctrlPort == 9097)
                            {
                                string v = line.Substring("external-controller:".Length).Trim().Trim('\'', '"');
                                if (!string.IsNullOrEmpty(v))
                                {
                                    int colon = v.LastIndexOf(':');
                                    if (colon > 0)
                                    {
                                        string hPart = v.Substring(0, colon).Trim();
                                        int pVal;
                                        if (int.TryParse(v.Substring(colon + 1).Trim(), out pVal) && pVal > 0)
                                        {
                                            if (hPart == "0.0.0.0" || hPart == "::" || string.IsNullOrEmpty(hPart)) hPart = "127.0.0.1";
                                            host = hPart;
                                            ctrlPort = pVal;
                                        }
                                    }
                                }
                            }
                            else if (line.StartsWith("secret:") && string.IsNullOrEmpty(secret))
                            {
                                secret = line.Substring("secret:".Length).Trim().Trim('\'', '"');
                            }
                        }
                    }
                    catch { }
                }

                // Quick TCP check to verify Clash Verge external controller is reachable
                bool portOpen = false;
                try
                {
                    using (var tcp = new System.Net.Sockets.TcpClient())
                    {
                        IAsyncResult ar = tcp.BeginConnect(host, ctrlPort, null, null);
                        if (ar.AsyncWaitHandle.WaitOne(600, false) && tcp.Connected) portOpen = true;
                    }
                }
                catch { }
                if (!portOpen)
                {
                    return "err: Clash Verge 外部控制端口 " + host + ":" + ctrlPort + " 未开启。请先在主桌面 Clash Verge 设置中开启「外部控制」。";
                }

                string panelUrl = "https://metacubex.github.io/metacubexd/#/setup?http=true&hostname=" + Uri.EscapeDataString(host) + "&port=" + ctrlPort;
                if (!string.IsNullOrEmpty(secret))
                {
                    panelUrl += "&secret=" + Uri.EscapeDataString(secret);
                }

                // Respect user's configured virtual-desktop browser (via VDBrowser.exe with automatic crash fallback)
                string vdBrowser = Path.Combine(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), "VDBrowser.exe");
                if (File.Exists(vdBrowser))
                {
                    Log("launching Clash panel via VDBrowser -> " + host + ":" + ctrlPort);
                    return LaunchCommandInChildSession("\"" + vdBrowser + "\" --route \"" + panelUrl + "\"");
                }
                Log("launching Clash panel via default isolated browser -> " + host + ":" + ctrlPort);
                return LaunchIsolatedBrowser(panelUrl, "");
            }
            catch (Exception ex)
            {
                return "err: " + ex.Message;
            }
        }

        static string LaunchCommandInChildSession(string command)
        {
            if (string.IsNullOrEmpty(command)) return "err: empty command";
            if (state != "connected") return "err: 虚拟桌面未连接";
            try
            {
                if (!windowVisible)
                {
                    RunOnUi(delegate { ShowViewer(); return "ok"; }, 4000);
                    Thread.Sleep(500);
                }
                bool pureAscii = true;
                foreach (char c in command) { if (c < 32 || c > 126) { pureAscii = false; break; } }

                string runCmd = command;
                if (!pureAscii || command.Length > 200)
                {
                    // Wrap non-ASCII or long command into an ASCII-path %TEMP% .cmd launcher (double '%' for cmd.exe)
                    string batPath = Path.Combine(Path.GetTempPath(), "dsh-vd-run.cmd");
                    File.WriteAllText(batPath, "@echo off\r\nchcp 65001 >nul\r\nstart \"\" " + command.Replace("%", "%%") + "\r\n", new UTF8Encoding(false));
                    runCmd = batPath;
                }

                string r1 = RunOnUi(delegate { SendCombo("win+r"); return "ok"; }, 4000);
                if (r1 != "ok") return r1;
                Thread.Sleep(900);

                string r2 = RunOnUi(delegate
                {
                    SendCombo("ctrl+a");
                    Thread.Sleep(40);
                    SendCombo("backspace");
                    Thread.Sleep(40);
                    SendAsciiBypassIme(runCmd);
                    return "ok";
                }, 12000);
                if (r2 != "ok") return r2;
                Thread.Sleep(250);

                string r3 = RunOnUi(delegate { SendCombo("enter"); return "ok"; }, 4000);
                Log("LaunchCommandInChildSession cmd=" + runCmd + " res=" + r3);
                return r3;
            }
            catch (Exception ex)
            {
                Log("LaunchCommandInChildSession EX " + ex);
                return "err: " + ex.Message;
            }
        }

        static string DoInput(string body)
        {
            var ser = new JavaScriptSerializer();
            var d = (Dictionary<string, object>)ser.DeserializeObject(body);
            string action = Str(d, "action").ToLowerInvariant();
            if (action == "move") { MouseMove(Int(d, "x", 0), Int(d, "y", 0)); return "ok"; }
            if (action == "click") { ClickAt(Int(d, "x", 0), Int(d, "y", 0)); return "ok"; }
            if (action == "double_click") { DoubleClickAt(Int(d, "x", 0), Int(d, "y", 0)); return "ok"; }
            if (action == "right_click") { int x = Int(d, "x", 0), y = Int(d, "y", 0); MouseMove(x, y); RightDown(x, y); RightUp(x, y); return "ok"; }
            if (action == "middle_click") { int x = Int(d, "x", 0), y = Int(d, "y", 0); MouseMove(x, y); MiddleDown(x, y); MiddleUp(x, y); return "ok"; }
            if (action == "drag") { DragFromTo(Int(d, "x1", 0), Int(d, "y1", 0), Int(d, "x2", 0), Int(d, "y2", 0)); return "ok"; }
            if (action == "scroll") { ScrollAt(Int(d, "x", 0), Int(d, "y", 0), Int(d, "delta", -120)); return "ok"; }
            if (action == "type")
            {
                string text = Str(d, "text");
                if (DisableClipboardSync)
                {
                    SendAsciiBypassIme(text == null ? "" : text);
                    return "ok";
                }
                string prevClip = null;
                bool hadText = false;
                try { if (Clipboard.ContainsText()) { prevClip = Clipboard.GetText(); hadText = true; } } catch { }
                try
                {
                    Clipboard.SetText(text == null ? "" : text);
                    Thread.Sleep(450);
                    SendCombo("ctrl+v");
                    Thread.Sleep(150);
                }
                finally
                {
                    if (hadText && prevClip != null) { try { Clipboard.SetText(prevClip); } catch { } }
                }
                return "ok";
            }
            if (action == "key") { SendCombo(Str(d, "key")); return "ok"; }
            throw new Exception("unknown action: " + action);
        }

        public static void StopDesktop()
        {
            if (exiting) return;
            exiting = true;
            Log("stop requested");
            try { CloseFullscreenBar(); } catch { }
            try { if (ocx != null) InvokeMethod(ocx, "Disconnect"); } catch (Exception ex) { Log("Disconnect EX " + ex.Message); }
            try { if (sessionId >= 0) Log("WTSLogoffSession=" + WTSLogoffSession(IntPtr.Zero, sessionId, false)); } catch (Exception ex) { Log("Logoff EX " + ex.Message); }
            state = "stopped";
            windowVisible = false;
            try { if (form != null) form.Interactive = false; } catch { }
            try { if (autoResizeTimer != null) autoResizeTimer.Stop(); } catch { }
            try { if (timer != null) timer.Stop(); } catch { }
            try { if (form != null) form.Close(); } catch { }
        }
    }
}
