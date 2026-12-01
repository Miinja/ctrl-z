// Installs the /ctrlz skill and its working folder on this PC, for the workshop bench.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace CtrlZ
{
    public static class Bench
    {
        /// <summary>Repository path, then destination: "skill" (under the skills folder) or "work" (under the working folder).</summary>
        // Bump bench/workspace/settings-version whenever ANY of these files changes (not only
        // settings.json): `ctrlz.ps1 check` compares only that number with the repository's
        // copy in the CtrlZ distribution, so it is the one signal that the installed copies
        // (skill, guard-rails, hook, ctrlz.ps1) are stale. Re-running the installer rewrites
        // them all. The repository copy is refreshed by `setup` (git pull), so the warning
        // appears from the `check` that follows a `setup`.
        public static readonly string[][] Files = {
            new[] { "bench/skill/SKILL.md", "skill", "ctrlz\\SKILL.md" },
            new[] { "bench/workspace/CLAUDE.md", "work", "CLAUDE.md" },
            new[] { "bench/workspace/.claude/settings.json", "work", ".claude\\settings.json" },
            new[] { "bench/workspace/settings-version", "work", "settings-version" },
            new[] { "bench/log-command.ps1", "work", "log-command.ps1" },
            new[] { "bench/ctrlz.ps1", "work", "ctrlz.ps1" },
        };

        public static string SkillsDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude\\skills"); } }
        public static string WorkDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Ctrl-Z"); } }

        public static string Destination(string[] file, string skillsDir, string workDir)
        {
            return Path.Combine(file[1] == "skill" ? skillsDir : workDir, file[2]);
        }

        /// <summary>
        /// Downloads every file first, so a network failure writes nothing; then replaces
        /// each file through a temporary copy next to it. Nothing else in the working
        /// folder (recoveries, journal) is touched.
        /// </summary>
        public static void Install(string skillsDir, string workDir, string lang, Func<string, byte[]> fetch)
        {
            var data = new List<byte[]>();
            foreach (string[] f in Files) data.Add(fetch(f[0]));

            for (int i = 0; i < Files.Length; i++)
                Replace(Destination(Files[i], skillsDir, workDir), data[i]);
            Replace(Path.Combine(workDir, "lang.txt"), Encoding.ASCII.GetBytes(lang));
        }

        static void Replace(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".new";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        /// <summary>A file of the repository's main branch, from GitHub.</summary>
        public static byte[] FetchFromGitHub(string path)
        {
            string reason;
            try
            {
                byte[] b = Releases.GetBytes("https://raw.githubusercontent.com/" + Releases.Repo + "/main/" + path);
                if (b.Length > 0) return b;
                reason = L.T("fichier vide", "empty file");
            }
            catch (WebException e) { reason = e.Message; }
            catch (IOException e) { reason = e.Message; }
            throw new IOException(L.T("Impossible de télécharger " + path + " depuis GitHub (" + reason + "). Rien n'a été installé.",
                                      "Could not download " + path + " from GitHub (" + reason + "). Nothing was installed."));
        }

        /// <summary>
        /// Account of the desktop session (owner of its explorer.exe), when it differs from
        /// the account this process runs as (elevation with another admin); null if same or unknown.
        /// </summary>
        public static string OtherDesktopUser()
        {
            try
            {
                int session = Process.GetCurrentProcess().SessionId;
                SecurityIdentifier me = WindowsIdentity.GetCurrent().User;
                foreach (Process p in Process.GetProcessesByName("explorer"))
                {
                    if (p.SessionId != session) continue;
                    IntPtr h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, p.Id), token;
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        if (!OpenProcessToken(h, 0x0008 /* TOKEN_QUERY */, out token)) continue;
                        try
                        {
                            using (var owner = new WindowsIdentity(token))
                                return owner.User == me ? null : owner.Name;
                        }
                        finally { CloseHandle(token); }
                    }
                    finally { CloseHandle(h); }
                }
            }
            catch (Exception) { }
            return null;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }
}
