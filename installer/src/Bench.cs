// Installs the /ctrlz skill and its working folder on this PC, for the workshop bench.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CtrlZ
{
    public static class Bench
    {
        /// <summary>Repository path, then destination: "skill" (under the skills folder) or "work" (under the working folder).</summary>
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
            return Releases.GetBytes("https://raw.githubusercontent.com/" + Releases.Repo + "/main/" + path);
        }
    }
}
