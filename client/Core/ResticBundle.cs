using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace WowBackup.Core
{
    /// <summary>
    /// exe 안에 들어 있는 restic(gzip)을 임시 폴더에 풀고 해시를 확인한다.
    /// Extracts the embedded restic (gzip) to the temp folder and verifies its SHA256.
    /// </summary>
    public static class ResticBundle
    {
        public static string ExePath { get; private set; }
        public static string Version { get; private set; }

        /// <summary>풀어 둔 restic이 있고 해시가 맞으면 그대로 쓰고, 아니면 새로 푼다. 실패하면 예외.</summary>
        public static void Prepare()
        {
            Assembly asm = typeof(ResticBundle).Assembly;
            string expected = ReadText(asm, "restic.sha256").Trim().ToLowerInvariant();
            if (expected.Length != 64) throw new InvalidDataException("restic.sha256 resource is invalid");

            string dir = Path.Combine(Path.GetTempPath(), "WowBackup");
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, "restic-" + expected.Substring(0, 12) + ".exe");

            if (!(File.Exists(target) && Sha256(target) == expected))
            {
                string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (Stream src = asm.GetManifestResourceStream("restic.exe.gz"))
                    {
                        if (src == null) throw new FileNotFoundException("restic.exe.gz resource is missing");
                        using (var gz = new GZipStream(src, CompressionMode.Decompress))
                        using (FileStream dst = File.Create(tmp))
                            gz.CopyTo(dst);
                    }
                    string actual = Sha256(tmp);
                    if (actual != expected) throw new InvalidDataException("restic hash mismatch: " + actual);
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(tmp, target);
                }
                finally
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
            }

            ExePath = target;
            // "restic 0.20.0 compiled with go1.x on windows/amd64"
            string output = Run("version", 20000).Trim();
            string[] parts = output.Split(' ');
            Version = parts.Length >= 2 && parts[0] == "restic" ? parts[1] : ReadText(asm, "restic.version").Trim();
        }

        /// <summary>restic을 실행하고 표준 출력을 돌려준다. 종료 코드가 0이 아니면 예외.</summary>
        public static string Run(string arguments, int timeoutMs)
        {
            if (ExePath == null) throw new InvalidOperationException("restic is not prepared");
            var psi = new ProcessStartInfo(ExePath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using (Process p = Process.Start(psi))
            {
                var stderr = new StringBuilder();
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string stdout = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    throw new TimeoutException("restic " + arguments + " timed out");
                }
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new InvalidOperationException("restic exit " + p.ExitCode + ": " + stderr.ToString().Trim());
                return stdout;
            }
        }

        private static string ReadText(Assembly asm, string name)
        {
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) throw new FileNotFoundException(name + " resource is missing");
                using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        private static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream f = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(f);
                var sb = new StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
