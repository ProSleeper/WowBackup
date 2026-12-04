using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace WowBackup.Core
{
    /// <summary>등록한 _forever_ 폴더의 상태</summary>
    public sealed class WowFolderInfo
    {
        public string Path;
        public bool Exists;
        /// <summary>WTF, Interface, .flavor.info, Wow*.exe 중 하나라도 있으면 게임 폴더로 본다</summary>
        public bool LooksLikeGame;
        public int AddOnCount;
        public int AccountCount;
        public int CharacterCount;
    }

    /// <summary>
    /// WoW Forever(_forever_) 폴더 찾기·확인. 대상은 _forever_ 하나뿐이다.
    /// Finds and inspects the WoW Forever (_forever_) folder.
    /// </summary>
    public static class WowLocator
    {
        public const string FlavorDir = "_forever_";

        // 드라이브마다 확인할 흔한 설치 위치 (PC방 포함)
        private static readonly string[] CommonRoots =
        {
            @"World of Warcraft",
            @"Program Files (x86)\World of Warcraft",
            @"Program Files\World of Warcraft",
            @"Games\World of Warcraft",
            @"Game\World of Warcraft",
            @"Games\Blizzard\World of Warcraft",
            @"Blizzard\World of Warcraft",
            @"Blizzard Games\World of Warcraft",
            @"Battle.net\World of Warcraft",
        };

        /// <summary>
        /// 사용자가 고른 폴더에서 _forever_ 폴더를 찾는다. _forever_ 자신 또는 그 안쪽을 골랐으면 위로,
        /// 설치 폴더(World of Warcraft)를 골랐으면 아래로 찾는다. 못 찾으면 null.
        /// </summary>
        public static string Normalize(string picked)
        {
            if (string.IsNullOrWhiteSpace(picked)) return null;
            try
            {
                string full = System.IO.Path.GetFullPath(picked.Trim());
                if (full.Length > 3) full = full.TrimEnd('\\', '/');
                var dir = new DirectoryInfo(full);
                if (!dir.Exists) return null;

                for (DirectoryInfo d = dir; d != null; d = d.Parent)
                    if (IsFlavorName(d.Name)) return d.FullName;

                string child = System.IO.Path.Combine(dir.FullName, FlavorDir);
                if (Directory.Exists(child)) return new DirectoryInfo(child).FullName;
            }
            catch
            {
                // 접근 권한 없음, 잘못된 경로 등
            }
            return null;
        }

        /// <summary>이 PC에서 _forever_ 폴더 후보를 모두 찾는다 (레지스트리 → 흔한 설치 위치 순).</summary>
        public static List<string> FindCandidates()
        {
            var roots = new List<string>();
            foreach (string p in RegistryPaths())
            {
                roots.Add(p);
                try
                {
                    string parent = System.IO.Path.GetDirectoryName(p.TrimEnd('\\', '/'));
                    if (!string.IsNullOrEmpty(parent)) roots.Add(parent);
                }
                catch { }
            }

            foreach (DriveInfo drive in SafeFixedDrives())
                foreach (string rel in CommonRoots)
                    roots.Add(System.IO.Path.Combine(drive.RootDirectory.FullName, rel));

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots)
            {
                string forever = Normalize(root);
                if (forever != null && seen.Add(forever) && Inspect(forever).LooksLikeGame)
                    result.Add(forever);
            }
            return result;
        }

        public static WowFolderInfo Inspect(string forever)
        {
            var info = new WowFolderInfo { Path = forever };
            if (string.IsNullOrEmpty(forever)) return info;
            try
            {
                if (!Directory.Exists(forever)) return info;
                info.Exists = true;

                string wtf = System.IO.Path.Combine(forever, "WTF");
                string iface = System.IO.Path.Combine(forever, "Interface");
                string addons = System.IO.Path.Combine(iface, "AddOns");

                info.LooksLikeGame = Directory.Exists(wtf) || Directory.Exists(iface)
                    || File.Exists(System.IO.Path.Combine(forever, ".flavor.info"))
                    || Directory.GetFiles(forever, "Wow*.exe").Length > 0;

                if (Directory.Exists(addons))
                    info.AddOnCount = Directory.GetDirectories(addons).Length;

                string accounts = System.IO.Path.Combine(wtf, "Account");
                if (Directory.Exists(accounts))
                {
                    foreach (string account in Directory.GetDirectories(accounts))
                    {
                        if (IsSavedVariables(account)) continue;
                        info.AccountCount++;
                        // WTF\Account\<계정>\<서버>\<캐릭터>
                        foreach (string realm in Directory.GetDirectories(account))
                        {
                            if (IsSavedVariables(realm)) continue;
                            info.CharacterCount += Directory.GetDirectories(realm).Length;
                        }
                    }
                }
            }
            catch
            {
                // 읽다가 권한 문제가 생기면 여기까지 센 값으로 보여 준다
            }
            return info;
        }

        private static bool IsFlavorName(string name) =>
            string.Equals(name, FlavorDir, StringComparison.OrdinalIgnoreCase);

        private static bool IsSavedVariables(string path) =>
            string.Equals(System.IO.Path.GetFileName(path), "SavedVariables", StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<DriveInfo> SafeFixedDrives()
        {
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { return Enumerable.Empty<DriveInfo>(); }
            return drives.Where(d =>
            {
                try { return d.DriveType == DriveType.Fixed && d.IsReady; }
                catch { return false; }
            }).ToList();
        }

        /// <summary>Blizzard 레지스트리 키와 프로그램 제거 목록에 적힌 WoW 설치 경로</summary>
        private static List<string> RegistryPaths()
        {
            var paths = new List<string>();
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    {
                        using (RegistryKey k = hklm.OpenSubKey(@"SOFTWARE\Blizzard Entertainment\World of Warcraft"))
                        {
                            if (k != null)
                                foreach (string name in new[] { "InstallPath", "GamePath" })
                                    if (k.GetValue(name) is string s && s.Length > 0)
                                        paths.Add(File.Exists(s) ? System.IO.Path.GetDirectoryName(s) : s);
                        }

                        using (RegistryKey u = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (u == null) continue;
                            foreach (string sub in u.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey e = u.OpenSubKey(sub))
                                    {
                                        if (e?.GetValue("DisplayName") is string dn
                                            && dn.IndexOf("World of Warcraft", StringComparison.OrdinalIgnoreCase) >= 0
                                            && e.GetValue("InstallLocation") is string loc && loc.Length > 0)
                                            paths.Add(loc);
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                }
                catch
                {
                    // 레지스트리를 읽을 수 없는 환경이면 흔한 설치 위치만 확인
                }
            }
            return paths;
        }
    }
}
