// The installer's window. On the left, the USB key being made, drawn with its label:
// it shows the edition and the chosen key, then fills up while it is written. On the
// right, the three steps (edition, USB key, write), then the progress and the final
// screen. The look is in Ui.cs.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CtrlZ
{
    public sealed class MainForm : Form
    {
        /// <summary>Above this size, the disk is flagged as suspicious for a USB key.</summary>
        public const long BigDisk = 130L * 1000 * 1000 * 1000;

        enum View { Setup, Busy, Done }

        // Layout, in pixels at 96 dpi
        const int W = 880, H = 540;
        const int Side = 320;                    // width of the left panel
        const int X = Side + 32, EndX = W - 32;  // right column
        const int CtlX = EndX - 200, CtlW = 200;
        static readonly int[] RowY = { 128, 228, 328 };

        readonly Segmented segLang = new Segmented();
        readonly Segmented segEdition = new Segmented();
        readonly FlatButton btnDisk = new FlatButton();
        readonly FlatButton btnWrite = new FlatButton { Kind = ButtonKind.Accent };
        readonly FlatButton btnUpdate = new FlatButton();
        readonly FlatButton lnkSettings = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton lnkLocal = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton lnkHelp = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton lnkBench = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton btnAgain = new FlatButton();
        readonly FlatButton btnClose = new FlatButton { Kind = ButtonKind.Accent };

        View view = View.Setup;
        UsbDisk disk;
        KeySettings settings = new KeySettings();
        string localImage;
        string status = "";
        bool statusIsError;
        int phase;                               // 0 download, 1 write, 2 read-back
        string progressStep = "";
        long progressDone, progressTotal;

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.F(9.5f);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            ClientSize = new Size(Theme.S(W), Theme.S(H));
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

            segLang.Font = Theme.Semi(8.5f);
            segLang.SetItems("FR", "EN");
            segLang.Selected = L.Lang == "fr" ? 0 : 1;
            segLang.SetBounds(Theme.S(32), Theme.S(H - 32 - 32), Theme.S(88), Theme.S(32));
            lnkHelp.Font = Theme.F(9f);
            lnkHelp.SetBounds(Theme.S(136), Theme.S(H - 32 - 32), Theme.S(Side - 136 - 24), Theme.S(32));
            lnkHelp.BackColor = segLang.BackColor = Theme.Deep;

            int h = Theme.S(36);
            segEdition.SetBounds(Theme.S(CtlX), Theme.S(RowY[0]), Theme.S(CtlW), h);
            lnkSettings.Font = Theme.F(9f);
            lnkSettings.SetBounds(Theme.S(CtlX), Theme.S(RowY[0] + 44), Theme.S(CtlW), Theme.S(24));
            btnDisk.SetBounds(Theme.S(CtlX), Theme.S(RowY[1]), Theme.S(CtlW), h);
            lnkLocal.Font = Theme.F(9f);
            lnkLocal.SetBounds(Theme.S(CtlX), Theme.S(RowY[2] + 6), Theme.S(CtlW), Theme.S(24));
            lnkBench.Font = Theme.F(9f);
            lnkBench.SetBounds(Theme.S(CtlX), Theme.S(RowY[2] + 38), Theme.S(CtlW), Theme.S(24));

            btnWrite.Font = Theme.Semi(10f);
            btnWrite.SetBounds(Theme.S(EndX - 200), Theme.S(H - 32 - 44), Theme.S(200), Theme.S(44));
            btnUpdate.SetBounds(Theme.S(EndX - 200 - 12 - 200), Theme.S(H - 32 - 44), Theme.S(200), Theme.S(44));
            btnClose.Font = Theme.Semi(10f);
            btnClose.SetBounds(Theme.S(EndX - 160), Theme.S(H - 32 - 44), Theme.S(160), Theme.S(44));
            btnAgain.SetBounds(Theme.S(EndX - 160 - 12 - 200), Theme.S(H - 32 - 44), Theme.S(200), Theme.S(44));
            Controls.AddRange(new Control[] { segEdition, lnkSettings, btnDisk, lnkLocal, lnkBench, btnUpdate, btnWrite, btnAgain, btnClose, segLang, lnkHelp });

            segLang.SelectedChanged += delegate { L.Lang = segLang.Selected == 0 ? "fr" : "en"; ApplyTexts(); };
            segEdition.SelectedChanged += delegate { ClearStatus(); ApplyTexts(); };
            lnkHelp.Click += delegate { try { System.Diagnostics.Process.Start(HelpUrl); } catch (Exception) { } };
            btnDisk.Click += delegate { ChooseDisk(); };
            lnkSettings.Click += delegate { EditSettings(); };
            lnkLocal.Click += delegate { ChooseLocal(); };
            lnkBench.Click += async delegate { await InstallBench(); };
            btnWrite.Click += async delegate { await WriteKey(false); };
            btnUpdate.Click += async delegate { await WriteKey(true); };
            btnAgain.Click += delegate { disk = null; ClearStatus(); SetView(View.Setup); };
            btnClose.Click += delegate { Close(); };
            Load += delegate { ApplyTexts(); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(this); }

        static string HelpUrl
        {
            get { return "https://github.com/" + Releases.Repo + "/blob/main/" + L.T("README.fr.md#cr%C3%A9er-une-cl%C3%A9", "README.md#creating-a-key"); }
        }

        string Edition { get { return segEdition.Selected == 1 ? "business" : "personal"; } }

        static string EditionName(string edition)
        {
            return edition == "business" ? L.T("entreprise", "business") : L.T("particulier", "personal");
        }

        void ClearStatus() { status = ""; statusIsError = false; }

        void SetView(View v) { view = v; ApplyTexts(); }

        /// <summary>Sets the texts in the current language and shows the controls of the view.</summary>
        void ApplyTexts()
        {
            Text = "Ctrl-Z";
            segEdition.SetItems(L.T("Particulier", "Personal"), L.T("Entreprise", "Business"));
            btnDisk.Text = disk != null ? L.T("Changer de clé", "Change key") : L.T("Choisir la clé", "Select the key");
            btnWrite.Text = L.T("Écrire la clé", "Write the key");
            btnWrite.Enabled = disk != null;
            btnUpdate.Text = L.T("Mettre à jour la clé", "Update the key");
            btnUpdate.Enabled = disk != null;
            lnkSettings.Text = settings.Complete
                ? L.T("Réglages : ", "Settings: ") + settings.KeyId
                : L.T("Remplir les réglages", "Fill in the settings");
            lnkLocal.Text = localImage != null ? L.T("Revenir à la release", "Back to the release") : L.T("Utiliser un fichier local", "Use a local file");
            lnkHelp.Text = L.T("Aide en ligne", "Online help");
            lnkBench.Text = L.T("Installer /ctrlz sur ce PC", "Install /ctrlz on this PC");
            btnAgain.Text = L.T("Créer une autre clé", "Create another key");
            btnClose.Text = L.T("Fermer", "Close");

            bool setup = view == View.Setup;
            segEdition.Visible = btnDisk.Visible = btnWrite.Visible = btnUpdate.Visible = lnkLocal.Visible = lnkBench.Visible = setup;
            lnkSettings.Visible = setup && Edition == "business";
            btnAgain.Visible = btnClose.Visible = view == View.Done;
            segLang.Enabled = view != View.Busy;
            Invalidate();
        }

        // --- Drawing ---------------------------------------------------------------

        static RectangleF R(float x, float y, float w, float h)
        {
            return new RectangleF(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h));
        }

        static void Draw(Graphics g, string text, Font font, Color color, int x, int y, int w, int h, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h)), color,
                flags | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        const TextFormatFlags Line1 = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        const TextFormatFlags Para = TextFormatFlags.Left | TextFormatFlags.WordBreak;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            PaintSide(g);
            if (view == View.Setup) PaintSetup(g);
            else if (view == View.Busy) PaintBusy(g);
            else PaintDone(g);
        }

        void PaintSide(Graphics g)
        {
            using (var b = new SolidBrush(Theme.Deep)) g.FillRectangle(b, 0, 0, Theme.S(Side), Theme.S(H));
            using (var p = new Pen(Theme.Line, 1f)) g.DrawLine(p, Theme.S(Side), 0, Theme.S(Side), Theme.S(H));

            // Logo: the two keys of the shortcut
            using (Font f = Theme.Semi(9f))
            {
                Theme.Keycap(g, "Ctrl", R(32, 32, 48, 32), f);
                Theme.Keycap(g, "Z", R(88, 32, 32, 32), f);
            }
            using (Font mono = Theme.Mono(9f))
                Draw(g, BuildInfo.Version, mono, Theme.Muted, 132, 32, 140, 28, Line1);
            using (Font small = Theme.F(8.5f))
                Draw(g, "powered by Claude Code", small, Theme.Muted, 32, 72, 260, 20, Line1);

            PaintKey(g);
        }

        /// <summary>The USB key, seen from above, with its paper label and activity light.</summary>
        void PaintKey(Graphics g)
        {
            float cx = Side / 2f;
            // metal connector, with the two contact windows
            var plug = R(cx - 32, 128, 64, 56);
            using (var br = new LinearGradientBrush(plug, Color.FromArgb(196, 196, 200), Color.FromArgb(150, 150, 156), LinearGradientMode.Horizontal))
            using (GraphicsPath path = Theme.Round(plug, Theme.S(3f))) g.FillPath(br, path);
            Theme.FillRound(g, Color.FromArgb(58, 58, 62), R(cx - 20, 144, 12, 12), Theme.S(2f));
            Theme.FillRound(g, Color.FromArgb(58, 58, 62), R(cx + 8, 144, 12, 12), Theme.S(2f));

            // body
            var body = R(cx - 64, 176, 128, 216);
            using (var br = new LinearGradientBrush(body, Color.FromArgb(38, 38, 41), Color.FromArgb(27, 27, 29), LinearGradientMode.Vertical))
            using (GraphicsPath path = Theme.Round(body, Theme.S(16f))) g.FillPath(br, path);
            Theme.StrokeRound(g, Theme.LineHi, body, Theme.S(16f), 1f);
            using (var hole = new SolidBrush(Theme.Deep)) g.FillEllipse(hole, R(cx - 7, 366, 14, 14));
            using (var p = new Pen(Theme.LineHi, 1f)) g.DrawEllipse(p, R(cx - 7, 366, 14, 14));

            // activity light: off, amber while writing, green when ready
            Color led = view == View.Busy ? Theme.Accent : view == View.Done ? Theme.Ok : Color.FromArgb(52, 52, 56);
            using (var b = new SolidBrush(led)) g.FillEllipse(b, R(cx + 40, 192, 8, 8));

            // paper label
            var label = R(cx - 48, 208, 96, 136);
            Theme.FillRound(g, Color.FromArgb(232, 228, 218), label, Theme.S(4f));
            Color ink = Color.FromArgb(31, 27, 22), inkSoft = Color.FromArgb(94, 85, 74);
            using (Font t = Theme.Semi(10f)) Draw(g, "Ctrl-Z", t, ink, (int)cx - 40, 216, 80, 24, Line1);
            using (var p = new Pen(Color.FromArgb(200, 194, 182), 1f)) g.DrawLine(p, Theme.S(cx - 40), Theme.S(244f), Theme.S(cx + 40), Theme.S(244f));
            string edition = Edition == "business" ? L.T("Entreprise", "Business") : L.T("Particulier", "Personal");
            string size = disk != null ? UsbDisk.FormatSize(disk.Size) : "—";
            string model = disk != null ? disk.Model : L.T("aucune clé", "no key");
            if (view == View.Done) size = L.T("Prête", "Ready");
            using (Font f = Theme.F(8.5f)) Draw(g, edition, f, inkSoft, (int)cx - 40, 252, 80, 20, Line1);
            using (Font f = Theme.Semi(9f)) Draw(g, size, f, ink, (int)cx - 40, 272, 80, 20, Line1);
            using (Font f = Theme.F(7.5f))
                Draw(g, model, f, inkSoft, (int)cx - 40, 292, 80, 32, TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

            // fill line along the bottom of the label
            var track = R(cx - 40, 328, 80, 4);
            Theme.FillRound(g, Color.FromArgb(212, 206, 194), track, Theme.S(2f));
            double ratio = view == View.Done ? 1 : view == View.Busy ? Overall() : 0;
            if (ratio > 0)
                Theme.FillRound(g, view == View.Done ? Color.FromArgb(47, 143, 95) : Color.FromArgb(192, 122, 18),
                    new RectangleF(track.X, track.Y, Math.Max(track.Height, (float)(track.Width * ratio)), track.Height), Theme.S(2f));
        }

        /// <summary>Progress over the whole job, for the key's label: download, write, read-back.</summary>
        double Overall()
        {
            double part = progressTotal > 0 ? Math.Min(1.0, (double)progressDone / progressTotal) : 0;
            bool download = localImage == null;
            if (phase == 0) return download ? part * 0.3 : 0;
            double start = download ? 0.3 : 0, span = (1 - start) / 2;
            return start + span * (phase - 1) + span * part;
        }

        /// <summary>Step number as a small keycap, with the step title and its explanation.</summary>
        void PaintRow(Graphics g, int index, string title, string text, Color textColor)
        {
            int y = RowY[index];
            using (Font f = Theme.Semi(8.5f)) Theme.Keycap(g, (index + 1).ToString(), R(X, y + 2, 24, 26), f);
            using (Font f = Theme.Semi(10f)) Draw(g, title, f, Theme.Text, X + 40, y, CtlX - X - 56, 28, Line1);
            using (Font f = Theme.F(9f)) Draw(g, text, f, textColor, X + 40, y + 32, CtlX - X - 56, 48, Para | TextFormatFlags.EndEllipsis);
        }

        void PaintHeading(Graphics g, string title, string text)
        {
            using (Font f = Theme.F(15f)) Draw(g, title, f, Theme.Text, X, 32, EndX - X, 32, Line1);
            using (Font f = Theme.F(9.5f)) Draw(g, text, f, Theme.Secondary, X, 68, EndX - X, 40, Para);
        }

        void Hairline(Graphics g, int y)
        {
            using (var p = new Pen(Theme.Line, 1f)) g.DrawLine(p, Theme.S(X), Theme.S(y), Theme.S(EndX), Theme.S(y));
        }

        void PaintSetup(Graphics g)
        {
            PaintHeading(g, L.T("Créer une clé Ctrl-Z", "Create a Ctrl-Z key"),
                L.T("La clé démarre un PC en panne et guide la récupération de ses fichiers avec Claude Code.",
                    "The key boots a failed PC and guides the recovery of its files with Claude Code."));
            Hairline(g, RowY[0] - 16);
            Hairline(g, RowY[1] - 16);
            Hairline(g, RowY[2] - 16);
            Hairline(g, RowY[2] + 84);

            PaintRow(g, 0, L.T("Édition", "Edition"), Edition == "business"
                ? L.T("Pour un technicien. Chaque commande est journalisée et envoyée au serveur de l'entreprise.",
                      "For a technician. Every command is logged and sent to the company's server.")
                : L.T("Pour récupérer ses propres fichiers. Claude explique chaque étape, rien n'est envoyé à un serveur.",
                      "To recover your own files. Claude explains every step, nothing is sent to a server."), Theme.Secondary);

            bool big = disk != null && disk.Size > BigDisk;
            PaintRow(g, 1, disk != null ? disk.Model : L.T("Clé USB", "USB key"), disk != null
                ? UsbDisk.FormatSize(disk.Size) + "  ·  " + L.T("disque ", "disk ") + disk.Number + "\n"
                  + (big ? L.T("Très grand pour une clé : vérifiez que ce n'est pas un disque de sauvegarde.", "Very large for a key: check it is not a backup drive.")
                         : L.T("Écrire l'efface ; mettre à jour garde ses données.", "Writing erases it; updating keeps its data."))
                : L.T("Branchez la clé à utiliser. Elle sera entièrement effacée.", "Plug in the key to use. It will be completely erased."),
                big ? Theme.Danger : Theme.Secondary);

            string source = localImage != null
                ? L.T("Image locale : ", "Local image: ") + Path.GetFileName(localImage)
                : L.T("Source : github.com/", "Source: github.com/") + Releases.Repo;
            PaintRow(g, 2, L.T("Écriture", "Write"),
                L.T("Téléchargement, écriture puis relecture de contrôle.", "Download, write, then a read-back check.")
                + "\n" + source, Theme.Secondary);

            if (status.Length > 0)
                using (Font f = Theme.F(9f))
                    Draw(g, status, f, statusIsError ? Theme.Danger : Theme.Secondary, X, RowY[2] + 92, EndX - X, 32,
                        Para | TextFormatFlags.EndEllipsis);
        }

        void PaintBusy(Graphics g)
        {
            PaintHeading(g, L.T("Écriture de la clé", "Writing the key"),
                L.T("Ne retirez pas la clé et ne fermez pas cette fenêtre.", "Do not remove the key or close this window."));
            Hairline(g, RowY[0] - 16);

            string[] phases = {
                localImage != null ? L.T("Préparation de l'image locale", "Preparing the local image") : L.T("Téléchargement de l'image", "Image download"),
                L.T("Écriture", "Write"),
                L.T("Relecture de contrôle", "Read-back check") };
            for (int i = 0; i < 3; i++)
            {
                int y = RowY[0] + i * 44;
                float cy = y + 14;
                if (i < phase)
                {   // done: a small check
                    using (var p = new Pen(Theme.Ok, Theme.S(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(p, new[] { new PointF(Theme.S(X + 2f), Theme.S(cy)), new PointF(Theme.S(X + 6f), Theme.S(cy + 4)), new PointF(Theme.S(X + 13f), Theme.S(cy - 4)) });
                }
                else if (i == phase)
                    using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, R(X + 3, cy - 4, 8, 8));
                else
                    using (var p = new Pen(Theme.LineHi, Theme.S(1.5f))) g.DrawEllipse(p, R(X + 3, cy - 4, 8, 8));

                using (Font f = Theme.F(10f)) Draw(g, phases[i], f, i == phase ? Theme.Text : i < phase ? Theme.Secondary : Theme.Muted, X + 28, y, 260, 28, Line1);
                if (i == phase && progressTotal > 0)
                    using (Font mono = Theme.Mono(9.5f))
                        Draw(g, UsbDisk.FormatSize(progressDone) + " / " + UsbDisk.FormatSize(progressTotal), mono, Theme.Secondary,
                            EndX - 200, y, 200, 28, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            Hairline(g, RowY[0] + 3 * 44 + 4);

            double ratio = progressTotal > 0 ? Math.Min(1.0, (double)progressDone / progressTotal) : 0;
            int barY = RowY[0] + 3 * 44 + 32;
            using (Font f = Theme.F(9f)) Draw(g, progressStep, f, Theme.Secondary, X, barY, EndX - X - 80, 24, Line1);
            using (Font f = Theme.F(15f))
                Draw(g, progressTotal > 0 ? ((int)(ratio * 100)) + " %" : "", f, Theme.Text, EndX - 80, barY - 4, 80, 32,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            var track = R(X, barY + 36, EndX - X, 6);
            Theme.FillRound(g, Theme.SurfaceHi, track, Theme.S(3f));
            if (ratio > 0)
                Theme.FillRound(g, Theme.Accent, new RectangleF(track.X, track.Y, Math.Max(track.Height, (float)(track.Width * ratio)), track.Height), Theme.S(3f));
        }

        void PaintDone(Graphics g)
        {
            PaintHeading(g, L.T("La clé est prête", "The key is ready"),
                L.T("Démarrez un PC sur cette clé : l'assistant se lance tout seul. Pour le relancer plus tard, tapez",
                    "Boot a PC from this key: the assistant starts by itself. To start it again later, type"));
            int y = 124;
            int x = X;
            using (Font f = Theme.Mono(11f))
                foreach (char c in "ctrlz")
                {
                    Theme.Keycap(g, c.ToString(), R(x, y, 32, 36), f);
                    x += 36;
                }
            using (Font f = Theme.F(8.5f)) Theme.Keycap(g, L.T("Entrée", "Enter"), R(x + 8, y, 64, 36), f);

            using (Font f = Theme.F(9.5f))
                Draw(g, L.T("Au premier démarrage, la clé crée son espace de persistance : ce qui est fait pendant une session y est conservé.",
                            "On first boot, the key creates its persistence space: what is done during a session is kept there."),
                    f, Theme.Secondary, X, 184, EndX - X, 44, Para);
        }

        // --- Actions ---------------------------------------------------------------

        void ChooseDisk()
        {
            using (var dlg = new DiskDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                disk = dlg.Selected;
            }
            ClearStatus();
            ApplyTexts();
        }

        bool EditSettings()
        {
            using (var dlg = new SettingsDialog(settings))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                settings = dlg.Result;
            }
            ApplyTexts();
            return true;
        }

        void ChooseLocal()
        {
            if (localImage != null) { localImage = null; ApplyTexts(); return; }
            using (var dlg = new OpenFileDialog { Filter = "Ctrl-Z (*.iso)|*.iso", Title = L.T("Choisir une image", "Choose an image") })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                localImage = dlg.FileName;
                string name = Path.GetFileName(localImage).ToLowerInvariant();
                if (name.Contains("business") || name.Contains("entreprise")) segEdition.Selected = 1;
                else if (name.Contains("personal") || name.Contains("particulier")) segEdition.Selected = 0;
                ApplyTexts();
            }
        }

        void Progress(int newPhase, string step, long done, long total)
        {
            if (IsDisposed) return;
            BeginInvoke((Action)delegate
            {
                phase = newPhase; progressStep = step; progressDone = done; progressTotal = total;
                Invalidate();
            });
        }

        /// <summary>
        /// Text of the future /etc/ctrl-z/config.env: the language for both
        /// editions, plus the business edition's settings.
        /// </summary>
        string BuildEnv(string edition)
        {
            string env = "# Ctrl-Z installer " + BuildInfo.Version + ", " + DateTime.Now.ToString("yyyy-MM-dd") + "\n"
                       + Imaging.EnvLine("RECOVERY_LANG", L.Lang);
            if (edition != "business") return env;
            return env
                + Imaging.EnvLine("RECOVERY_COMPANY", settings.Company)
                + Imaging.EnvLine("RECOVERY_KEY_ID", settings.KeyId)
                + Imaging.EnvLine("RECOVERY_GIT_URL", settings.GitUrl)
                + Imaging.EnvLine("RECOVERY_LOG_URL", settings.LogUrl)
                + Imaging.EnvLine("RECOVERY_LOG_TOKEN", settings.Token)
                + Imaging.EnvLine("RECOVERY_JOBS_DIR", "/mnt/jobs");
        }

        string EraseWarning(UsbDisk target, string edition)
        {
            string warning = L.T("Tout le contenu de ce disque sera définitivement effacé :", "Everything on this disk will be permanently erased:")
                           + "\n\n" + target + "\n\n";
            if (target.Size > BigDisk)
                warning += L.T("Ce disque est très grand pour une clé USB. Vérifiez qu'il ne s'agit pas d'un disque dur externe contenant vos sauvegardes.",
                               "This disk is very large for a USB key. Check that it is not an external hard drive holding your backups.") + "\n\n";
            return warning + L.T("Écrire l'édition « " + EditionName(edition) + " » dessus ?", "Write the " + EditionName(edition) + " edition to it?");
        }

        /// <summary>Writes a new key, or with <paramref name="update"/> replaces only the system of a
        /// key already used: its persistence and CTRL-Z partition are left untouched.</summary>
        async Task WriteKey(bool update)
        {
            UsbDisk target = disk;
            if (target == null) { ChooseDisk(); return; }
            string edition = Edition;
            byte[] blob = null, keyStart = null;
            if (update)
            {
                try { keyStart = Disks.ReadStart(target, 65536); }
                catch (IOException e) { MessageDialog.Show(this, L.T("Mise à jour impossible", "Update not possible"), e.Message); return; }
                if (Imaging.KeyDataStart(keyStart) < 0)
                {
                    MessageDialog.Show(this, L.T("Mise à jour impossible", "Update not possible"),
                        L.T("Cette clé n'a pas d'espace de persistance : ce n'est pas une clé Ctrl-Z, ou elle n'a jamais démarré. Utilisez « Écrire la clé ».",
                            "This key has no persistence space: it is not a Ctrl-Z key, or it has never been booted. Use \"Write the key\"."));
                    return;
                }
                edition = Imaging.KeyEdition(keyStart) ?? edition;   // keep the key's own edition
                if (!MessageDialog.Ask(this, L.T("Mettre à jour cette clé ?", "Update this key?"),
                        L.T("Le système de la clé sera remplacé par la dernière version de l'édition « " + EditionName(edition) + " ».\n\n"
                          + "La connexion au compte Claude, les réglages, les journaux et la partition CTRL-Z sont conservés.",
                            "The key's system will be replaced by the latest version of the " + EditionName(edition) + " edition.\n\n"
                          + "The Claude account sign-in, the settings, the logs and the CTRL-Z partition are kept."),
                        L.T("Mettre à jour", "Update"), L.T("Annuler", "Cancel"), false))
                    return;
            }
            else
            {
                if (edition == "business" && !settings.Complete && !EditSettings()) return;
                blob = Imaging.BuildBlob(BuildEnv(edition));
                if (!MessageDialog.Ask(this, L.T("Effacer cette clé ?", "Erase this key?"), EraseWarning(target, edition),
                        L.T("Effacer et écrire", "Erase and write"), L.T("Annuler", "Cancel"), true))
                    return;
            }

            phase = 0; progressStep = L.T("Préparation", "Preparing"); progressDone = progressTotal = 0;
            ClearStatus();
            SetView(View.Busy);
            try
            {
                string local = localImage;
                await Task.Run(delegate
                {
                    string image = local;
                    if (image == null)
                    {
                        Progress(0, L.T("Recherche de la dernière release", "Looking for the latest release"), 0, 0);
                        image = Releases.Download(Releases.Latest(edition), edition, delegate(string s, long d, long t) { Progress(0, s, d, t); });
                    }
                    long length = new FileInfo(image).Length;
                    if (update && !Imaging.FitsBefore(length, Imaging.KeyDataStart(keyStart)))
                        throw new IOException(L.T("Cette version ne tient pas avant l'espace de persistance de la clé, créée avec une version plus ancienne de l'installeur. Rien n'a été écrit. Pour passer à cette version, utilisez « Écrire la clé » : la connexion Claude et les réglages seront à refaire, mais les prochaines mises à jour garderont tout.",
                                                  "This version does not fit before the key's persistence space: the key was made with an older installer. Nothing was written. To move to this version, use \"Write the key\": the Claude sign-in and settings will have to be redone, but later updates will keep everything."));
                    if (!update && target.Size < Imaging.BlobOffset(length) + Imaging.BlobArea + 2048L * 1024 * 1024)
                    {
                        string need = UsbDisk.FormatSize(length + 2200L * 1024 * 1024);
                        throw new IOException(L.T("Cette clé est trop petite : il faut au moins " + need + " (image + espace de persistance).",
                                                  "This key is too small: at least " + need + " is needed (image + persistence space)."));
                    }

                    using (RawDisk raw = Disks.OpenForWrite(target, update))
                    {
                        string sha = Imaging.Write(image, raw.Stream, blob, delegate(long d, long t) { Progress(1, L.T("Écriture de la clé", "Writing the key"), d, t); });
                        raw.Stream.Flush(true);
                        if (!Imaging.Verify(raw.Stream, length, sha, blob, delegate(long d, long t) { Progress(2, L.T("Relecture de contrôle", "Verifying"), d, t); }))
                            throw new IOException(L.T("La relecture de la clé ne correspond pas à l'image. La clé est peut-être défectueuse : essayez-en une autre.",
                                                      "The key does not read back as the image. The key may be faulty: try another one."));
                        if (update && !Imaging.RestoreKeyPartitions(raw.Stream, keyStart))
                            throw new IOException(L.T("Le système est à jour, mais la table de partitions n'a pas pu être complétée : la persistance est intacte mais invisible. Ne réécrivez pas la clé ; demandez de l'aide.",
                                                      "The system is updated, but the partition table could not be completed: the persistence is intact but hidden. Do not rewrite the key; ask for help."));
                    }
                });
                SetView(View.Done);
            }
            catch (Exception e)
            {
                status = L.T("Échec : ", "Failed: ") + e.Message;
                statusIsError = true;
                SetView(View.Setup);
                MessageDialog.Show(this, L.T("La clé n'a pas été créée", "The key was not created"), e.Message);
            }
        }

        static string BenchDoneText
        {
            get
            {
                return L.T("C'est installé. Ouvrez le dossier Ctrl-Z (" + Bench.WorkDir + ") dans l'onglet Code de l'appli Claude, acceptez la confiance du dossier la première fois, puis tapez /ctrlz.",
                           "Installed. Open the Ctrl-Z folder (" + Bench.WorkDir + ") in the Code tab of the Claude app, accept the folder trust prompt the first time, then type /ctrlz.");
            }
        }

        /// <summary>Installs the /ctrlz skill and the Ctrl-Z working folder for the current user.</summary>
        async Task InstallBench()
        {
            string other = Bench.OtherDesktopUser();
            if (other != null && !MessageDialog.Ask(this, L.T("Installer pour un autre compte ?", "Install for another account?"),
                    L.T("Ce programme tourne sous " + Environment.UserName + ", pas sous " + other + " (le compte de la session). /ctrlz sera installé dans " + Bench.WorkDir + " et " + other + " ne le verra pas.",
                        "This program runs as " + Environment.UserName + ", not as " + other + " (the session's account). /ctrlz will be installed in " + Bench.WorkDir + " and " + other + " will not see it."),
                    L.T("Installer quand même", "Install anyway"), L.T("Annuler", "Cancel"), false))
                return;
            lnkBench.Enabled = false;
            try
            {
                string lang = L.Lang;
                await Task.Run(delegate { Bench.Install(Bench.SkillsDir, Bench.WorkDir, lang, Bench.FetchFromGitHub); });
                MessageDialog.Show(this, L.T("/ctrlz est installé", "/ctrlz is installed"), BenchDoneText);
            }
            catch (Exception e)
            {
                MessageDialog.Show(this, L.T("/ctrlz n'a pas été installé", "/ctrlz was not installed"), e.Message);
            }
            finally { lnkBench.Enabled = true; }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (view == View.Busy)
            {
                e.Cancel = true;
                MessageDialog.Show(this, L.T("Écriture en cours", "Write in progress"),
                    L.T("Attendez la fin pour ne pas laisser la clé dans un état incomplet.",
                        "Wait for it to finish so the key is not left incomplete."));
            }
            base.OnFormClosing(e);
        }

        // --- Screenshots (--screenshot) ----------------------------------------------

        public static UsbDisk DemoDisk(long size)
        {
            return new UsbDisk { Number = 2, Model = "SanDisk Ultra USB 3.0", Size = size };
        }

        /// <summary>Puts the window in a given state, or returns the dialog to capture.</summary>
        public Form Demo(string state)
        {
            if (state == "disk" || state == "confirm") disk = DemoDisk(62L * 1000 * 1000 * 1000);
            if (state == "business" || state == "settings")
            {
                disk = DemoDisk(62L * 1000 * 1000 * 1000);
                segEdition.Selected = 1;
                settings = new KeySettings { Company = "Atelier Exemple", KeyId = "cle01", LogUrl = "https://logs.exemple.lan", Token = "0123456789abcdef" };
            }
            if (state == "busy")
            {
                disk = DemoDisk(62L * 1000 * 1000 * 1000);
                phase = 1;
                progressStep = L.T("Écriture de la clé", "Writing the key");
                progressDone = 612L * 1000 * 1000; progressTotal = 1471L * 1000 * 1000;
                view = View.Busy;
            }
            if (state == "done") { disk = DemoDisk(62L * 1000 * 1000 * 1000); view = View.Done; }
            if (state == "error")
            {
                disk = DemoDisk(62L * 1000 * 1000 * 1000);
                status = L.T("Échec : ", "Failed: ") + L.T("GitHub est injoignable : délai d'attente dépassé.", "GitHub is unreachable: the operation timed out.");
                statusIsError = true;
            }
            ApplyTexts();
            if (state == "confirm")
                return new MessageDialog(L.T("Effacer cette clé ?", "Erase this key?"), EraseWarning(disk, Edition),
                    L.T("Effacer et écrire", "Erase and write"), L.T("Annuler", "Cancel"), ButtonKind.Danger);
            if (state == "settings") return new SettingsDialog(settings);
            if (state == "bench") return new MessageDialog(L.T("/ctrlz est installé", "/ctrlz is installed"), BenchDoneText, "OK", null, ButtonKind.Accent);
            if (state == "disks")
            {
                var list = new System.Collections.Generic.List<UsbDisk> { DemoDisk(62L * 1000 * 1000 * 1000),
                    new UsbDisk { Number = 3, Model = "Seagate Expansion HDD", Size = 2000L * 1000 * 1000 * 1000 } };
                return new DiskDialog { Demo = list };
            }
            return this;
        }
    }
}
