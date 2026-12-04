using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WowBackup.Core
{
    public sealed class AddOnInfo
    {
        public string Folder { get; set; }
        public string Title { get; set; }      // ## Title (색 코드 제거)
        public string TitleKo { get; set; }    // ## Title-koKR
        public string Version { get; set; }    // ## Version
        public long Bytes { get; set; }
    }

    public sealed class RealmNode
    {
        public string Name { get; set; }
        public List<string> Characters { get; } = new List<string>();
    }

    public sealed class AccountNode
    {
        public string Name { get; set; }
        public int SavedVariablesCount { get; set; }   // 계정 공통 SavedVariables\*.lua 수
        public List<RealmNode> Realms { get; } = new List<RealmNode>();
    }

    /// <summary>백업 대상(AddOns + WTF) 훑어본 결과. Cache 폴더는 백업하지 않는다.</summary>
    public sealed class TargetScan
    {
        public List<AddOnInfo> AddOns { get; } = new List<AddOnInfo>();
        public List<AccountNode> Accounts { get; } = new List<AccountNode>();
        public long AddOnsBytes { get; set; }
        public int AddOnsFiles { get; set; }
        public long WtfBytes { get; set; }
        public int WtfFiles { get; set; }
    }

    /// <summary>
    /// 백업 범위: _forever_\Interface\AddOns 와 _forever_\WTF 전체 (Config.wtf 포함).
    /// Backup scope: everything under Interface\AddOns and WTF.
    /// </summary>
    public static class BackupTargets
    {
        public static readonly string[] RelativePaths = { @"Interface\AddOns", "WTF" };

        private static readonly Regex ColorCode = new Regex(@"\|c[0-9a-fA-F]{8}|\|r|\|T[^|]*\|t|\|A[^|]*\|a", RegexOptions.Compiled);

        public static TargetScan Scan(string forever)
        {
            var scan = new TargetScan();
            string addons = Path.Combine(forever, "Interface", "AddOns");
            string wtf = Path.Combine(forever, "WTF");

            if (Directory.Exists(addons))
            {
                foreach (string dir in SafeDirs(addons).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
                {
                    var info = ReadToc(dir);
                    Measure(dir, out long bytes, out int files);
                    info.Bytes = bytes;
                    scan.AddOns.Add(info);
                    scan.AddOnsBytes += bytes;
                    scan.AddOnsFiles += files;
                }
                // AddOns 바로 아래 파일(드묾)도 백업 대상
                foreach (string f in SafeFiles(addons)) { scan.AddOnsBytes += SafeLength(f); scan.AddOnsFiles++; }
            }

            if (Directory.Exists(wtf))
            {
                Measure(wtf, out long wb, out int wf);
                scan.WtfBytes = wb;
                scan.WtfFiles = wf;

                string accounts = Path.Combine(wtf, "Account");
                foreach (string acc in SafeDirs(accounts).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    if (IsSavedVariables(acc)) continue;
                    var node = new AccountNode { Name = Path.GetFileName(acc) };
                    string sv = Path.Combine(acc, "SavedVariables");
                    if (Directory.Exists(sv)) node.SavedVariablesCount = SafeFiles(sv).Count(f => f.EndsWith(".lua", StringComparison.OrdinalIgnoreCase));
                    foreach (string realm in SafeDirs(acc).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        if (IsSavedVariables(realm)) continue;
                        var r = new RealmNode { Name = Path.GetFileName(realm) };
                        r.Characters.AddRange(SafeDirs(realm).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
                        node.Realms.Add(r);
                    }
                    scan.Accounts.Add(node);
                }
            }
            return scan;
        }

        /// <summary>폴더 이름과 같은 .toc를 우선 읽고, 없으면 폴더 안의 아무 .toc나 읽는다.</summary>
        private static AddOnInfo ReadToc(string dir)
        {
            string folder = Path.GetFileName(dir);
            var info = new AddOnInfo { Folder = folder };
            string toc = Path.Combine(dir, folder + ".toc");
            if (!File.Exists(toc))
            {
                var tocs = SafeFiles(dir).Where(f => f.EndsWith(".toc", StringComparison.OrdinalIgnoreCase)).ToList();
                toc = tocs.FirstOrDefault(f => Path.GetFileName(f).StartsWith(folder, StringComparison.OrdinalIgnoreCase)) ?? tocs.FirstOrDefault();
            }
            if (toc == null) return info;

            try
            {
                int n = 0;
                foreach (string raw in File.ReadLines(toc, Encoding.UTF8))
                {
                    if (++n > 200) break;
                    string line = raw.Trim();
                    if (!line.StartsWith("##")) continue;
                    int colon = line.IndexOf(':');
                    if (colon < 0) continue;
                    string key = line.Substring(2, colon - 2).Trim();
                    string value = line.Substring(colon + 1).Trim();
                    if (key.Equals("Title", StringComparison.OrdinalIgnoreCase)) info.Title = Clean(value);
                    else if (key.Equals("Title-koKR", StringComparison.OrdinalIgnoreCase)) info.TitleKo = Clean(value);
                    else if (key.Equals("Version", StringComparison.OrdinalIgnoreCase)) info.Version = value;
                }
            }
            catch
            {
                // 읽을 수 없는 .toc는 폴더 이름만 표시
            }
            return info;
        }

        private static string Clean(string s) => ColorCode.Replace(s, "").Trim();

        private static void Measure(string dir, out long bytes, out int files)
        {
            bytes = 0; files = 0;
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                foreach (string f in SafeFiles(d)) { bytes += SafeLength(f); files++; }
                foreach (string sub in SafeDirs(d)) stack.Push(sub);
            }
        }

        private static bool IsSavedVariables(string path) =>
            string.Equals(Path.GetFileName(path), "SavedVariables", StringComparison.OrdinalIgnoreCase);

        private static string[] SafeDirs(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : new string[0]; }
            catch { return new string[0]; }
        }

        private static string[] SafeFiles(string dir)
        {
            try { return Directory.Exists(dir) ? Directory.GetFiles(dir) : new string[0]; }
            catch { return new string[0]; }
        }

        private static long SafeLength(string file)
        {
            try { return new FileInfo(file).Length; }
            catch { return 0; }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("0.#") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("0.##") + " GB";
        }
    }
}
