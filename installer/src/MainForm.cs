// The installer's window: one centred column. At the top, the mission switch (USB key or
// workshop PC); then the hero (a Z keycap in a progress ring, Hero.cs) that tells where the
// job stands; then the mission's title, its few settings and its buttons. Every text is a
// real Label, so screen readers read it; the look is in Ui.cs.
using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Automation;

namespace CtrlZ
{
    public sealed class MainForm : Form
    {
        /// <summary>Above this size, the disk is flagged as suspicious for a USB key.</summary>
        public const long BigDisk = 130L * 1000 * 1000 * 1000;

        enum View { Setup, Busy, Done }
        enum BenchState { Idle, Busy, Done, Failed }

        readonly Segmented segLang = new Segmented();
        readonly Segmented segMission = new Segmented();
        readonly Segmented segEdition = new Segmented();
        readonly FlatButton lnkHelp = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton lnkSettings = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton btnDisk = new FlatButton { Dropdown = true };
        readonly FlatButton lnkLocal = new FlatButton { Kind = ButtonKind.Link };
        readonly FlatButton btnUpdate = new FlatButton();
        readonly FlatButton btnWrite = new FlatButton { Kind = ButtonKind.Accent };
        readonly FlatButton btnBench = new FlatButton { Kind = ButtonKind.Accent };
        readonly FlatButton btnAgain = new FlatButton();
        readonly FlatButton btnClose = new FlatButton { Kind = ButtonKind.Accent };
        readonly Hero hero = new Hero();
        readonly Label lblVersion = Theme.Label(Theme.Mono(9f), Theme.Muted);
        readonly Label lblTitle = Theme.Label(Theme.Semi(15f), Theme.Text);
        readonly Label lblDesc = Theme.Label(Theme.F(10.5f), Theme.Secondary);
        readonly Label capEdition = Theme.Label(Theme.F(9.5f), Theme.Secondary);
        readonly Label capDisk = Theme.Label(Theme.F(9.5f), Theme.Secondary);
        readonly Label capImage = Theme.Label(Theme.F(9.5f), Theme.Secondary);
        readonly Label capFolder = Theme.Label(Theme.F(9.5f), Theme.Secondary);
        readonly Label lblImage = Theme.Label(Theme.F(9.5f), Theme.Text);
        readonly Label lblFolder = Theme.Label(Theme.F(9.5f), Theme.Text);
        readonly Label lblNote = Theme.Label(Theme.F(9.5f), Theme.Secondary);
        readonly Label lblBytes = Theme.Label(Theme.F(10f), Theme.Secondary);
        readonly Label lblStatus = Theme.Label(Theme.F(9.5f), Theme.Secondary);

        View view = View.Setup;
        UsbDisk disk;
        KeySettings settings = new KeySettings();
        string localImage;
        string status = "";
        bool statusIsError;
        BenchState bench = BenchState.Idle;
        string benchError = "";
        int phase;                               // 0 download, 1 write, 2 read-back
        string progressStep = "";
        long progressDone, progressTotal;
        int minHeight;                           // the window grows, never shrinks, so it does not jump
        int logoY = -1, keysY = -1;              // painted keycaps, in layout coordinates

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
            ClientSize = new Size(Theme.Wide(640), Theme.S(600));
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

            segLang.Font = Theme.Semi(9f);
            segLang.SetItems("FR", "EN");
            segLang.Selected = L.Lang == "fr" ? 0 : 1;
            segLang.AccessibleName = "Langue / Language";
            lnkHelp.Font = Theme.F(9.5f);
            lnkSettings.Font = lnkLocal.Font = Theme.F(9.5f);
            btnDisk.Font = Theme.F(10f);
            btnWrite.Font = btnBench.Font = btnClose.Font = Theme.Semi(10f);
            btnUpdate.Font = btnAgain.Font = Theme.Semi(10f);
            lblVersion.TextAlign = ContentAlignment.MiddleLeft;
            lblTitle.TextAlign = lblBytes.TextAlign = ContentAlignment.TopCenter;
            lblTitle.LiveSetting = AutomationLiveSetting.Polite;      // phase changes, "ready", errors
            lblStatus.LiveSetting = AutomationLiveSetting.Polite;
            foreach (Label c in new[] { capEdition, capDisk, capImage, capFolder, lblImage, lblFolder })
            {
                c.TextAlign = ContentAlignment.MiddleLeft;
                c.AutoEllipsis = true;
            }

            // tab order: the header, then the column from top to bottom
            Control[] order = { segLang, lnkHelp, segMission, segEdition, lnkSettings, btnDisk, lnkLocal, btnUpdate, btnWrite, btnBench, btnAgain, btnClose };
            for (int i = 0; i < order.Length; i++) order[i].TabIndex = i;
            Controls.AddRange(order);
            Controls.AddRange(new Control[] { hero, lblVersion, lblTitle, lblDesc, capEdition, capDisk, capImage, capFolder,
                lblImage, lblFolder, lblNote, lblBytes, lblStatus });

            segLang.SelectedChanged += delegate { L.Lang = segLang.Selected == 0 ? "fr" : "en"; ApplyTexts(); };
            segMission.SelectedChanged += delegate { ApplyTexts(); };
            segEdition.SelectedChanged += delegate { ClearStatus(); ApplyTexts(); };
            lnkHelp.Click += delegate { try { System.Diagnostics.Process.Start(HelpUrl); } catch (Exception) { } };
            btnDisk.Click += delegate { ChooseDisk(); };
            lnkSettings.Click += delegate { EditSettings(); };
            lnkLocal.Click += delegate { ChooseLocal(); };
            btnBench.Click += async delegate { await InstallBench(); };
            btnWrite.Click += async delegate { await WriteKey(false); };
            btnUpdate.Click += async delegate { await WriteKey(true); };
            btnAgain.Click += delegate { disk = null; ClearStatus(); SetView(View.Setup); };
            btnClose.Click += delegate { Close(); };
            ApplyTexts();
            // size the window for the taller of the two missions, so switching does not resize it
            segMission.Selected = 1; segMission.Selected = 0;
            Load += delegate { ActiveControl = segMission; };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(this); }

        static string HelpUrl
        {
            get { return "https://github.com/" + Releases.Repo + "/blob/main/" + L.T("README.fr.md#cr%C3%A9er-une-cl%C3%A9", "README.md#creating-a-key"); }
        }

        bool BenchMission { get { return segMission.Selected == 1; } }

        string Edition { get { return segEdition.Selected == 1 ? "business" : "personal"; } }

        static string EditionName(string edition)
        {
            return edition == "business" ? L.T("entreprise", "business") : L.T("particulier", "personal");
        }

        void ClearStatus() { status = ""; statusIsError = false; }

        void SetView(View v) { view = v; ApplyTexts(); }

        /// <summary>Sets the texts in the current language, shows the controls of the view and lays them out.</summary>
        void ApplyTexts()
        {
            Text = "Ctrl-Z";
            lblVersion.Text = BuildInfo.Version;
            segMission.SetItems(L.T("Clé USB", "USB key"), L.T("Poste de l'atelier", "Workshop PC"));
            segMission.AccessibleName = L.T("Que voulez-vous faire ?", "What do you want to do?");
            segEdition.SetItems(L.T("Particulier", "Personal"), L.T("Entreprise", "Business"));
            capEdition.Text = segEdition.AccessibleName = L.T("Édition", "Edition");
            capDisk.Text = L.T("Clé USB", "USB key");
            capImage.Text = "Image";
            capFolder.Text = L.T("Dossier", "Folder");
            lnkHelp.Text = L.T("Aide", "Help");
            lnkSettings.Text = settings.Complete
                ? L.T("Réglages : ", "Settings: ") + settings.KeyId
                : L.T("Remplir les réglages", "Fill in the settings");
            btnDisk.Text = disk != null ? disk.Model + "  ·  " + UsbDisk.FormatSize(disk.Size) : L.T("Choisir la clé…", "Select the key…");
            btnDisk.AccessibleName = capDisk.Text + " : " + btnDisk.Text;
            lblImage.Text = localImage != null ? Path.GetFileName(localImage) : L.T("Dernière version (GitHub)", "Latest release (GitHub)");
            lnkLocal.Text = localImage != null ? L.T("Revenir à la release", "Back to the release") : L.T("Fichier image local…", "Local image file…");
            lnkLocal.AccessibleName = "Image : " + lnkLocal.Text;
            lblFolder.Text = Bench.WorkDir;
            btnUpdate.Text = L.T("Mettre à jour", "Update");
            btnWrite.Text = L.T("Effacer et écrire", "Erase and write");
            btnUpdate.Enabled = btnWrite.Enabled = disk != null;
            btnBench.Text = L.T("Installer /ctrlz", "Install /ctrlz");
            btnBench.Enabled = bench != BenchState.Busy;
            btnAgain.Text = L.T("Créer une autre clé", "Create another key");
            btnClose.Text = L.T("Fermer", "Close");

            bool setup = view == View.Setup, key = setup && !BenchMission, workshop = setup && BenchMission;
            segMission.Enabled = setup && bench != BenchState.Busy;
            segLang.Enabled = view != View.Busy && bench != BenchState.Busy;
            foreach (Control c in new Control[] { capEdition, segEdition, capDisk, btnDisk, capImage, lblImage, lnkLocal, lblNote, btnUpdate, btnWrite })
                c.Visible = key;
            lnkSettings.Visible = key && Edition == "business";
            capFolder.Visible = lblFolder.Visible = btnBench.Visible = workshop;
            lblStatus.Visible = setup;
            lblBytes.Visible = view == View.Busy;
            btnAgain.Visible = btnClose.Visible = view == View.Done;
            lblNote.Visible = key || view == View.Done;
            lblDesc.TextAlign = workshop ? ContentAlignment.TopLeft : ContentAlignment.TopCenter;
            lblNote.TextAlign = view == View.Done ? ContentAlignment.TopCenter : ContentAlignment.TopLeft;
            lblStatus.TextAlign = workshop ? ContentAlignment.TopLeft : ContentAlignment.TopCenter;

            if (key)
            {
                lblTitle.Text = L.T("Créer une clé Ctrl-Z", "Create a Ctrl-Z key");
                lblDesc.Text = L.T("Elle démarre un PC en panne et guide la récupération de ses fichiers.",
                                   "It boots a failed PC and guides the recovery of its files.");
                bool big = disk != null && disk.Size > BigDisk;
                lblNote.Text = (Edition == "business"
                        ? L.T("Entreprise : pour un technicien. Chaque commande est journalisée et envoyée au serveur de l'entreprise.",
                              "Business: for a technician. Every command is logged and sent to the company's server.")
                        : L.T("Particulier : pour récupérer ses propres fichiers. Claude explique chaque étape, rien n'est envoyé à un serveur.",
                              "Personal: to recover your own files. Claude explains every step, nothing is sent to a server."))
                    + "\n" + (big
                        ? L.T("Ce disque est très grand pour une clé : vérifiez que ce n'est pas un disque de sauvegarde.",
                              "This disk is very large for a key: check it is not a backup drive.")
                        : L.T("Écrire la clé l'efface entièrement. La mettre à jour garde sa connexion Claude et ses réglages.",
                              "Writing the key erases it completely. Updating it keeps its Claude sign-in and settings."));
                lblNote.ForeColor = big ? Theme.Danger : Theme.Secondary;
                lblStatus.Text = status;
                lblStatus.ForeColor = statusIsError ? Theme.Danger : Theme.Secondary;
                hero.Set(statusIsError ? HeroState.Error : disk == null ? HeroState.Empty : HeroState.Ready, 0);
                AcceptButton = btnWrite;
            }
            else if (workshop)
            {
                lblTitle.Text = L.T("Installer /ctrlz sur ce PC", "Install /ctrlz on this PC");
                lblDesc.Text = L.T(
                    "Pour l'atelier : installe la compétence /ctrlz dans %USERPROFILE%\\.claude\\skills\\ctrlz et le dossier Ctrl-Z avec ses garde-fous. "
                  + "Ouvrez ensuite ce dossier dans l'onglet Code de l'appli Claude, acceptez la confiance du dossier, puis tapez /ctrlz. "
                  + "Prérequis : virtualisation activée dans le BIOS, WSL 2.4 ou plus récent et usbipd-win ; Claude vérifie et installe le reste. "
                  + "Relancer l'installation met /ctrlz à jour.",
                    "For the workshop: installs the /ctrlz skill in %USERPROFILE%\\.claude\\skills\\ctrlz and the Ctrl-Z folder with its guard-rails. "
                  + "Then open this folder in the Code tab of the Claude app, accept the folder trust prompt, and type /ctrlz. "
                  + "Prerequisites: virtualization enabled in the BIOS, WSL 2.4 or later and usbipd-win; Claude checks and installs the rest. "
                  + "Running the installation again updates /ctrlz.");
                lblStatus.Text = bench == BenchState.Busy ? L.T("Téléchargement des fichiers depuis GitHub…", "Downloading the files from GitHub…")
                               : bench == BenchState.Done ? BenchDoneText
                               : bench == BenchState.Failed ? L.T("Échec : ", "Failed: ") + benchError : "";
                lblStatus.ForeColor = bench == BenchState.Done ? Theme.Ok : bench == BenchState.Failed ? Theme.Danger : Theme.Secondary;
                hero.Set(bench == BenchState.Busy ? HeroState.Download : bench == BenchState.Done ? HeroState.Done
                       : bench == BenchState.Failed ? HeroState.Error : HeroState.Ready, -1);
                AcceptButton = btnBench;
            }
            else if (view == View.Busy)
            {
                lblDesc.Text = L.T("Ne retirez pas la clé et ne fermez pas cette fenêtre.", "Do not remove the key or close this window.");
                UpdateBusy();
                AcceptButton = null;
            }
            else
            {
                lblTitle.Text = L.T("La clé est prête", "The key is ready");
                lblDesc.Text = L.T("Démarrez un PC sur cette clé : l'assistant se lance tout seul. Pour le relancer plus tard, tapez :",
                                   "Boot a PC from this key: the assistant starts by itself. To start it again later, type:");
                lblDesc.AccessibleName = lblDesc.Text + " ctrlz, " + L.T("Entrée", "Enter");
                lblNote.Text = L.T("Au premier démarrage, la clé crée son espace de persistance : ce qui est fait pendant une session y est conservé.",
                                   "On first boot, the key creates its persistence space: what is done during a session is kept there.");
                lblNote.ForeColor = Theme.Secondary;
                hero.Set(HeroState.Done, 1);
                AcceptButton = btnClose;
            }
            if (view != View.Done) lblDesc.AccessibleName = null;
            if (view != View.Busy) hero.AccessibleName = lblTitle.Text;
            Relayout();
        }

        /// <summary>Phase, bytes and ring while the key is written; called at each progress step.</summary>
        void UpdateBusy()
        {
            string[] phases = {
                localImage != null ? L.T("Préparation de l'image locale", "Preparing the local image") : L.T("Téléchargement", "Download"),
                L.T("Écriture", "Writing"),
                L.T("Relecture de contrôle", "Read-back check") };
            double ratio = progressTotal > 0 ? Math.Min(1.0, (double)progressDone / progressTotal) : -1;
            lblTitle.Text = hero.AccessibleName = phases[phase];
            // the step's own words only while downloading (release lookup, resume, checksum); after, the phase says it
            string step = phase == 0 ? progressStep : "";
            lblBytes.Text = step + (ratio < 0 ? "" : (step.Length > 0 ? "\n" : "") + UsbDisk.FormatSize(progressDone) + " / "
                + UsbDisk.FormatSize(progressTotal) + "  ·  " + (int)(ratio * 100) + L.T(" %", "%"));
            hero.Set(phase == 0 ? HeroState.Download : phase == 1 ? HeroState.Write : HeroState.Verify, ratio);
        }

        // --- Layout ------------------------------------------------------------------

        void Relayout()
        {
            minHeight = Math.Max(minHeight, DoLayout());
            Theme.FitHeight(this, minHeight);
            Invalidate();
        }

        /// <summary>Places the visible controls in one column; returns the height they need.</summary>
        int DoLayout()
        {
            int W = ClientSize.Width, pad = Theme.S(28);
            int colW = Math.Min(W - 2 * Theme.S(40), Theme.Wide(540)), colX = (W - colW) / 2, colEnd = colX + colW;
            int top = AutoScrollPosition.Y;
            int y = top + Theme.S(18);

            // header: logo and version on the left, language and help on the right
            int hh = Theme.T(32);
            int helpW = lnkHelp.PreferredWidth;
            lnkHelp.SetBounds(W - pad - helpW + Theme.S(4), y, helpW, hh);
            int langW = segLang.PreferredWidth;
            segLang.SetBounds(lnkHelp.Left - Theme.S(12) - langW, y, langW, hh);
            logoY = y - top;
            int versionX = pad + Theme.T(46) + Theme.S(6) + hh + Theme.S(12);
            lblVersion.SetBounds(versionX, y, Math.Max(0, segLang.Left - versionX - Theme.S(8)), hh);
            y += hh + Theme.S(20);

            int missionW = Math.Min(colW, Math.Max(Theme.Wide(380), segMission.PreferredWidth));
            segMission.SetBounds((W - missionW) / 2, y, missionW, Theme.T(38));
            y += segMission.Height + Theme.S(12);

            int bodyTop = y;
            int heroSize = Theme.S(176);
            hero.SetBounds((W - heroSize) / 2, y, heroSize, heroSize);
            y += heroSize + Theme.S(10);

            y = Flow(lblTitle, colX, colW, y) + Theme.S(6);
            if (view == View.Busy)
            {
                lblBytes.SetBounds(colX, y, colW, Theme.TextHeight("1\n2", lblBytes.Font, colW));
                y = lblBytes.Bottom + Theme.S(10);
            }
            y = Flow(lblDesc, colX, colW, y) + Theme.S(22);

            int rowH = Theme.T(36), gap = Theme.S(12);
            int capW = 0;
            foreach (Label c in new[] { capEdition, capDisk, capImage, capFolder }) capW = Math.Max(capW, Theme.TextWidth(c.Text, c.Font));
            capW += Theme.S(16);
            int ctlX = colX + capW, ctlW = colW - capW;

            if (view == View.Setup && !BenchMission)
            {
                capEdition.SetBounds(colX, y, capW, rowH);
                segEdition.SetBounds(ctlX, y, Math.Min(ctlW, Math.Max(Theme.Wide(220), segEdition.PreferredWidth)), rowH);
                int setW = lnkSettings.PreferredWidth;
                if (segEdition.Right + gap + setW <= colEnd)
                    lnkSettings.SetBounds(segEdition.Right + gap, y, setW, rowH);
                else if (lnkSettings.Visible)
                {   // large text: the settings link goes under the selector
                    y += rowH + Theme.S(4);
                    lnkSettings.SetBounds(ctlX - Theme.S(4), y, Math.Min(ctlW, setW), rowH);
                }
                y += rowH + gap;

                capDisk.SetBounds(colX, y, capW, rowH);
                btnDisk.SetBounds(ctlX, y, ctlW, rowH);
                y += rowH + gap;

                capImage.SetBounds(colX, y, capW, rowH);
                int localW = Math.Min(ctlW / 2, lnkLocal.PreferredWidth);
                lnkLocal.SetBounds(colEnd - localW + Theme.S(4), y, localW, rowH);
                lblImage.SetBounds(ctlX, y, lnkLocal.Left - gap - ctlX, rowH);
                y += rowH + Theme.S(16);

                y = Flow(lblNote, colX, colW, y) + Theme.S(20);
                y = Buttons(W, y, btnUpdate, btnWrite) + Theme.S(14);
                y = Status(colX, colW, y, 2);
            }
            else if (view == View.Setup)
            {
                capFolder.SetBounds(colX, y, capW, rowH);
                lblFolder.SetBounds(ctlX, y, ctlW, rowH);
                y += rowH + Theme.S(20);
                y = Buttons(W, y, btnBench) + Theme.S(14);
                y = Status(colX, colW, y, 3);
            }
            else if (view == View.Done)
            {
                keysY = y - top;
                y += Theme.T(40) + Theme.S(18);
                y = Flow(lblNote, colX, colW, y) + Theme.S(22);
                y = Buttons(W, y, btnAgain, btnClose);
            }
            y += Theme.S(24);
            if (view != View.Setup && minHeight > y - top)
            {   // progress and result: centred in the window's height, which fits the taller setup
                int shift = (minHeight - (y - top)) / 2;
                foreach (Control c in Controls) if (c.Visible && c.Top >= bodyTop) c.Top += shift;
                keysY += shift;
            }
            return y - top;
        }

        static int Flow(Label l, int x, int w, int y)
        {
            l.SetBounds(x, y, w, Theme.TextHeight(l.Text, l.Font, w));
            return l.Bottom;
        }

        /// <summary>The status line, with room for a few lines so the window does not grow when it appears.</summary>
        int Status(int x, int w, int y, int lines)
        {
            int reserve = Theme.TextHeight(new string('\n', lines - 1), lblStatus.Font, w);
            lblStatus.SetBounds(x, y, w, Math.Max(reserve, Theme.TextHeight(lblStatus.Text, lblStatus.Font, w)));
            return lblStatus.Bottom;
        }

        /// <summary>Centred row of buttons, the primary one last (on the right).</summary>
        static int Buttons(int W, int y, params FlatButton[] buttons)
        {
            int h = Theme.T(42), gap = Theme.S(12), total = -gap;
            foreach (FlatButton b in buttons) total += Math.Max(Theme.T(150), b.PreferredWidth) + gap;
            int x = (W - total) / 2;
            foreach (FlatButton b in buttons)
            {
                int w = Math.Max(Theme.T(150), b.PreferredWidth);
                b.SetBounds(x, y, w, h);
                x += w + gap;
            }
            return y + h;
        }

        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Theme.Back);
            int dy = AutoScrollPosition.Y, pad = Theme.S(28), hh = Theme.T(32);

            // logo: the two keys of the shortcut
            using (Font f = Theme.Semi(9f))
            {
                Theme.Keycap(g, "Ctrl", new RectangleF(pad, logoY + dy, Theme.T(46), hh), f);
                Theme.Keycap(g, "Z", new RectangleF(pad + Theme.T(46) + Theme.S(6), logoY + dy, hh, hh), f);
            }

            if (view == View.Done)
            {
                // the command to type: c t r l z, then Enter
                int kw = Theme.T(34), kh = Theme.T(40), step = kw + Theme.S(4);
                string enter = L.T("Entrée", "Enter");
                using (Font mono = Theme.Mono(12f))
                using (Font f = Theme.F(9.5f))
                {
                    int enterW = Theme.TextWidth(enter, f) + Theme.S(24);
                    float x = (ClientSize.Width - (5 * step + Theme.S(8) + enterW)) / 2f;
                    foreach (char c in "ctrlz")
                    {
                        Theme.Keycap(g, c.ToString(), new RectangleF(x, keysY + dy, kw, kh), mono);
                        x += step;
                    }
                    Theme.Keycap(g, enter, new RectangleF(x + Theme.S(8), keysY + dy, enterW, kh), f);
                }
            }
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
                if (view == View.Busy) UpdateBusy();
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
            byte[] blob = null, keyStart = null, oldStart = null;
            if (update)
            {
                try { keyStart = Disks.ReadStart(target, 65536); }
                catch (IOException e) { MessageDialog.Show(this, L.T("Mise à jour impossible", "Update not possible"), e.Message); return; }
                if (Imaging.KeyDataStart(keyStart) < 0)
                {
                    MessageDialog.Show(this, L.T("Mise à jour impossible", "Update not possible"),
                        L.T("Cette clé n'a pas d'espace de persistance : ce n'est pas une clé Ctrl-Z, ou elle n'a jamais démarré. Utilisez « Effacer et écrire ».",
                            "This key has no persistence space: it is not a Ctrl-Z key, or it has never been booted. Use \"Erase and write\"."));
                    return;
                }
                edition = Imaging.KeyEdition(keyStart) ?? edition;   // keep the key's own edition
                string latest = localImage != null ? Path.GetFileName(localImage) : null;
                Enabled = false;   // the version check may take a few seconds
                try { if (latest == null) latest = await Task.Run(delegate { return Releases.Latest(edition).Tag; }); }
                catch (Exception) { }   // only informative here: the download itself reports the error
                finally { Enabled = true; }
                string versions = L.T("Version de la clé : ", "Key version: ") + (Imaging.KeyVersion(keyStart) ?? L.T("inconnue (clé ancienne)", "unknown (older key)"))
                                + "\n" + L.T("Version à écrire : ", "Version to write: ") + (latest ?? L.T("inconnue (GitHub injoignable)", "unknown (GitHub unreachable)")) + "\n\n";
                if (!MessageDialog.Ask(this, L.T("Mettre à jour cette clé ?", "Update this key?"), versions +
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
                        throw new IOException(L.T("Cette version ne tient pas avant l'espace de persistance de la clé, créée avec une version plus ancienne de l'installeur. Rien n'a été écrit. Pour passer à cette version, utilisez « Effacer et écrire » : la connexion Claude et les réglages seront à refaire, mais les prochaines mises à jour garderont tout.",
                                                  "This version does not fit before the key's persistence space: the key was made with an older installer. Nothing was written. To move to this version, use \"Erase and write\": the Claude sign-in and settings will have to be redone, but later updates will keep everything."));
                    if (!update && target.Size < Imaging.BlobOffset(length) + Imaging.BlobArea + 2048L * 1024 * 1024)
                    {
                        string need = UsbDisk.FormatSize(length + 2200L * 1024 * 1024);
                        throw new IOException(L.T("Cette clé est trop petite : il faut au moins " + need + " (image + espace de persistance).",
                                                  "This key is too small: at least " + need + " is needed (image + persistence space)."));
                    }

                    if (!update) oldStart = Disks.ReadStart(target, 4096);
                    using (RawDisk raw = Disks.OpenForWrite(target, update))
                    {
                        if (!update)
                        {
                            Progress(1, L.T("Effacement de l'ancien contenu", "Erasing the old content"), 0, 0);
                            Imaging.WipeOld(raw.Stream, oldStart, target.Size);
                        }
                        string sha = Imaging.Write(image, raw.Stream, blob, delegate(long d, long t) { Progress(1, L.T("Écriture de la clé", "Writing the key"), d, t); }, keyStart);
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
            bench = BenchState.Busy;
            ApplyTexts();
            try
            {
                string lang = L.Lang;
                await Task.Run(delegate { Bench.Install(Bench.SkillsDir, Bench.WorkDir, lang, Bench.FetchFromGitHub); });
                bench = BenchState.Done;
            }
            catch (Exception e)
            {
                bench = BenchState.Failed;
                benchError = e.Message;
            }
            ApplyTexts();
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

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        public static UsbDisk DemoDisk(long size)
        {
            return new UsbDisk { Number = 2, Model = "SanDisk Ultra USB 3.0", Size = size };
        }

        /// <summary>Puts the window in a given state, or returns the dialog to capture. States:
        /// start, business, busy-download, busy-write (busy), busy-verify, done, error,
        /// bench, bench-busy, bench-done, bench-error, disks, settings, confirm, focus.</summary>
        public Form Demo(string state)
        {
            if (state != "start" && state != "" && !state.StartsWith("bench")) disk = DemoDisk(62L * 1000 * 1000 * 1000);
            if (state == "business" || state == "settings")
            {
                segEdition.Selected = 1;
                settings = new KeySettings { Company = "Atelier Exemple", KeyId = "cle01", LogUrl = "https://logs.exemple.lan", Token = "0123456789abcdef" };
            }
            if (state.StartsWith("busy"))
            {
                const long total = 1471L * 1000 * 1000;
                phase = state == "busy-download" ? 0 : state == "busy-verify" ? 2 : 1;
                progressStep = phase == 0 ? L.T("Téléchargement de l'image ", "Downloading image ") + "v0.8.1"
                             : phase == 1 ? L.T("Écriture de la clé", "Writing the key") : L.T("Relecture de contrôle", "Verifying");
                progressDone = phase == 0 ? 412L * 1000 * 1000 : phase == 1 ? 612L * 1000 * 1000 : 1103L * 1000 * 1000;
                progressTotal = total;
                view = View.Busy;
            }
            if (state == "done") view = View.Done;
            if (state == "error")
            {
                status = L.T("Échec : ", "Failed: ") + L.T("GitHub est injoignable : délai d'attente dépassé.", "GitHub is unreachable: the operation timed out.");
                statusIsError = true;
            }
            if (state.StartsWith("bench")) segMission.Selected = 1;
            if (state == "bench-busy") bench = BenchState.Busy;
            if (state == "bench-done") bench = BenchState.Done;
            if (state == "bench-error")
            {
                bench = BenchState.Failed;
                benchError = L.T("Impossible de télécharger bench/skill/SKILL.md depuis GitHub (délai d'attente dépassé). Rien n'a été installé.",
                                 "Could not download bench/skill/SKILL.md from GitHub (the operation timed out). Nothing was installed.");
            }
            ApplyTexts();
            if (state == "focus")
            {   // keyboard focus cues on, as after a Tab press, to check the focus rings
                SendMessage(Handle, 0x0128 /* WM_UPDATEUISTATE */, (IntPtr)(2 | (1 << 16)) /* UIS_CLEAR, UISF_HIDEFOCUS */, IntPtr.Zero);
                Activate();
                btnDisk.Focus();
            }
            if (state == "confirm")
                return new MessageDialog(L.T("Effacer cette clé ?", "Erase this key?"), EraseWarning(disk, Edition),
                    L.T("Effacer et écrire", "Erase and write"), L.T("Annuler", "Cancel"), ButtonKind.Danger);
            if (state == "settings") return new SettingsDialog(settings);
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
