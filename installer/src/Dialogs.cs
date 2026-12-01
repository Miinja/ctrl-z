// The dialogs (message, USB key choice, business settings), in the app theme of Ui.cs.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CtrlZ
{
    /// <summary>Base of the dialogs: title, content, row of buttons.</summary>
    public class ThemedDialog : Form
    {
        protected readonly Label Heading;
        protected int Pad;

        /// <summary><paramref name="width"/> at 96 dpi; with <paramref name="textWidth"/>, it grows with
        /// the text size in full (a dialog of long help texts), else half as fast.</summary>
        public ThemedDialog(string title, int width, bool textWidth = false)
        {
            Pad = Theme.S(24);
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.F(9.5f);
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(textWidth ? Theme.T(width) : Theme.Wide(width), Theme.S(200));
            Text = "Ctrl-Z";
            Heading = Theme.Label(Theme.F(14f), Theme.Text);
            Heading.Text = title;
            Heading.SetBounds(Pad, Theme.S(20), ContentWidth, Theme.TextHeight(title, Heading.Font, ContentWidth));
            Controls.Add(Heading);
        }

        protected int ContentWidth { get { return ClientSize.Width - 2 * Pad; } }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitleBar(this); }

        /// <summary>Places the buttons at <paramref name="y"/>, right-aligned, the first one being
        /// the rightmost; then sizes the window to end below them.</summary>
        protected void PlaceButtons(int y, params FlatButton[] buttons)
        {
            int x = ClientSize.Width - Pad;
            int h = Theme.T(38);
            foreach (FlatButton b in buttons)
            {
                int w = Math.Max(Theme.T(110), b.PreferredWidth);
                x -= w;
                b.SetBounds(x, y, w, h);
                x -= Theme.S(12);
                Controls.Add(b);
            }
            Theme.FitHeight(this, y + h + Pad);
        }

        protected static FlatButton Button(string text, ButtonKind kind)
        {
            return new FlatButton { Text = text, Kind = kind };
        }
    }

    /// <summary>Message or question, instead of the system message boxes.</summary>
    public sealed class MessageDialog : ThemedDialog
    {
        public MessageDialog(string title, string text, string yes, string no, ButtonKind yesKind)
            : base(title, 500)
        {
            Label body = Theme.Label(Theme.F(10f), Theme.Secondary);
            body.Text = text;
            body.SetBounds(Pad, Heading.Bottom + Theme.S(12), ContentWidth, Theme.TextHeight(text, body.Font, ContentWidth) + Theme.S(4));
            Controls.Add(body);

            int y = body.Bottom + Theme.S(24);
            FlatButton ok = Button(yes, yesKind);
            ok.Click += delegate { DialogResult = DialogResult.Yes; };
            if (no != null)
            {
                FlatButton cancel = Button(no, ButtonKind.Ghost);
                cancel.Click += delegate { DialogResult = DialogResult.No; };
                PlaceButtons(y, ok, cancel);
                cancel.TabIndex = 0; ok.TabIndex = 1;      // declining has the focus by default
            }
            else PlaceButtons(y, ok);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.No; return true; }
            return base.ProcessDialogKey(keyData);
        }

        public static bool Ask(IWin32Window owner, string title, string text, string yes, string no, bool danger)
        {
            using (var d = new MessageDialog(title, text, yes, no, danger ? ButtonKind.Danger : ButtonKind.Accent))
                return d.ShowDialog(owner) == DialogResult.Yes;
        }

        public static void Show(IWin32Window owner, string title, string text)
        {
            using (var d = new MessageDialog(title, text, "OK", null, ButtonKind.Accent)) d.ShowDialog(owner);
        }
    }

    /// <summary>USB key selection.</summary>
    public sealed class DiskDialog : ThemedDialog
    {
        readonly ListBox list = new ListBox();
        readonly Label empty;
        readonly FlatButton ok;
        public UsbDisk Selected;
        /// <summary>Disks shown instead of the real detection (screenshots).</summary>
        public List<UsbDisk> Demo;

        public DiskDialog()
            : base(L.T("Choisir la clé USB", "Select the USB key"), 520)
        {
            Label hint = Theme.Label(Theme.F(9.5f), Theme.Secondary);
            hint.Text = L.T("Seuls les disques USB sont proposés. La clé choisie sera entièrement effacée.",
                            "Only USB disks are listed. The key you select will be completely erased.");
            hint.SetBounds(Pad, Heading.Bottom + Theme.S(8), ContentWidth, Theme.TextHeight(hint.Text, hint.Font, ContentWidth));

            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = Math.Min(255, Theme.T(64));
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Fill;
            list.ForeColor = Theme.Text;
            list.IntegralHeight = false;
            list.AccessibleName = Heading.Text;
            list.SetBounds(Pad + 1, hint.Bottom + Theme.S(12) + 1, ContentWidth - 2, list.ItemHeight * 3 + Theme.S(8));
            list.DrawItem += DrawDisk;
            list.SelectedIndexChanged += delegate { ok.Enabled = list.SelectedItem != null; };
            list.DoubleClick += delegate { Accept(); };
            list.GotFocus += delegate { Invalidate(); };
            list.LostFocus += delegate { Invalidate(); };

            empty = Theme.Label(Theme.F(9.5f), Theme.Secondary);
            empty.Text = L.T("Aucune clé USB détectée.\nBranchez-en une, puis cliquez sur Actualiser.",
                             "No USB key detected.\nPlug one in, then click Refresh.");
            empty.BackColor = Theme.Fill;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            empty.Bounds = list.Bounds;
            Controls.AddRange(new Control[] { hint, empty, list });

            ok = Button(L.T("Choisir", "Select"), ButtonKind.Accent);
            ok.Click += delegate { Accept(); };
            FlatButton cancel = Button(L.T("Annuler", "Cancel"), ButtonKind.Ghost);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            FlatButton refresh = Button(L.T("Actualiser", "Refresh"), ButtonKind.Ghost);
            refresh.Click += delegate { Reload(); };
            Controls.Add(refresh);
            PlaceButtons(list.Bottom + Theme.S(20), ok, cancel);
            refresh.SetBounds(Pad, ok.Top, Math.Max(Theme.T(110), refresh.PreferredWidth), ok.Height);
            list.TabIndex = 0; refresh.TabIndex = 1; cancel.TabIndex = 2; ok.TabIndex = 3;
            Load += delegate { Reload(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            // the list's frame, so the field shows against the page
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            bool focus = list.Focused;
            Rectangle r = Rectangle.Inflate(list.Bounds, 1, 1);
            Theme.StrokeRound(e.Graphics, focus ? Theme.Text : Theme.Border, new RectangleF(r.X - 0.5f, r.Y - 0.5f, r.Width + 1, r.Height + 1), Theme.S(4f), focus ? 2f : 1f);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            if (keyData == Keys.Enter && list.Focused) { Accept(); return true; }
            return base.ProcessDialogKey(keyData);
        }

        void Accept()
        {
            Selected = list.SelectedItem as UsbDisk;
            if (Selected != null) DialogResult = DialogResult.OK;
        }

        void Reload()
        {
            list.Items.Clear();
            foreach (UsbDisk d in Demo ?? Disks.ListUsb()) list.Items.Add(d);
            empty.Visible = list.Items.Count == 0;
            list.Visible = !empty.Visible;
            if (list.Items.Count == 1) list.SelectedIndex = 0;
            ok.Enabled = list.SelectedItem != null;
        }

        void DrawDisk(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var d = (UsbDisk)list.Items[e.Index];
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(Theme.Fill)) g.FillRectangle(b, e.Bounds);
            float pad = Theme.S(4f);
            var card = new RectangleF(e.Bounds.X + pad, e.Bounds.Y + pad, e.Bounds.Width - 2 * pad, e.Bounds.Height - 2 * pad);
            if (sel)
            {
                Theme.FillRound(g, Theme.Raised, card, Theme.S(8f));
                Theme.StrokeRound(g, Theme.Border, card, Theme.S(8f), 1f);
            }
            // radio mark: the accent marks the chosen key
            float cx = e.Bounds.X + Theme.S(24f), cy = e.Bounds.Y + e.Bounds.Height / 2f, rr = Theme.S(7f);
            using (var p = new Pen(sel ? Theme.Accent : Theme.Border, Theme.S(1.5f))) g.DrawEllipse(p, cx - rr, cy - rr, 2 * rr, 2 * rr);
            if (sel) using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, cx - rr / 2, cy - rr / 2, rr, rr);
            int x = e.Bounds.X + Theme.S(44), w = e.Bounds.Width - Theme.S(60), half = e.Bounds.Height / 2;
            using (Font name = Theme.Semi(10f))
                TextRenderer.DrawText(g, d.Model, name, new Rectangle(x, e.Bounds.Y + Theme.S(4), w, half - Theme.S(4)),
                    Theme.Text, TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            string info = UsbDisk.FormatSize(d.Size) + "  ·  " + L.T("disque ", "disk ") + d.Number;
            if (d.Size > MainForm.BigDisk) info += "  ·  " + L.T("très grand pour une clé", "very large for a key");
            TextRenderer.DrawText(g, info, list.Font, new Rectangle(x, e.Bounds.Y + half + Theme.S(2), w, half - Theme.S(6)),
                d.Size > MainForm.BigDisk ? Theme.Danger : Theme.Secondary, TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (sel && list.Focused && (e.State & DrawItemState.Focus) != 0) Theme.FocusRing(g, Theme.Text, card, Theme.S(8f));
        }
    }

    /// <summary>Business edition settings, written to the key.</summary>
    public sealed class KeySettings
    {
        public string Company = "", KeyId = "", LogUrl = "", Token = "", GitUrl = "";

        public bool Complete { get { return Validate() == null; } }

        /// <summary>Error message, or null when the settings are valid.</summary>
        public string Validate()
        {
            if (!Regex.IsMatch(KeyId, "^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$"))
                return L.T("Le nom de la clé est obligatoire : lettres, chiffres, point, tiret ou souligné (ex. cle01).",
                           "The key name is required: letters, digits, dot, dash or underscore (e.g. key01).");
            if (LogUrl.Length > 0 && !Regex.IsMatch(LogUrl, "^https?://[^\\s]+$"))
                return L.T("L'adresse du serveur de journaux doit commencer par https://",
                           "The log server address must start with https://");
            if (LogUrl.Length > 0 && Token.Length == 0)
                return L.T("Un serveur de journaux est indiqué : le jeton de la clé est obligatoire.",
                           "A log server is set: the key token is required.");
            if (GitUrl.Length > 0 && !Regex.IsMatch(GitUrl, "^https?://[^\\s]+$"))
                return L.T("L'adresse du dépôt de mise à jour doit commencer par https://",
                           "The update repository address must start with https://");
            return null;
        }
    }

    public sealed class SettingsDialog : ThemedDialog
    {
        readonly TextBox[] boxes = new TextBox[5];
        readonly Label message;
        readonly FlatButton test;
        public readonly KeySettings Result = new KeySettings();

        public static string ServerGuideUrl
        {
            get { return "https://github.com/" + Releases.Repo + "/blob/main/server/" + L.T("README.fr.md", "README.md"); }
        }

        public SettingsDialog(KeySettings current)
            : base(L.T("Réglages de l'édition entreprise", "Business edition settings"), 600, true)
        {
            string[] labels = {
                L.T("Nom de l'entreprise", "Company name"),
                L.T("Nom de cette clé", "Name of this key"),
                L.T("Serveur de journaux", "Log server"),
                L.T("Jeton de la clé", "Key token"),
                L.T("Dépôt de mise à jour", "Update repository") };
            string[] tags = {
                L.T("facultatif", "optional"), L.T("obligatoire", "required"), L.T("facultatif", "optional"),
                L.T("obligatoire avec un serveur", "required with a server"), L.T("facultatif", "optional") };
            string[] help = {
                L.T("Le nom de votre atelier ou de votre société. Il sert seulement à identifier à qui appartient la clé.",
                    "The name of your workshop or company. It only identifies who the key belongs to."),
                L.T("Un nom que vous choisissez pour reconnaître cette clé dans les journaux, par exemple cle01. Prenez le même nom que sur la ligne de cette clé dans tokens.txt.",
                    "A name you choose to recognise this key in the logs, for example key01. Use the same name as on this key's line in tokens.txt."),
                L.T("L'adresse de votre récepteur de journaux : https:// suivi de la valeur LOGS_DOMAIN du fichier server/.env de votre serveur. Vide : le journal reste sur la clé.",
                    "The address of your log receiver: https:// followed by the LOGS_DOMAIN value from server/.env on your server. Empty: logs stay on the key."),
                L.T("Le jeton écrit sur la ligne de cette clé dans server/tokens.txt (nom, puis jeton). Pour en créer un sur le serveur : openssl rand -hex 32",
                    "The token on this key's line in server/tokens.txt (name, then token). To create one on the server: openssl rand -hex 32"),
                L.T("Laissez vide : la clé se met à jour depuis le dépôt GitHub du projet. À remplir seulement si l'entreprise héberge sa propre copie (adresse https du dépôt).",
                    "Leave empty: the key updates from the project's GitHub repository. Fill in only if the company hosts its own copy (https address of the repository).") };
            string[] values = { current.Company, current.KeyId, current.LogUrl, current.Token, current.GitUrl };
            int width = ContentWidth;
            int y = Heading.Bottom + Theme.S(16);
            for (int i = 0; i < 5; i++)
            {
                Label label = Theme.Label(Theme.F(9.5f), Theme.Text);
                label.Text = labels[i];
                label.TextAlign = ContentAlignment.BottomLeft;
                Label tag = Theme.Label(Theme.F(9f), i == 1 ? Theme.Secondary : Theme.Muted);
                tag.Text = tags[i];
                tag.TextAlign = ContentAlignment.BottomRight;
                int tagW = Theme.TextWidth(tags[i], tag.Font) + Theme.S(4);
                label.SetBounds(Pad, y, width - tagW - Theme.S(8), Theme.T(20));
                tag.SetBounds(Pad + width - tagW, y, tagW, Theme.T(20));
                y += Theme.T(20) + Theme.S(4);

                var frame = new Panel { BackColor = Theme.Raised };
                frame.SetBounds(Pad, y, width, Theme.T(32));
                TextBox box = boxes[i] = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Raised, ForeColor = Theme.Text, Font = Theme.F(10.5f), Text = values[i] };
                box.SetBounds(Theme.S(10), (frame.Height - box.PreferredHeight) / 2, width - Theme.S(20), box.PreferredHeight);
                box.AccessibleName = labels[i] + " (" + tags[i] + ")";
                box.AccessibleDescription = help[i];
                frame.Controls.Add(box);
                frame.Paint += delegate(object s, PaintEventArgs e)
                {
                    // the field's border, 2 px in the text color while it has the focus
                    var p = (Panel)s;
                    bool focus = p.Controls[0].Focused;
                    using (var pen = new Pen(focus ? Theme.Text : Theme.Border, focus ? 2f : 1f))
                        e.Graphics.DrawRectangle(pen, focus ? 1 : 0, focus ? 1 : 0, p.Width - (focus ? 2 : 1), p.Height - (focus ? 2 : 1));
                };
                box.GotFocus += delegate(object s, EventArgs e) { ((Control)s).Parent.Invalidate(); };
                box.LostFocus += delegate(object s, EventArgs e) { ((Control)s).Parent.Invalidate(); };
                y += frame.Height + Theme.S(4);

                Label hint = Theme.Label(Theme.F(9f), Theme.Muted);
                hint.Text = help[i];
                hint.SetBounds(Pad, y, width, Theme.TextHeight(help[i], hint.Font, width));
                y += hint.Height + Theme.S(10);
                Controls.AddRange(new Control[] { label, tag, frame, hint });
            }
            boxes[3].UseSystemPasswordChar = true;

            var guide = new FlatButton { Kind = ButtonKind.Link, Font = Theme.F(9.5f),
                Text = L.T("Guide de mise en place du serveur (ouvre le navigateur)", "Server setup guide (opens the browser)") };
            guide.SetBounds(Pad - Theme.S(4), y, Math.Min(width, guide.PreferredWidth), Theme.T(28));
            guide.Click += delegate { try { System.Diagnostics.Process.Start(ServerGuideUrl); } catch (Exception) { } };
            Controls.Add(guide);
            y += guide.Height + Theme.S(6);

            message = Theme.Label(Theme.F(9.5f), Theme.Secondary);
            message.LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite;
            message.SetBounds(Pad, y, width, Theme.TextHeight("1\n2", message.Font, width));
            Controls.Add(message);
            y = message.Bottom + Theme.S(12);

            FlatButton ok = Button(L.T("Enregistrer", "Save"), ButtonKind.Accent);
            ok.Click += delegate { Accept(); };
            FlatButton cancel = Button(L.T("Annuler", "Cancel"), ButtonKind.Ghost);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            test = Button(L.T("Tester le serveur", "Test the server"), ButtonKind.Ghost);
            test.Click += async delegate { await TestServer(); };
            Controls.Add(test);
            PlaceButtons(y, ok, cancel);
            test.SetBounds(Pad, ok.Top, Math.Max(Theme.T(110), test.PreferredWidth), ok.Height);
        }

        void Say(string text, Color color) { message.ForeColor = color; message.Text = text; }

        void Collect()
        {
            Result.Company = boxes[0].Text.Trim(); Result.KeyId = boxes[1].Text.Trim(); Result.LogUrl = boxes[2].Text.Trim().TrimEnd('/');
            Result.Token = boxes[3].Text.Trim(); Result.GitUrl = boxes[4].Text.Trim();
        }

        void Accept()
        {
            Collect();
            string problem = Result.Validate();
            if (problem != null) { Say(problem, Theme.Danger); return; }
            DialogResult = DialogResult.OK;
        }

        /// <summary>Queries the receiver: reachable? token accepted? Writes nothing to it.</summary>
        async System.Threading.Tasks.Task TestServer()
        {
            Collect();
            string url = Result.LogUrl, token = Result.Token;
            if (!Regex.IsMatch(url, "^https?://[^\\s]+$"))
            {
                Say(L.T("Indiquez d'abord l'adresse du serveur de journaux (https://…).", "Enter the log server address first (https://…)."), Theme.Danger);
                return;
            }
            test.Enabled = false;
            Say(L.T("Test en cours…", "Testing…"), Theme.Secondary);
            string result = await System.Threading.Tasks.Task.Run(delegate { return Probe(url, token); });
            if (IsDisposed) return;
            test.Enabled = true;
            Say(result.Substring(1), result[0] == '+' ? Theme.Ok : Theme.Danger);
        }

        /// <summary>Result prefixed with + (all good) or - (problem).</summary>
        public static string Probe(string url, string token)
        {
            try
            {
                System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;   // TLS 1.2
                var health = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url + "/healthz");
                health.Timeout = 8000;
                using (health.GetResponse()) { }
                if (token.Length == 0)
                    return "-" + L.T("Serveur joignable. Renseignez le jeton de la clé pour le vérifier aussi.", "Server reachable. Enter the key token to check it too.");
                var post = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url + "/api/logs");
                post.Method = "POST"; post.Timeout = 8000; post.ContentLength = 0;
                post.ContentType = "application/x-ndjson";
                post.Headers["Authorization"] = "Bearer " + token;
                using (post.GetResponse()) { }
                return "+" + L.T("Serveur joignable et jeton accepté.", "Server reachable and token accepted.");
            }
            catch (System.Net.WebException e)
            {
                var response = e.Response as System.Net.HttpWebResponse;
                if (response != null && (int)response.StatusCode == 401)
                    return "-" + L.T("Serveur joignable, mais ce jeton est refusé : vérifiez la ligne de la clé dans tokens.txt.",
                                     "Server reachable, but this token is refused: check the key's line in tokens.txt.");
                if (response != null)
                    return "-" + L.T("Le serveur répond avec une erreur ", "The server answers with error ") + (int)response.StatusCode
                               + L.T(" : est-ce bien l'adresse du récepteur de journaux ?", ": is this really the log receiver's address?");
                if (e.Status == System.Net.WebExceptionStatus.TrustFailure)
                    return "-" + L.T("Certificat du serveur non reconnu par ce PC (autorité interne ?). La clé, elle, l'acceptera si son image contient le certificat.",
                                     "The server's certificate is not trusted by this PC (internal authority?). The key will accept it if its image includes the certificate.");
                return "-" + L.T("Serveur injoignable depuis ce PC : ", "Server unreachable from this PC: ") + e.Message;
            }
            catch (Exception e)
            {
                return "-" + L.T("Test impossible : ", "Test failed: ") + e.Message;
            }
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Enter) { Accept(); return true; }
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
            return base.ProcessDialogKey(keyData);
        }
    }
}
