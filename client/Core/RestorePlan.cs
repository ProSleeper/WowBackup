using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WowBackup.Core
{
    /// <summary>
    /// 스냅샷 안에 무엇이 있는지 (restic ls 결과를 정리한 것).
    /// 백업은 _forever_를 작업 폴더로 상대 경로로 했으므로 스냅샷 안의 경로는 /Interface/AddOns/..., /WTF/... 이다.
    /// What a snapshot contains. Paths inside a snapshot are relative to _forever_ (/Interface/AddOns/..., /WTF/...).
    /// </summary>
    public sealed class SnapshotContents
    {
        public List<string> AddOns { get; } = new List<string>();          // 애드온 폴더 이름
        public List<string> WtfRootItems { get; } = new List<string>();    // WTF 바로 아래 (Config.wtf 등, Account 제외) — _forever_ 기준 상대 경로
        public List<WtfAccount> Accounts { get; } = new List<WtfAccount>();

        public bool IsEmpty => AddOns.Count == 0 && WtfRootItems.Count == 0 && Accounts.Count == 0;

        /// <summary>restic ls 노드(경로, 종류)들로 만든다. 경로는 "/WTF/Account/..." 형태.</summary>
        public static SnapshotContents From(IEnumerable<KeyValuePair<string, bool>> nodes)
        {
            var c = new SnapshotContents();
            var accounts = new Dictionary<string, WtfAccount>(StringComparer.OrdinalIgnoreCase);
            var realms = new Dictionary<string, WtfRealm>(StringComparer.OrdinalIgnoreCase);

            // 얕은 것부터 처리해야 계정 → 서버 → 캐릭터 순으로 만들어진다
            foreach (var node in nodes.OrderBy(n => n.Key.Count(ch => ch == '/')).ThenBy(n => n.Key, StringComparer.OrdinalIgnoreCase))
            {
                string[] seg = node.Key.Trim('/').Split('/');
                bool isDir = node.Value;

                if (seg.Length == 3 && Eq(seg[0], "Interface") && Eq(seg[1], "AddOns"))
                {
                    if (isDir) c.AddOns.Add(seg[2]);
                    continue;
                }
                if (seg.Length < 2 || !Eq(seg[0], "WTF")) continue;

                if (seg.Length == 2)
                {
                    if (!(isDir && Eq(seg[1], "Account"))) c.WtfRootItems.Add(Rel(seg));
                }
                else if (Eq(seg[1], "Account"))
                {
                    if (seg.Length == 3)
                    {
                        if (isDir) { var a = new WtfAccount { Name = seg[2] }; accounts[seg[2]] = a; c.Accounts.Add(a); }
                        else c.WtfRootItems.Add(Rel(seg));   // Account 바로 아래 파일 (드묾)
                    }
                    else if (accounts.TryGetValue(seg[2], out WtfAccount acc))
                    {
                        if (seg.Length == 4)
                        {
                            if (isDir && !Eq(seg[3], "SavedVariables"))
                            {
                                var r = new WtfRealm { Name = seg[3] };
                                realms[seg[2] + "/" + seg[3]] = r;
                                acc.Realms.Add(r);
                            }
                            else acc.CommonItems.Add(Rel(seg));   // 계정 공용: SavedVariables, macros-cache.txt, bindings-cache.wtf ...
                        }
                        else if (seg.Length == 5 && realms.TryGetValue(seg[2] + "/" + seg[3], out WtfRealm realm))
                        {
                            if (isDir) realm.Characters.Add(seg[4]);
                            else acc.CommonItems.Add(Rel(seg));   // 서버 폴더 바로 아래 파일 (드묾) → 계정 공용에 포함
                        }
                    }
                }
            }
            return c;
        }

        private static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private static string Rel(string[] seg) => string.Join("\\", seg);

        public static string AddOnRel(string folder) => @"Interface\AddOns\" + folder;
        public static string AccountRel(string account) => @"WTF\Account\" + account;
        public static string CharacterRel(string account, string realm, string character) => $@"WTF\Account\{account}\{realm}\{character}";
    }

    public sealed class WtfAccount
    {
        public string Name { get; set; }
        public List<string> CommonItems { get; } = new List<string>();
        public List<WtfRealm> Realms { get; } = new List<WtfRealm>();
    }

    public sealed class WtfRealm
    {
        public string Name { get; set; }
        public List<string> Characters { get; } = new List<string>();
    }

    /// <summary>
    /// 복원한 파일을 실제 폴더에 넣는다. restic은 먼저 _forever_\.wowbackup-restore\new 에 풀고,
    /// 여기서 항목(애드온 폴더, 캐릭터 폴더, 파일)마다 기존 것을 old로 옮긴 뒤 new의 것을 제자리로 옮긴다.
    /// 중간에 실패하면 거꾸로 되돌린다. 같은 드라이브 안의 이동이라 빠르고, 반쯤 덮어쓴 상태가 남지 않는다.
    /// Swaps restored items into place item by item, with rollback on failure.
    /// </summary>
    public static class RestoreApplier
    {
        public const string WorkDirName = ".wowbackup-restore";

        public static string WorkDir(string forever) => Path.Combine(forever, WorkDirName);
        public static string NewDir(string forever) => Path.Combine(WorkDir(forever), "new");
        public static string OldDir(string forever) => Path.Combine(WorkDir(forever), "old");

        /// <summary>
        /// 작업 폴더를 비운다. 지난번 복원이 중간에 끊겨 old에 원래 파일이 남아 있으면 지우지 않고 그 경로를 돌려준다(null이면 준비 완료).
        /// </summary>
        public static string Prepare(string forever)
        {
            string old = OldDir(forever);
            if (HasFiles(old)) return old;
            ForceDelete(WorkDir(forever));
            Directory.CreateDirectory(NewDir(forever));
            return null;
        }

        /// <summary>
        /// 작업 폴더 정리. 성공했으면 old(교체 전 원본, 복원 전 백업에 들어 있음)까지 지우고,
        /// 실패했으면 old가 비어 있을 때만 지운다 (되돌리지 못한 원본을 잃지 않게).
        /// </summary>
        public static void Cleanup(string forever, bool succeeded)
        {
            try
            {
                string old = OldDir(forever);
                if (!succeeded && HasFiles(old))
                {
                    ForceDelete(NewDir(forever));
                    return;
                }
                ForceDelete(WorkDir(forever));
            }
            catch { /* 다음 복원 때 다시 지운다 */ }
        }

        /// <summary>
        /// items: (백업 안 경로 = new에 풀린 경로, 이 PC에 넣을 경로) 쌍. 둘 다 _forever_ 기준 상대 경로이고,
        /// 8단계 계정·캐릭터 연결을 하면 둘이 다르다. 넣을 경로는 서로 겹치면 안 된다(창에서 미리 확인).
        /// deletes: 지울 항목(백업에 없는 애드온) → old로 옮김.
        /// 돌려주는 값: (교체한 수, 지운 수). 실패하면 되돌리고 예외를 다시 던진다.
        /// </summary>
        public static (int replaced, int deleted) Apply(string forever, IEnumerable<KeyValuePair<string, string>> items, IEnumerable<string> deletes)
        {
            string newRoot = NewDir(forever), oldRoot = OldDir(forever);
            var done = new List<(string srcRel, string dstRel, bool hadOld, bool placed)>();
            int replaced = 0, deleted = 0;
            try
            {
                foreach (var item in items)
                {
                    string src = Path.Combine(newRoot, item.Key);
                    if (!Exists(src)) continue;
                    string dst = Path.Combine(forever, item.Value);
                    bool hadOld = Exists(dst);
                    if (hadOld) MoveTo(dst, Path.Combine(oldRoot, item.Value));
                    done.Add((item.Key, item.Value, hadOld, false));
                    MoveTo(src, dst);
                    done[done.Count - 1] = (item.Key, item.Value, hadOld, true);
                    replaced++;
                }
                foreach (string rel in deletes)
                {
                    string dst = Path.Combine(forever, rel);
                    if (!Exists(dst)) continue;
                    MoveTo(dst, Path.Combine(oldRoot, rel));
                    done.Add((rel, rel, true, false));
                    deleted++;
                }
                return (replaced, deleted);
            }
            catch
            {
                bool allBack = true;
                for (int i = done.Count - 1; i >= 0; i--)
                {
                    var (srcRel, dstRel, hadOld, placed) = done[i];
                    string dst = Path.Combine(forever, dstRel);
                    try
                    {
                        if (placed && Exists(dst)) MoveTo(dst, Path.Combine(newRoot, srcRel));
                        if (hadOld) MoveTo(Path.Combine(oldRoot, dstRel), dst);
                    }
                    catch { allBack = false; /* 되돌리지 못한 것은 old에 남는다 → Prepare가 다음 복원을 막고 경로를 알려 준다 */ }
                }
                if (allBack) { try { ForceDelete(oldRoot); } catch { } }   // 다 되돌렸으면 old에 남은 빈 폴더도 지운다
                throw;
            }
        }

        private static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);

        /// <summary>old 안에 파일이 하나라도 있으면 true (빈 폴더만 남은 것은 지켜야 할 원본이 아님)</summary>
        private static bool HasFiles(string dir) =>
            Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();

        private static void MoveTo(string src, string dst)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            if (Directory.Exists(src)) Directory.Move(src, dst);
            else File.Move(src, dst);
        }

        /// <summary>읽기 전용 속성이 있어도 지운다.</summary>
        public static void ForceDelete(string path)
        {
            if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); return; }
            if (!Directory.Exists(path)) return;
            foreach (string f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(path, true);
        }

        /// <summary>restic --include 패턴: 앞에 / 를 붙이고, 글롭 문자는 [ ]로 감싸 글자 그대로 맞춘다.</summary>
        public static string IncludePattern(string rel)
        {
            var sb = new StringBuilder("/");
            foreach (char ch in rel.Replace('\\', '/'))
            {
                // Go filepath.Match 규칙: 클래스 밖의 ] 는 그대로 글자, * ? [ 만 [x]로 감싼다 (윈도우는 \ 이스케이프가 없음)
                if (ch == '*' || ch == '?' || ch == '[') sb.Append('[').Append(ch).Append(']');
                else sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
