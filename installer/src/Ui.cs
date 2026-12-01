// The installer's look: warm paper (light) or warm graphite (dark), following the Windows
// app theme, with one terracotta accent. Palette, keycaps, flat buttons, segmented
// selector, all drawn with GDI+, with no external dependency. The dialogs are in Dialogs.cs,
// the keycap with its progress ring in Hero.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CtrlZ
{
    public static class Theme
    {
        public static bool Dark;
        public static Color Back;       // page
        public static Color Raised;     // inputs, selected segment, keycap face (light)
        public static Color Fill;       // control fill
        public static Color Line;       // hairline
        public static Color Border;     // control border (>= 3:1 against the page)
        public static Color Text, Secondary, Muted;
        public static Color Accent, AccentHi, OnAccent;
        public static Color Ok, Danger, DangerHi;
        public static Color KeyFace, KeyLip;

        // name, light, dark (sRGB hex)
        static readonly string[][] Palette = {
            new[] { "Back",      "F5F4EF", "262624" },
            new[] { "Raised",    "FFFFFF", "302F2D" },
            new[] { "Fill",      "ECEAE3", "3A3936" },
            new[] { "Line",      "DDDAD2", "403F3C" },
            new[] { "Border",    "8A857A", "8A867D" },
            new[] { "Text",      "1F1E1B", "F2F0EA" },
            new[] { "Secondary", "5E5B53", "B7B3AA" },
            new[] { "Muted",     "6A665D", "A9A59C" },
            new[] { "Accent",    "B4532A", "D97757" },
            new[] { "AccentHi",  "9C4522", "E38B6E" },
            new[] { "OnAccent",  "FFFFFF", "1F1E1B" },
            new[] { "Ok",        "2E7D4F", "5CC18D" },
            new[] { "Danger",    "B3261E", "EF8A7E" },
            new[] { "DangerHi",  "99201A", "F4A39A" },
            new[] { "KeyFace",   "FFFFFF", "3A3936" },
            new[] { "KeyLip",    "D6D2C8", "1A1A18" },
        };

        public static float Scale = 1f;       // screen dpi / 96
        public static float TextScale = 1f;   // Windows "Text size" (Accessibility), 1 to 2.25
        public static bool Motion = true;     // false: static states only

        public static void Apply(bool dark)
        {
            Dark = dark;
            foreach (string[] p in Palette)
            {
                int v = Convert.ToInt32(p[dark ? 2 : 1], 16);
                typeof(Theme).GetField(p[0]).SetValue(null, Color.FromArgb((v >> 16) & 255, (v >> 8) & 255, v & 255));
            }
        }

        /// <summary>Reads dpi, app theme, text size and animation settings. <paramref name="theme"/>
        /// ("light"/"dark") and <paramref name="textScale"/> (percent) override Windows, for screenshots.</summary>
        public static void Init(string theme, int textScale)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            bool dark = ReadDword(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) == 0;
            if (theme == "light" || theme == "dark") dark = theme == "dark";
            Apply(dark);
            int percent = textScale > 0 ? textScale : ReadDword(@"Software\Microsoft\Accessibility", "TextScaleFactor", 100);
            TextScale = Math.Max(100, Math.Min(225, percent)) / 100f;
            bool clientAnimation = true;
            try { SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, ref clientAnimation, 0); } catch (Exception) { }
            Motion = SystemInformation.UIEffectsEnabled && clientAnimation;
        }

        static int ReadDword(string key, string name, int fallback)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v is int ? (int)v : fallback;
                }
            }
            catch (Exception) { return fallback; }
        }

        [DllImport("user32.dll")]
        static extern bool SystemParametersInfo(int action, int param, ref bool value, int ini);

        public static int S(int v) { return (int)Math.Round(v * Scale); }
        public static float S(float v) { return v * Scale; }
        /// <summary>A size that holds text: grows with the dpi and the Windows text size.</summary>
        public static int T(int v) { return (int)Math.Round(v * Scale * TextScale); }
        /// <summary>A width: grows with the text size, but half as fast.</summary>
        public static int Wide(int v) { return (int)Math.Round(v * Scale * (1 + (TextScale - 1) / 2)); }

        public static Font F(float size) { return new Font("Segoe UI", size * TextScale); }
        public static Font Semi(float size) { return new Font("Segoe UI Semibold", size * TextScale); }
        public static Font Mono(float size) { return new Font("Consolas", size * TextScale); }

        public static double Luminance(Color c)
        {
            Func<int, double> lin = delegate(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
            return 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B);
        }

        /// <summary>WCAG contrast ratio, 1 to 21.</summary>
        public static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        // foreground, background, minimum: 4.5 for text, 3 for borders, focus ring and the ring graphic
        static readonly object[][] Pairs = {
            new object[] { "Text", "Back", 4.5 }, new object[] { "Text", "Raised", 4.5 }, new object[] { "Text", "Fill", 4.5 },
            new object[] { "Secondary", "Back", 4.5 }, new object[] { "Secondary", "Raised", 4.5 }, new object[] { "Secondary", "Fill", 4.5 },
            new object[] { "Muted", "Back", 4.5 }, new object[] { "Muted", "Raised", 4.5 }, new object[] { "Muted", "Fill", 4.5 },
            new object[] { "Text", "KeyFace", 4.5 },
            new object[] { "OnAccent", "Accent", 4.5 }, new object[] { "OnAccent", "AccentHi", 4.5 },
            new object[] { "OnAccent", "Danger", 4.5 }, new object[] { "OnAccent", "DangerHi", 4.5 }, new object[] { "OnAccent", "Ok", 4.5 },
            new object[] { "Danger", "Back", 4.5 }, new object[] { "Danger", "Raised", 4.5 }, new object[] { "Danger", "Fill", 4.5 }, new object[] { "Ok", "Back", 4.5 },
            new object[] { "Border", "Back", 3.0 }, new object[] { "Border", "Raised", 3.0 }, new object[] { "Border", "Fill", 3.0 },
            new object[] { "Accent", "Back", 3.0 },
        };

        /// <summary>Writes contrast_&lt;theme&gt;_&lt;fg&gt;_&lt;bg&gt; lines for both themes; false if a pair is too low.
        /// The focus ring is drawn in Text (or OnAccent on a filled button), so the Text and OnAccent lines cover it.</summary>
        public static bool CheckContrast(TextWriter log)
        {
            bool was = Dark, ok = true;
            foreach (bool dark in new[] { false, true })
            {
                Apply(dark);
                foreach (object[] p in Pairs)
                {
                    Color fg = (Color)typeof(Theme).GetField((string)p[0]).GetValue(null);
                    Color bg = (Color)typeof(Theme).GetField((string)p[1]).GetValue(null);
                    double r = Contrast(fg, bg);
                    bool pass = r >= (double)p[2];
                    ok &= pass;
                    log.WriteLine("contrast_" + (dark ? "dark_" : "light_") + ((string)p[0]).ToLowerInvariant() + "_" + ((string)p[1]).ToLowerInvariant()
                        + ": " + r.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + (pass ? "" : " FAIL (min " + p[2] + ")"));
                }
            }
            Apply(was);
            return ok;
        }

        /// <summary>A keyboard key: the product's signature (logo, the command to type, the hero).</summary>
        public static void Keycap(Graphics g, string label, RectangleF r, Font font)
        {
            Keycap(g, label, r, font, Border, Text, 0f);
        }

        /// <summary>Keycap with its edge and label colors; <paramref name="press"/> pushes the top face down.</summary>
        public static void Keycap(Graphics g, string label, RectangleF r, Font font, Color edge, Color fore, float press)
        {
            float rad = Math.Min(S(6f), r.Height / 5), lip = Math.Max(S(3f), r.Height / 14);
            FillRound(g, KeyLip, r, rad);
            StrokeRound(g, edge, r, rad, 1f);
            var top = new RectangleF(r.X, r.Y + Math.Min(press, lip), r.Width, r.Height - lip);
            FillRound(g, KeyFace, top, rad);
            StrokeRound(g, edge, top, rad, Math.Max(1f, S(1f)));
            TextRenderer.DrawText(g, label, font, Rectangle.Round(top), fore, Center);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            using (GraphicsPath p = Round(r, radius))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void StrokeRound(Graphics g, Color c, RectangleF r, float radius, float width)
        {
            using (GraphicsPath p = Round(r, radius))
            using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
        }

        /// <summary>Keyboard focus: a 2 px ring, inside the control's bounds.</summary>
        public static void FocusRing(Graphics g, Color c, RectangleF r, float radius)
        {
            float w = Math.Max(2f, S(2f));
            StrokeRound(g, c, RectangleF.Inflate(r, -w / 2, -w / 2), Math.Max(1f, radius - w / 2), w);
        }

        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        public const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        /// <summary>Height of a wrapped text at a given width, as a Label draws it.</summary>
        public static int TextHeight(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text.Length == 0 ? " " : text, font, new Size(width, 0), Wrap | TextFormatFlags.TextBoxControl).Height;
        }

        public static int TextWidth(string text, Font font)
        {
            return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        }

        /// <summary>A label for real text: read by screen readers, drawn by Windows.</summary>
        public static Label Label(Font font, Color color)
        {
            return new Label { Font = font, ForeColor = color, UseMnemonic = false, AutoSize = false };
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Title bar in the app theme (Windows 10 2004 and later; no effect before).</summary>
        public static void TitleBar(Form f)
        {
            try { int on = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); }
            catch (Exception) { }
        }

        /// <summary>Makes a window as tall as its content, scrolling past the screen's height.</summary>
        public static void FitHeight(Form f, int needed)
        {
            int max = Screen.FromPoint(Cursor.Position).WorkingArea.Height - (f.Height - f.ClientSize.Height) - S(16);
            f.AutoScroll = needed > max;
            if (f.AutoScroll) f.AutoScrollMinSize = new Size(0, needed);
            f.ClientSize = new Size(f.ClientSize.Width, Math.Min(needed, max));
        }
    }

    public enum ButtonKind { Accent, Ghost, Danger, Link }

    /// <summary>Flat button with rounded corners, usable from the keyboard and by screen readers.</summary>
    public sealed class FlatButton : Control, IButtonControl
    {
        public ButtonKind Kind = ButtonKind.Ghost;
        /// <summary>Left-aligned text and a chevron, like a drop-down list (opens a dialog).</summary>
        public bool Dropdown;
        bool hover, down;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.Semi(9.5f);
        }

        public DialogResult DialogResult { get; set; }
        public void NotifyDefault(bool value) { }
        public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

        sealed class Accessible : ControlAccessibleObject
        {
            readonly FlatButton b;
            public Accessible(FlatButton b) : base(b) { this.b = b; }
            public override AccessibleRole Role
            {
                get { return b.AccessibleRole != AccessibleRole.Default ? b.AccessibleRole : b.Kind == ButtonKind.Link ? AccessibleRole.Link : AccessibleRole.PushButton; }
            }
            public override string DefaultAction { get { return b.Kind == ButtonKind.Link ? L.T("Ouvrir", "Open") : L.T("Appuyer", "Press"); } }
            public override void DoDefaultAction() { b.PerformClick(); }
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Focus(); Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        /// <summary>Width that shows the whole text, with the button's padding.</summary>
        public int PreferredWidth
        {
            get { return Theme.TextWidth(Text, Font) + (Kind == ButtonKind.Link ? Theme.S(8) : Theme.S(48)) + (Dropdown ? Theme.S(24) : 0); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float radius = Theme.S(8f);
            Color fore = Theme.Text;
            bool focus = Focused && ShowFocusCues;

            if (Kind == ButtonKind.Link)
            {
                // Text with an underline, so it reads as a link without a box
                fore = !Enabled ? Theme.Muted : hover ? Theme.Text : Theme.Secondary;
                const TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                                           | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                var textRect = new Rectangle(Theme.S(4), 0, Width - Theme.S(8), Height);
                TextRenderer.DrawText(g, Text, Font, textRect, fore, left);
                Size size = TextRenderer.MeasureText(g, Text, Font, textRect.Size, left);
                int under = (Height + size.Height) / 2 - Theme.S(3);
                int width = Math.Min(textRect.Width, size.Width - Theme.S(4));
                using (var pen = new Pen(fore, 1f))
                    g.DrawLine(pen, textRect.X + Theme.S(2), under, textRect.X + Theme.S(2) + width, under);
                if (focus) Theme.FocusRing(g, Theme.Text, r, Theme.S(4f));
                return;
            }
            if (!Enabled)
            {
                Theme.FillRound(g, Theme.Fill, r, radius);
                Theme.StrokeRound(g, Theme.Line, r, radius, 1f);
                fore = Theme.Muted;
            }
            else if (Kind == ButtonKind.Accent || Kind == ButtonKind.Danger)
            {
                Color fill = Kind == ButtonKind.Accent ? (hover || down ? Theme.AccentHi : Theme.Accent)
                                                       : (hover || down ? Theme.DangerHi : Theme.Danger);
                Theme.FillRound(g, fill, r, radius);
                fore = Theme.OnAccent;
                if (focus) Theme.FocusRing(g, Theme.OnAccent, RectangleF.Inflate(r, -Theme.S(2f), -Theme.S(2f)), radius - Theme.S(2f));
            }
            else
            {
                Theme.FillRound(g, down ? Theme.Fill : hover ? Theme.Fill : Theme.Raised, r, radius);
                Theme.StrokeRound(g, Theme.Border, r, radius, 1f);
                if (focus) Theme.FocusRing(g, Theme.Text, r, radius);
            }

            if (Dropdown)
            {
                var textRect = new Rectangle(Theme.S(14), 0, Width - Theme.S(44), Height);
                TextRenderer.DrawText(g, Text, Font, textRect, fore, (Theme.Center & ~TextFormatFlags.HorizontalCenter) | TextFormatFlags.Left);
                float cx = Width - Theme.S(20f), cy = Height / 2f, d = Theme.S(4f);
                using (var p = new Pen(fore, Theme.S(1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[] { new PointF(cx - d, cy - d / 2), new PointF(cx, cy + d / 2), new PointF(cx + d, cy - d / 2) });
            }
            else
                TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.S(12), 0, Width - Theme.S(24), Height), fore, Theme.Center);
        }
    }

    /// <summary>Selector with several positions (mission, edition, language). For screen
    /// readers, a group of radio buttons.</summary>
    public sealed class Segmented : Control
    {
        public string[] Items = new string[0];
        int selected;
        int hoverIndex = -1;
        public event EventHandler SelectedChanged;

        public Segmented()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.Semi(9.5f);
        }

        public int Selected
        {
            get { return selected; }
            set
            {
                if (value == selected || value < 0 || value >= Items.Length) return;
                selected = value;
                Invalidate();
                if (IsHandleCreated)
                {
                    AccessibilityNotifyClients(AccessibleEvents.Selection, selected);
                    if (Focused) AccessibilityNotifyClients(AccessibleEvents.Focus, selected);
                }
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        public void SetItems(params string[] items) { Items = items; Invalidate(); }

        /// <summary>Width that shows every item in full.</summary>
        public int PreferredWidth
        {
            get
            {
                int w = 0;
                foreach (string s in Items) w = Math.Max(w, Theme.TextWidth(s, Font));
                return (w + Theme.S(32)) * Math.Max(1, Items.Length);
            }
        }

        int IndexAt(int x) { return Items.Length == 0 ? -1 : Math.Min(Items.Length - 1, Math.Max(0, x * Items.Length / Math.Max(1, Width))); }

        RectangleF Cell(int i)
        {
            float w = (float)Width / Math.Max(1, Items.Length), inset = Theme.S(3f);
            return new RectangleF(i * w + inset, inset, w - 2 * inset, Height - 2 * inset);
        }

        protected override void OnMouseMove(MouseEventArgs e) { int i = IndexAt(e.X); if (i != hoverIndex) { hoverIndex = i; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Selected = IndexAt(e.X); base.OnMouseDown(e); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
            if (Items.Length > 0) AccessibilityNotifyClients(AccessibleEvents.Focus, selected);
        }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) Selected = selected - 1;
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) Selected = selected + 1;
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float radius = Theme.S(8f);
            Theme.FillRound(g, Theme.Fill, r, radius);
            Theme.StrokeRound(g, Enabled ? Theme.Border : Theme.Line, r, radius, 1f);
            if (Focused && ShowFocusCues) Theme.FocusRing(g, Theme.Text, r, radius);
            for (int i = 0; i < Items.Length; i++)
            {
                RectangleF cell = Cell(i);
                Color fore = Enabled ? Theme.Secondary : Theme.Muted;
                if (i == selected)
                {
                    // the selection is a raised step with a border, not a colored fill
                    Theme.FillRound(g, Theme.Raised, cell, radius - Theme.S(3f));
                    Theme.StrokeRound(g, Enabled ? Theme.Border : Theme.Line, cell, radius - Theme.S(3f), 1f);
                    fore = Enabled ? Theme.Text : Theme.Muted;
                }
                else if (i == hoverIndex && Enabled) fore = Theme.Text;
                TextRenderer.DrawText(g, Items[i], Font, Rectangle.Round(cell), fore, Theme.Center);
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Group(this); }

        sealed class Group : ControlAccessibleObject
        {
            readonly Segmented s;
            public Group(Segmented s) : base(s) { this.s = s; }
            public override AccessibleRole Role { get { return AccessibleRole.Grouping; } }
            public override int GetChildCount() { return s.Items.Length; }
            public override AccessibleObject GetChild(int index)
            {
                return index >= 0 && index < s.Items.Length ? new Item(s, this, index) : null;
            }
            public override AccessibleObject GetFocused() { return s.Focused ? GetChild(s.selected) : null; }
            public override AccessibleObject GetSelected() { return GetChild(s.selected); }
        }

        sealed class Item : AccessibleObject
        {
            readonly Segmented s;
            readonly AccessibleObject parent;
            readonly int index;
            public Item(Segmented s, AccessibleObject parent, int index) { this.s = s; this.parent = parent; this.index = index; }
            public override string Name { get { return s.Items[index]; } set { } }
            public override AccessibleRole Role { get { return AccessibleRole.RadioButton; } }
            public override AccessibleObject Parent { get { return parent; } }
            public override Rectangle Bounds { get { return s.RectangleToScreen(Rectangle.Round(s.Cell(index))); } }
            public override string DefaultAction { get { return L.T("Sélectionner", "Select"); } }
            public override void DoDefaultAction() { if (s.Enabled) s.Selected = index; }
            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates st = AccessibleStates.Focusable | AccessibleStates.Selectable;
                    if (index == s.selected) st |= AccessibleStates.Checked | AccessibleStates.Selected;
                    if (index == s.selected && s.Focused) st |= AccessibleStates.Focused;
                    if (!s.Enabled) st |= AccessibleStates.Unavailable;
                    return st;
                }
            }
            public override AccessibleObject Navigate(AccessibleNavigation dir)
            {
                int to = dir == AccessibleNavigation.Next || dir == AccessibleNavigation.Right ? index + 1
                       : dir == AccessibleNavigation.Previous || dir == AccessibleNavigation.Left ? index - 1 : -1;
                return to >= 0 && to < s.Items.Length ? new Item(s, parent, to) : null;
            }
        }
    }
}

