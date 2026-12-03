// Copies the image to the key, writes the settings block, reads back to verify.
// Works on Streams: the same logic serves the key and the tests on a file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CtrlZ
{
    public static class Imaging
    {
        public const int Chunk = 4 * 1024 * 1024;
        public const int BlobArea = 1024 * 1024;       // area reserved for the settings block
        public const int BlobMax = 60 * 1024;
        const string Magic = "CRCFGv01";

        public static string Hex(byte[] hash)
        {
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static string Sha256File(string path, Action<long, long> progress)
        {
            using (var sha = SHA256.Create())
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk))
            {
                var buf = new byte[Chunk];
                long done = 0;
                int n;
                while ((n = f.Read(buf, 0, buf.Length)) > 0)
                {
                    sha.TransformBlock(buf, 0, n, null, 0);
                    done += n;
                    if (progress != null) progress(done, f.Length);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return Hex(sha.Hash);
            }
        }

        /// <summary>Offset of the settings block: the 1 MiB boundary after the image.</summary>
        public static long BlobOffset(long imageLength)
        {
            return ((imageLength + BlobArea - 1) / BlobArea) * BlobArea;
        }

        /// <summary>A NAME='value' line that is safe to source from a shell.</summary>
        public static string EnvLine(string name, string value)
        {
            if (value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
                throw new ArgumentException("Valeur sur plusieurs lignes : " + name);
            return name + "='" + value.Replace("'", "'\\''") + "'\n";
        }

        /// <summary>1 MiB block: CRCFGv01\n size\n sha256\n content, padded with zeros.</summary>
        public static byte[] BuildBlob(string envText)
        {
            byte[] payload = new UTF8Encoding(false).GetBytes(envText);
            if (payload.Length > BlobMax) throw new ArgumentException("Réglages trop volumineux.");
            string sum;
            using (var sha = SHA256.Create()) sum = Hex(sha.ComputeHash(payload));
            byte[] header = Encoding.ASCII.GetBytes(Magic + "\n" + payload.Length + "\n" + sum + "\n");
            var blob = new byte[BlobArea];
            Buffer.BlockCopy(header, 0, blob, 0, header.Length);
            Buffer.BlockCopy(payload, 0, blob, header.Length, payload.Length);
            return blob;
        }

        /// <summary>
        /// Writes the image at the start of the target, then the settings block (or zeros,
        /// to erase the one from an earlier write). Returns the SHA-256 of what was written.
        /// </summary>
        public static string Write(string imagePath, Stream target, byte[] blob, Action<long, long> progress, byte[] keepPartitionsFrom = null)
        {
            using (var sha = SHA256.Create())
            using (var src = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk))
            {
                long total = src.Length, done = 0;
                var buf = new byte[Chunk];
                target.Position = 0;
                while (done < total)
                {
                    int n = 0, r;
                    while (n < buf.Length && (r = src.Read(buf, n, buf.Length - n)) > 0) n += r;
                    if (n == 0) break;
                    // Update: sector 0 goes out with the key's partition entries already in it, so an
                    // interrupted write never hides the persistence; the checksum covers what is written.
                    if (done == 0 && keepPartitionsFrom != null)
                        Buffer.BlockCopy(keepPartitionsFrom, KeyEntries, buf, KeyEntries, KeyEntriesLength);
                    sha.TransformBlock(buf, 0, n, null, 0);
                    // A raw disk only accepts multiples of the sector size.
                    int padded = (n + 4095) / 4096 * 4096;
                    if (padded > n) Array.Clear(buf, n, padded - n);
                    target.Write(buf, 0, padded);
                    done += n;
                    if (progress != null) progress(done, total);
                }
                sha.TransformFinalBlock(buf, 0, 0);

                target.Position = BlobOffset(total);
                byte[] area = blob ?? new byte[BlobArea];
                target.Write(area, 0, area.Length);
                target.Flush();
                return Hex(sha.Hash);
            }
        }

        public const int WipeLength = 16 * 1024 * 1024;        // a whole LUKS2 header
        const long PersistenceStart = 3072L * 1024 * 1024;     // RESERVE_MIB in scripts/firstboot.sh

        /// <summary>Erases the start of every old partition, and the copy of a GPT at the end of the
        /// disk. The image only covers the beginning of the key: without this, the first boot puts
        /// its new partitions where the old ones were and finds their file systems again.</summary>
        public static void WipeOld(Stream target, byte[] oldStart, long size)
        {
            // Also where a key erased by an older installer kept its persistence, no longer listed.
            var starts = new SortedSet<long> { PersistenceStart, size - BlobArea };
            if (oldStart.Length >= 512 && oldStart[510] == 0x55 && oldStart[511] == 0xAA)
                for (int i = 0; i < 4; i++)
                    starts.Add(BitConverter.ToUInt32(oldStart, 0x1BE + 16 * i + 8) * 512L);
            var zeros = new byte[Chunk];
            foreach (long start in starts)
            {
                if (start <= 0 || start >= size) continue;
                long end = Math.Min(start / 4096 * 4096 + WipeLength, size);
                target.Position = start / 4096 * 4096;
                while (target.Position < end) target.Write(zeros, 0, (int)Math.Min(zeros.Length, end - target.Position));
            }
            target.Flush();
        }

        // MBR entries 3 and 4: the persistence (type 0x83) and CTRL-Z (type 0x07) partitions
        // that the key's first boot appends after the image. An update must keep them.
        const int KeyEntries = 0x1DE, KeyEntriesLength = 32;

        /// <summary>Byte offset where the key's own partitions start, or -1 if it has none
        /// (not a Ctrl-Z key, or never booted, so nothing to keep).</summary>
        public static long KeyDataStart(byte[] start)
        {
            if (start.Length < 512 || start[510] != 0x55 || start[511] != 0xAA) return -1;
            if (start[KeyEntries + 4] != 0x83 || start[KeyEntries + 16 + 4] != 0x07) return -1;
            long a = BitConverter.ToUInt32(start, KeyEntries + 8), b = BitConverter.ToUInt32(start, KeyEntries + 16 + 8);
            return a == 0 || b == 0 ? -1 : Math.Min(a, b) * 512;
        }

        /// <summary>Edition of the image on the key, from the ISO's application identifier, or null.</summary>
        public static string KeyEdition(byte[] start)
        {
            const int appId = 32768 + 574;   // primary volume descriptor, application identifier
            if (start.Length < appId + 128) return null;
            string app = Encoding.ASCII.GetString(start, appId, 128).ToUpperInvariant();
            return app.Contains("(BUSINESS)") ? "business" : app.Contains("(PERSONAL)") ? "personal" : null;
        }

        /// <summary>Version of the image on the key, from the ISO's application identifier, or null on images built before it was written there.</summary>
        public static string KeyVersion(byte[] start)
        {
            const int appId = 32768 + 574;
            if (start.Length < appId + 128) return null;
            string app = Encoding.ASCII.GetString(start, appId, 128).Trim('\0', ' ');
            int i = app.IndexOf(") v", StringComparison.OrdinalIgnoreCase);
            return i < 0 ? null : app.Substring(i + 2).ToLowerInvariant();
        }

        /// <summary>True when the image and its settings area end before the key's own partitions.</summary>
        public static bool FitsBefore(long imageLength, long dataStart)
        {
            return BlobOffset(imageLength) + BlobArea <= dataStart;
        }

        /// <summary>Puts back the key's partition entries (taken from <paramref name="oldStart"/>)
        /// into the sector 0 the new image just wrote. Returns false if they did not stick.</summary>
        public static bool RestoreKeyPartitions(Stream target, byte[] oldStart)
        {
            var s0 = new byte[512];
            target.Position = 0;
            if (target.Read(s0, 0, 512) != 512) return false;
            Buffer.BlockCopy(oldStart, KeyEntries, s0, KeyEntries, KeyEntriesLength);
            target.Position = 0;
            target.Write(s0, 0, 512);
            target.Flush();
            var back = new byte[512];
            target.Position = 0;
            return target.Read(back, 0, 512) == 512 && KeyDataStart(back) == KeyDataStart(oldStart);
        }

        /// <summary>Reads the target back and compares it with the expected checksum and the block written.</summary>
        public static bool Verify(Stream target, long imageLength, string expectedSha, byte[] blob, Action<long, long> progress)
        {
            using (var sha = SHA256.Create())
            {
                var buf = new byte[Chunk];
                long done = 0;
                target.Position = 0;
                while (done < imageLength)
                {
                    // Reads in multiples of the sector size; only the useful part is hashed.
                    int want = (int)Math.Min(buf.Length, (imageLength - done + 4095) / 4096 * 4096);
                    int n = 0, r;
                    while (n < want && (r = target.Read(buf, n, want - n)) > 0) n += r;
                    if (n == 0) return false;
                    int useful = (int)Math.Min(n, imageLength - done);
                    sha.TransformBlock(buf, 0, useful, null, 0);
                    done += useful;
                    if (progress != null) progress(done, imageLength);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                if (Hex(sha.Hash) != expectedSha) return false;

                byte[] expected = blob ?? new byte[BlobArea];
                var back = new byte[BlobArea];
                target.Position = BlobOffset(imageLength);
                int got = 0, x;
                while (got < back.Length && (x = target.Read(back, got, back.Length - got)) > 0) got += x;
                if (got != back.Length) return false;
                for (int i = 0; i < back.Length; i++) if (back[i] != expected[i]) return false;
                return true;
            }
        }
    }
}
