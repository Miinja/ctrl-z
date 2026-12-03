// Entry point of the Ctrl-Z installer.
using System;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace CtrlZ
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // WinForms accessibility of .NET 4.8 (UI Automation, live regions), off by default
            // for an exe built without a target framework
            AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures", false);
            AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures.2", false);
            AppContext.SetSwitch("Switch.UseLegacyAccessibilityFeatures.3", false);
            if (args.Length >= 1 && args[0] == "--selftest") return SelfTest(args);
            if (args.Length >= 5 && args[0] == "--fetch")
            {
                // --fetch <image url> <checksum url> <size> <log>: the download alone, with
                // its resume logic, against any server. Used by the tests.
                try
                {
                    var image = new ReleaseImage { Tag = "test", IsoUrl = args[1], ShaUrl = args[2], Size = long.Parse(args[3]) };
                    string file = Releases.Download(image, "fetchtest", delegate(string s, long d, long t) { });
                    File.WriteAllText(args[4], "ok " + new FileInfo(file).Length);
                }
                catch (Exception e) { File.WriteAllText(args[4], "error " + e.Message); }
                return 0;
            }
            if (args.Length >= 4 && args[0] == "--probe")
            {
                // --probe <address> <token> <file>: the log server test, without a window
                File.WriteAllText(args[3], SettingsDialog.Probe(args[1], args[2]));
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool shot = args.Length >= 2 && args[0] == "--screenshot";
            int textScale;
            Theme.Init(shot && args.Length >= 5 ? args[4] : null, shot && args.Length >= 6 && int.TryParse(args[5], out textScale) ? textScale : 0);
            if (shot)
            {
                // --screenshot <png> [fr|en] [state] [light|dark] [text size %]: renders the window
                // (or a dialog) to a PNG, to check the layout, without animation. States: see MainForm.Demo.
                Theme.Motion = false;
                if (args.Length >= 3) L.Lang = args[2] == "fr" ? "fr" : "en";
                using (var form = new MainForm())
                {
                    form.Show();
                    Form shown = form.Demo(args.Length >= 4 ? args[3] : "");
                    if (shown != form) shown.Show(form);
                    Application.DoEvents();
                    using (var bmp = new System.Drawing.Bitmap(shown.Width, shown.Height))
                    {
                        shown.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, shown.Width, shown.Height));
                        bmp.Save(args[1], System.Drawing.Imaging.ImageFormat.Png);
                    }
                    if (shown != form) shown.Dispose();
                }
                return 0;
            }
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                MessageBox.Show(L.T("L'écriture d'une clé USB demande les droits d'administrateur.\nFaites un clic droit sur le programme, puis « Exécuter en tant qu'administrateur ».",
                                    "Writing a USB key requires administrator rights.\nRight-click the program, then \"Run as administrator\"."),
                    "Ctrl-Z", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            Application.Run(new MainForm());
            return 0;
        }

        // --selftest <image> <target file>: exercises the copy, the settings block and the
        // read-back on a plain file, and lists the USB keys. Writes to no disk.
        static int SelfTest(string[] args)
        {
            try
            {
                var log = new StringWriter();
                foreach (UsbDisk d in Disks.ListUsb()) log.WriteLine("usb: " + d);
                if (args.Length >= 3)
                {
                    string env = Imaging.EnvLine("RECOVERY_COMPANY", "L'atelier \"test\" $HOME `x`")
                               + Imaging.EnvLine("RECOVERY_KEY_ID", "cle01")
                               + Imaging.EnvLine("RECOVERY_LOG_URL", "https://logs.exemple.lan")
                               + Imaging.EnvLine("RECOVERY_LOG_TOKEN", "0123456789abcdef0123456789abcdef");
                    byte[] blob = Imaging.BuildBlob(env);
                    long length = new FileInfo(args[1]).Length;
                    using (var target = new FileStream(args[2], FileMode.Create, FileAccess.ReadWrite))
                    {
                        string sha = Imaging.Write(args[1], target, blob, null);
                        log.WriteLine("sha256: " + sha);
                        log.WriteLine("blob_offset: " + Imaging.BlobOffset(length));
                        log.WriteLine("verify: " + Imaging.Verify(target, length, sha, blob, null));
                        target.Position = 5; target.WriteByte(0xFF);          // deliberate corruption
                        log.WriteLine("verify_after_corruption: " + Imaging.Verify(target, length, sha, blob, null));

                        // Update of a key that has booted: its first boot appended the persistence
                        // and CTRL-Z entries to the MBR, after the image. They and their data must survive.
                        long dataStart = Imaging.BlobOffset(length) + Imaging.BlobArea + 1024 * 1024;
                        var s0 = new byte[512];
                        target.Position = 0; target.Read(s0, 0, 512);
                        s0[510] = 0x55; s0[511] = 0xAA;
                        s0[0x1DE + 4] = 0x83; BitConverter.GetBytes((uint)(dataStart / 512)).CopyTo(s0, 0x1DE + 8);
                        s0[0x1EE + 4] = 0x07; BitConverter.GetBytes((uint)(dataStart / 512 + 2048)).CopyTo(s0, 0x1EE + 8);
                        target.Position = 0; target.Write(s0, 0, 512);
                        byte[] marker = System.Text.Encoding.ASCII.GetBytes("PERSISTENCE-DATA");
                        target.Position = dataStart; target.Write(marker, 0, marker.Length);
                        byte[] keyStart = (byte[])s0.Clone();
                        log.WriteLine("update_key_data_start: " + (Imaging.KeyDataStart(keyStart) == dataStart));
                        log.WriteLine("update_fits: " + Imaging.FitsBefore(length, dataStart));
                        log.WriteLine("update_refuses_too_big: " + !Imaging.FitsBefore(dataStart, dataStart));
                        string sha2 = Imaging.Write(args[1], target, null, null, keyStart);
                        // As if the write stopped here: the persistence must still be listed in sector 0.
                        var cut = new byte[512];
                        target.Position = 0; target.Read(cut, 0, 512);
                        log.WriteLine("update_cut_keeps_partitions: " + (Imaging.KeyDataStart(cut) == dataStart));
                        log.WriteLine("update_verify: " + Imaging.Verify(target, length, sha2, null, null));
                        log.WriteLine("update_partitions_restored: " + Imaging.RestoreKeyPartitions(target, keyStart));
                        var back = new byte[marker.Length];
                        target.Position = dataStart; target.Read(back, 0, back.Length);
                        log.WriteLine("update_persistence_intact: " + (System.Text.Encoding.ASCII.GetString(back) == "PERSISTENCE-DATA"));

                        // Erase: the same partition must not be found again by the first boot.
                        long size = dataStart + 2 * Imaging.WipeLength + 512;
                        target.SetLength(size);
                        target.Position = size - 512; target.Write(marker, 0, marker.Length);   // GPT copy at the end
                        Imaging.WipeOld(target, keyStart, size);
                        target.Position = dataStart; target.Read(back, 0, back.Length);
                        bool gone = Array.TrueForAll(back, delegate(byte b) { return b == 0; });
                        target.Position = size - 512; target.Read(back, 0, back.Length);
                        log.WriteLine("erase_old_partition_gone: " + gone);
                        log.WriteLine("erase_disk_end_gone: " + Array.TrueForAll(back, delegate(byte b) { return b == 0; }));
                        log.WriteLine("erase_stays_in_disk: " + (target.Length == size));
                    }
                }
                var iso = new byte[65536];
                System.Text.Encoding.ASCII.GetBytes("Ctrl-Z (business) v0.10.0".PadRight(128)).CopyTo(iso, 32768 + 574);
                log.WriteLine("key_version: " + (Imaging.KeyVersion(iso) == "v0.10.0" && Imaging.KeyEdition(iso) == "business"));
                System.Text.Encoding.ASCII.GetBytes("Ctrl-Z (personal)".PadRight(128)).CopyTo(iso, 32768 + 574);
                log.WriteLine("key_version_old: " + (Imaging.KeyVersion(iso) == null && Imaging.KeyEdition(iso) == "personal"));
                BenchSelfTest(log);
                bool contrast = Theme.CheckContrast(log);
                log.WriteLine("contrast_all: " + contrast);
                File.WriteAllText(args.Length >= 4 ? args[3] : "selftest.log", log.ToString());
                return contrast ? 0 : 3;
            }
            catch (Exception e)
            {
                File.WriteAllText("selftest-error.log", e.ToString());
                return 2;
            }
        }

        // /ctrlz installation into a temporary profile, the files read from the repository
        // the exe was built in (installer\out\..\..).
        static void BenchSelfTest(StringWriter log)
        {
            string repo = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", ".."));
            string root = Path.Combine(Path.GetTempPath(), "CtrlZBenchTest");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            string skills = Path.Combine(root, "skills"), work = Path.Combine(root, "Ctrl-Z");
            Func<string, byte[]> fetch = delegate(string p) { return File.ReadAllBytes(Path.Combine(repo, p.Replace('/', '\\'))); };

            Bench.Install(skills, work, "fr", fetch);
            bool ok = File.ReadAllText(Path.Combine(work, "lang.txt")) == "fr";
            foreach (string[] f in Bench.Files)
            {
                string dest = Bench.Destination(f, skills, work);
                bool same = File.Exists(dest) && Convert.ToBase64String(File.ReadAllBytes(dest)) == Convert.ToBase64String(fetch(f[0]));
                if (!same) log.WriteLine("bench_missing: " + dest);
                ok &= same;
            }
            log.WriteLine("bench_install: " + ok);

            string notes = Path.Combine(work, "2026-01-01_test\\notes.md");
            Directory.CreateDirectory(Path.GetDirectoryName(notes));
            File.WriteAllText(notes, "client notes");
            Bench.Install(skills, work, "en", fetch);
            log.WriteLine("bench_keeps_jobs: " + (File.Exists(notes) && File.ReadAllText(notes) == "client notes"
                && File.ReadAllText(Path.Combine(work, "lang.txt")) == "en"));
            Directory.Delete(root, true);

            // 404 (or offline): a readable message naming the file, not the raw WebException
            string msg = "";
            try { Bench.FetchFromGitHub("bench/does-not-exist.txt"); } catch (IOException e) { msg = e.Message; }
            log.WriteLine("bench_fetch_error: " + (msg.Contains("bench/does-not-exist.txt") && msg.Contains(L.T("Rien n'a été installé", "Nothing was installed"))));
            log.WriteLine("bench_same_user: " + (Bench.OtherDesktopUser() == null));
        }
    }
}
