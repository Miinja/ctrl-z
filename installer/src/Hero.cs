// The window's signature: a big Z keycap inside a progress ring. It shows where the job
// stands (no key, ready, download, write, read-back, done, error) and animates only
// while something happens, never when idle, and not at all when Windows animations are off.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CtrlZ
{
    public enum HeroState { Empty, Ready, Download, Write, Verify, Done, Error }

    public sealed class Hero : Control
    {
        HeroState state = HeroState.Empty;
        double progress = -1;          // 0..1, or < 0: unknown (indeterminate)
        double shown;                  // progress as drawn, easing toward progress
        int announced = -1;            // last percent announced to screen readers
        readonly Stopwatch clock = Stopwatch.StartNew();
        long since;                    // ms, when the state was entered
        readonly Timer timer = new Timer { Interval = 16 };

        public Hero()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            timer.Tick += delegate { Invalidate(); if (!Animating) timer.Stop(); };
        }

        public HeroState State { get { return state; } }

        public bool Busy { get { return state == HeroState.Download || state == HeroState.Write || state == HeroState.Verify; } }

        /// <summary>Sets the state and its progress (0..1, or negative when unknown).</summary>
        public void Set(HeroState s, double p)
        {
            if (s != state)
            {
                bool wasBusy = Busy;
                state = s;
                since = clock.ElapsedMilliseconds;
                if (s == HeroState.Download || s == HeroState.Write || s == HeroState.Verify || !Theme.Motion) shown = Math.Max(0, p);
                announced = -1;
                if (IsHandleCreated && wasBusy != Busy) AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            }
            progress = p;
            if (!Theme.Motion) shown = Math.Max(0, p);
            int percent = Busy && p >= 0 ? (int)(Math.Min(1, p) * 100) : -1;
            if (percent != announced && IsHandleCreated)
            {
                announced = percent;
                AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            }
            if (Animating && !timer.Enabled) timer.Start();
            Invalidate();
        }

        long Age { get { return clock.ElapsedMilliseconds - since; } }

        bool Animating
        {
            get
            {
                if (!Theme.Motion || !Visible) return false;
                if (state == HeroState.Write) return true;                                  // the key presses
                if (state == HeroState.Download && progress < 0) return true;               // spinning arc
                if (state == HeroState.Done && Age < 600) return true;
                if (state == HeroState.Error && Age < 350) return true;
                return Busy && Math.Abs(shown - Math.Max(0, progress)) > 0.001;
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) timer.Stop(); else if (Animating) timer.Start();
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

        static double EaseOut(double t) { t = Math.Max(0, Math.Min(1, t)); return 1 - Math.Pow(1 - t, 3); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            long age = Theme.Motion ? Age : 100000;
            if (Busy && Theme.Motion) shown += (Math.Max(0, progress) - shown) * 0.18;

            float size = Math.Min(Width, Height);
            float ringW = Theme.S(6f);
            float radius = size / 2 - ringW;
            var c = new PointF(Width / 2f, Height / 2f);
            var ring = new RectangleF(c.X - radius, c.Y - radius, 2 * radius, 2 * radius);

            // --- ring ---
            if (state == HeroState.Empty)
                using (var p = new Pen(Theme.Border, Theme.S(1.5f)) { DashPattern = new[] { 3f, 4f } }) g.DrawEllipse(p, ring);
            else
            {
                using (var p = new Pen(Theme.Line, ringW)) g.DrawEllipse(p, ring);
                Color color = state == HeroState.Done ? Theme.Ok : state == HeroState.Error ? Theme.Danger : Theme.Accent;
                double sweep = 0, start = -90;
                switch (state)
                {
                    case HeroState.Download:
                        if (progress < 0) { sweep = 80; start = Theme.Motion ? age * 0.3 % 360 : -90; }
                        else sweep = 360 * shown;
                        break;
                    case HeroState.Write: sweep = 360 * shown; break;
                    case HeroState.Verify: sweep = 360; break;
                    case HeroState.Done: sweep = 360 * EaseOut(age / 500.0); break;
                    case HeroState.Error: sweep = 360; break;
                }
                if (sweep > 0.5)
                    using (var p = new Pen(color, ringW) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        if (sweep >= 359.5) g.DrawEllipse(p, ring);
                        else g.DrawArc(p, ring, (float)start, (float)sweep);
                    }
                if (state == HeroState.Verify)
                {
                    // the read-back sweeps a thinner ring inside the full one
                    float inset = ringW + Theme.S(5f);
                    RectangleF inner = RectangleF.Inflate(ring, -inset, -inset);
                    using (var p = new Pen(Theme.Line, Theme.S(2f))) g.DrawEllipse(p, inner);
                    if (shown > 0.003)
                        using (var p = new Pen(Theme.Accent, Theme.S(2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                            g.DrawArc(p, inner, -90, (float)(360 * Math.Min(1, shown)));
                }
            }

            // --- keycap ---
            float key = radius * 1.12f;
            float scale = 1, dx = 0, press = 0;
            if (state == HeroState.Write && Theme.Motion)
                press = Theme.S(2.5f) * (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * age / 1800.0));
            if (state == HeroState.Done && age < 400)
                scale = age < 160 ? 0.94f + 0.10f * (float)EaseOut(age / 160.0) : 1.04f - 0.04f * (float)EaseOut((age - 160) / 240.0);
            if (state == HeroState.Error && age < 300)
                dx = Theme.S(5f) * (float)(Math.Sin(2 * Math.PI * 3 * age / 300.0) * (1 - age / 300.0));
            float k = key * scale;
            var cap = new RectangleF(c.X - k / 2 + dx, c.Y - k / 2, k, k);
            bool dim = state == HeroState.Empty;
            Color edge = dim ? Theme.Line : state == HeroState.Ready || Busy ? Theme.Accent : Theme.Border;
            using (var font = new Font("Segoe UI Semibold", k * 0.42f, GraphicsUnit.Pixel))
                Theme.Keycap(g, "Z", cap, font, edge, dim ? Theme.Muted : Theme.Text, press);

            // --- badge: a check when done, ! on error, so the state is not told by color alone ---
            if (state == HeroState.Done || state == HeroState.Error)
            {
                float b = k * 0.38f;
                var badge = new RectangleF(cap.Right - b * 0.7f, cap.Bottom - b * 0.75f, b, b);
                using (var br = new SolidBrush(state == HeroState.Done ? Theme.Ok : Theme.Danger)) g.FillEllipse(br, badge);
                using (var p = new Pen(Theme.Back, Theme.S(2f))) g.DrawEllipse(p, badge);
                float u = b / 10;
                using (var p = new Pen(Theme.OnAccent, Math.Max(Theme.S(2f), u * 1.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    if (state == HeroState.Done)
                        g.DrawLines(p, new[] { new PointF(badge.X + 2.8f * u, badge.Y + 5.2f * u), new PointF(badge.X + 4.4f * u, badge.Y + 6.8f * u), new PointF(badge.X + 7.3f * u, badge.Y + 3.6f * u) });
                    else
                    {
                        g.DrawLine(p, badge.X + 5 * u, badge.Y + 2.8f * u, badge.X + 5 * u, badge.Y + 5.6f * u);
                        g.DrawLine(p, badge.X + 5 * u, badge.Y + 7.4f * u, badge.X + 5 * u, badge.Y + 7.45f * u);
                    }
                }
            }
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

        /// <summary>A progress bar while busy (its value is the percent), a picture otherwise.</summary>
        sealed class Accessible : ControlAccessibleObject
        {
            readonly Hero h;
            public Accessible(Hero h) : base(h) { this.h = h; }
            public override AccessibleRole Role { get { return h.Busy ? AccessibleRole.ProgressBar : AccessibleRole.Graphic; } }
            public override string Value
            {
                get { return h.Busy ? (h.progress >= 0 ? (int)(Math.Min(1, h.progress) * 100) + " %" : L.T("en cours", "in progress")) : ""; }
                set { }
            }
            public override AccessibleStates State
            {
                get { return h.Busy ? AccessibleStates.ReadOnly | AccessibleStates.Busy : AccessibleStates.ReadOnly; }
            }
        }
    }
}
