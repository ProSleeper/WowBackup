using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace WowBackup.Core
{
    public sealed class ResticResult
    {
        public int ExitCode;
        public string StdOut;
        public string StdErr;
    }

    public enum RepoState
    {
        Ok,            // 연결됨, 저장소 있음
        NotFound,      // 연결됐지만 저장소가 아직 없음 → 만들기 필요
        WrongPassword, // 저장소 비밀번호 틀림
        Unauthorized,  // 서버 로그인 실패 (401)
        Unreachable,   // 서버에 닿지 않음
        Locked,        // 다른 작업이 저장소를 잠그고 있음 (restic 종료 코드 11)
        Error,         // 그 밖의 오류
    }

    public sealed class RepoCheck
    {
        public RepoState State;
        public string Detail;   // 오류일 때 restic이 남긴 마지막 줄
    }

    /// <summary>
    /// rest-server 저장소에 restic을 실행한다. 비밀번호는 명령줄이 아니라 환경 변수로 넘긴다.
    /// Runs restic against the rest-server repository; secrets go through environment variables.
    /// </summary>
    public sealed class ResticRepo
    {
        // restic 0.17+ 종료 코드
        private const int ExitRepoNotFound = 10;
        private const int ExitWrongPassword = 12;

        public string ServerUrl { get; }
        public Credentials Credentials { get; }

        public ResticRepo(string serverUrl, Credentials credentials)
        {
            ServerUrl = serverUrl;
            Credentials = credentials;
        }

        /// <summary>저장소 주소: rest:{서버 주소}/{사용자 이름}/ (rest-server --private-repos와 맞춤)</summary>
        public string RepositoryUrl => "rest:" + ServerUrl.TrimEnd('/') + "/" + Credentials.User + "/";

        public static bool IsValidServerUrl(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out Uri u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)
            && string.IsNullOrEmpty(u.UserInfo);

        public static bool IsValidUser(string user) => !string.IsNullOrEmpty(user) && Regex.IsMatch(user, "^[A-Za-z0-9._-]{1,32}$");

        /// <summary>
        /// 먼저 HTTP로 서버를 직접 확인한 뒤(빠름), 저장소가 있을 때만 restic으로 비밀번호를 확인한다.
        /// restic은 서버에 닿지 않으면 수 분 동안 재시도하므로 항상 이 확인을 먼저 한다.
        /// </summary>
        public async Task<RepoCheck> CheckAsync()
        {
            RepoCheck probe = await ProbeAsync();
            if (probe.State != RepoState.Ok) return probe;
            return Classify(await RunAsync("cat config", 60000));
        }

        public async Task<RepoCheck> InitAsync()
        {
            RepoCheck probe = await ProbeAsync();
            if (probe.State == RepoState.Ok) return await CheckAsync();   // 이미 있음
            if (probe.State != RepoState.NotFound) return probe;
            ResticResult r = await RunAsync("init", 60000);
            if (r.ExitCode == 0) return new RepoCheck { State = RepoState.Ok };
            return Classify(r);
        }

        /// <summary>rest-server에 HEAD {서버}/{사용자}/config 요청: 200 있음, 404 없음, 401/403 로그인 실패.</summary>
        public Task<RepoCheck> ProbeAsync() => Task.Run(() =>
        {
            string url = ServerUrl.TrimEnd('/') + "/" + Credentials.User + "/config";
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "HEAD";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            req.AllowAutoRedirect = false;
            req.Headers[HttpRequestHeader.Authorization] = "Basic " +
                Convert.ToBase64String(Encoding.UTF8.GetBytes(Credentials.User + ":" + Credentials.ServerPassword));
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                    return (int)resp.StatusCode == 200
                        ? new RepoCheck { State = RepoState.Ok }
                        : new RepoCheck { State = RepoState.Error, Detail = "HTTP " + (int)resp.StatusCode };
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse resp)
            {
                int code = (int)resp.StatusCode;
                resp.Dispose();
                if (code == 404) return new RepoCheck { State = RepoState.NotFound };
                if (code == 401 || code == 403) return new RepoCheck { State = RepoState.Unauthorized };
                return new RepoCheck { State = RepoState.Error, Detail = "HTTP " + code };
            }
            catch (WebException ex)
            {
                return new RepoCheck { State = RepoState.Unreachable, Detail = ex.Message };
            }
        });

        private static RepoCheck Classify(ResticResult r)
        {
            string err = r.StdErr ?? "";
            if (r.ExitCode == 0) return new RepoCheck { State = RepoState.Ok };
            if (r.ExitCode == ExitWrongPassword) return new RepoCheck { State = RepoState.WrongPassword };
            if (Regex.IsMatch(err, @"\b401\b|Unauthorized", RegexOptions.IgnoreCase)) return new RepoCheck { State = RepoState.Unauthorized };
            if (r.ExitCode == ExitRepoNotFound) return new RepoCheck { State = RepoState.NotFound };
            if (Regex.IsMatch(err, @"connection refused|actively refused|no such host|dial tcp|timeout|i/o timeout|certificate|tls:|EOF", RegexOptions.IgnoreCase))
                return new RepoCheck { State = RepoState.Unreachable, Detail = LastLine(err) };
            return new RepoCheck { State = RepoState.Error, Detail = LastLine(err) };
        }

        private static string LastLine(string s)
        {
            string[] lines = s.Trim().Split('\n');
            return lines.Length == 0 ? "" : lines[lines.Length - 1].Trim();
        }

        // ================= 백업 (5단계) =================

        /// <summary>
        /// _forever_ 폴더에서 Interface\AddOns와 WTF를 백업한다. 진행 상황은 progress로 알리고, ct로 취소하면
        /// restic을 끝내고 남은 잠금을 정리한다. 시작 전에 HTTP로 서버·저장소를 먼저 확인한다.
        /// </summary>
        public async Task<BackupResult> BackupAsync(string foreverPath, IEnumerable<string> tags,
            IProgress<BackupProgress> progress, CancellationToken ct)
        {
            RepoCheck probe = await ProbeAsync();
            if (probe.State != RepoState.Ok) return new BackupResult { Check = probe };

            var args = new StringBuilder("backup --json");
            foreach (string tag in tags) args.Append(" --tag ").Append(QuoteArg(tag.Replace(",", " ")));
            foreach (string rel in BackupTargets.RelativePaths)
                if (System.IO.Directory.Exists(System.IO.Path.Combine(foreverPath, rel))) args.Append(' ').Append(QuoteArg(rel));

            var result = new BackupResult();
            ResticResult r = await Task.Run(() => Run(args.ToString(), Env(), foreverPath, int.MaxValue, line =>
            {
                Dictionary<string, object> msg = ParseJson(line);
                if (msg == null || !msg.TryGetValue("message_type", out object type)) return;
                switch (type as string)
                {
                    case "status":
                        progress?.Report(new BackupProgress
                        {
                            Percent = Num(msg, "percent_done"),
                            FilesDone = (long)Num(msg, "files_done"),
                            TotalFiles = (long)Num(msg, "total_files"),
                            BytesDone = (long)Num(msg, "bytes_done"),
                            TotalBytes = (long)Num(msg, "total_bytes"),
                        });
                        break;
                    case "summary":
                        result.SnapshotId = msg.TryGetValue("snapshot_id", out object id) ? id as string : null;
                        result.FilesNew = (long)Num(msg, "files_new");
                        result.FilesChanged = (long)Num(msg, "files_changed");
                        result.FilesUnmodified = (long)Num(msg, "files_unmodified");
                        result.BytesUploaded = (long)Num(msg, "data_added_packed");
                        result.BytesTotal = (long)Num(msg, "total_bytes_processed");
                        result.Seconds = Num(msg, "total_duration");
                        break;
                    case "error":
                        result.FileErrors++;
                        break;
                }
            }, ct));

            if (r.ExitCode == ExitCancelled)
            {
                result.Cancelled = true;
                // 강제로 끝낸 restic이 남긴 잠금 정리 (죽은 프로세스의 잠금만 지움). 바로 하면 안 지워지는 경우가 있어 잠깐 기다린다.
                await Task.Delay(1500);
                await RunAsync("unlock", 60000);
                return result;
            }
            // 0 = 완료, 3 = 스냅샷은 만들었지만 일부 파일을 읽지 못함
            if ((r.ExitCode == 0 || r.ExitCode == 3) && result.SnapshotId != null)
            {
                result.Check = new RepoCheck { State = RepoState.Ok };
                return result;
            }
            result.Check = Classify(r);
            if (result.Check.State == RepoState.Ok) result.Check = new RepoCheck { State = RepoState.Error, Detail = LastLine(r.StdErr) };
            return result;
        }

        // ================= 백업 목록·삭제·자동 정리 (6단계) =================

        public const int KeepLast = 30;
        public const string AppTag = "wowbackup";
        public const string MemoTagPrefix = "memo:";
        private const int ExitLocked = 11;

        /// <summary>이 앱이 만든 스냅샷(태그 wowbackup)을 최신순으로 가져온다.</summary>
        public async Task<SnapshotListResult> ListSnapshotsAsync()
        {
            RepoCheck probe = await ProbeAsync();
            if (probe.State != RepoState.Ok) return new SnapshotListResult { Check = probe };

            ResticResult r = await RunAsync("snapshots --json --no-lock --tag " + AppTag, 120000);
            if (r.ExitCode != 0) return new SnapshotListResult { Check = ErrorOf(r) };

            var list = new List<SnapshotInfo>();
            try
            {
                if (Json.DeserializeObject(r.StdOut.Trim()) is object[] items)
                    foreach (object item in items)
                        if (item is Dictionary<string, object> d) list.Add(SnapshotInfo.From(d));
            }
            catch (Exception ex)
            {
                return new SnapshotListResult { Check = new RepoCheck { State = RepoState.Error, Detail = ex.Message } };
            }
            list.Sort((a, b) => b.Time.CompareTo(a.Time));
            return new SnapshotListResult { Check = new RepoCheck { State = RepoState.Ok }, Snapshots = list };
        }

        /// <summary>자동 정리 대상: 최신 30개 밖이면서 메모가 없는 스냅샷.</summary>
        public static List<SnapshotInfo> RetentionCandidates(List<SnapshotInfo> newestFirst) =>
            newestFirst.Skip(KeepLast).Where(s => string.IsNullOrEmpty(s.Memo)).ToList();

        /// <summary>
        /// 스냅샷을 지우고 서버 공간도 정리한다(forget --prune). forget은 배타 잠금이 필요하므로
        /// 먼저 restic unlock으로 끝난 작업의 잠금을 지운다. 그래도 잠겨 있으면 Locked.
        /// </summary>
        public async Task<RepoCheck> ForgetAsync(IEnumerable<string> snapshotIds)
        {
            var ids = snapshotIds.ToList();
            if (ids.Count == 0) return new RepoCheck { State = RepoState.Ok };
            RepoCheck probe = await ProbeAsync();
            if (probe.State != RepoState.Ok) return probe;

            await RunAsync("unlock", 60000);
            var args = new StringBuilder("forget --prune");
            foreach (string id in ids) args.Append(' ').Append(QuoteArg(id));
            ResticResult r = await RunAsync(args.ToString(), 30 * 60 * 1000);
            if (r.ExitCode == 0) return new RepoCheck { State = RepoState.Ok };
            if (r.ExitCode == ExitLocked) return new RepoCheck { State = RepoState.Locked, Detail = LockOwner(r.StdErr) };
            return ErrorOf(r);
        }

        private static RepoCheck ErrorOf(ResticResult r)
        {
            RepoCheck c = Classify(r);
            return c.State == RepoState.Ok ? new RepoCheck { State = RepoState.Error, Detail = LastLine(r.StdErr) } : c;
        }

        /// <summary>"repository is already locked ... by PID 123 on HOST by USER" 에서 "HOST, PID 123" 정도만 뽑는다.</summary>
        private static string LockOwner(string stderr)
        {
            Match m = Regex.Match(stderr ?? "", @"PID (\d+) on (\S+)");
            return m.Success ? m.Groups[2].Value + ", PID " + m.Groups[1].Value : LastLine(stderr ?? "");
        }

        // ================= 복원 (7단계) =================

        public const string PreRestoreTag = "pre-restore";

        /// <summary>
        /// 스냅샷 안의 애드온 폴더(바로 아래만)와 WTF 구조(전체)를 읽는다. 파일 내용은 받지 않는다.
        /// </summary>
        public async Task<SnapshotContentsResult> ListContentsAsync(string snapshotId)
        {
            RepoCheck probe = await ProbeAsync();
            if (probe.State != RepoState.Ok) return new SnapshotContentsResult { Check = probe };

            var nodes = new List<KeyValuePair<string, bool>>();
            foreach (string args in new[]
            {
                "ls --json --no-lock " + QuoteArg(snapshotId) + " /Interface/AddOns",
                "ls --json --no-lock " + QuoteArg(snapshotId) + " /WTF --recursive",
            })
            {
                ResticResult r = await RunAsync(args, 10 * 60 * 1000);
                if (r.ExitCode != 0) return new SnapshotContentsResult { Check = ErrorOf(r) };
                foreach (string line in r.StdOut.Split('\n'))
                {
                    Dictionary<string, object> n = ParseJson(line.Trim());
                    if (n == null || !(n.TryGetValue("struct_type", out object st) && st as string == "node")) continue;
                    if (n.TryGetValue("path", out object p) && p is string path)
                        nodes.Add(new KeyValuePair<string, bool>(path, n.TryGetValue("type", out object t) && t as string == "dir"));
                }
            }
            return new SnapshotContentsResult { Check = new RepoCheck { State = RepoState.Ok }, Contents = SnapshotContents.From(nodes) };
        }

        /// <summary>
        /// 고른 항목만 targetDir에 푼다 (restore --include-file). 진행 상황은 progress로, ct로 취소하면 restic을 끝낸다.
        /// 고른 항목이 많아도 명령줄 길이 제한에 걸리지 않게 패턴은 파일로 넘긴다.
        /// </summary>
        public async Task<RestoreResult> RestoreAsync(string snapshotId, IEnumerable<string> relItems, string targetDir,
            IProgress<BackupProgress> progress, CancellationToken ct)
        {
            RepoCheck probe = await ProbeAsync();
            if (probe.State != RepoState.Ok) return new RestoreResult { Check = probe };

            string includeFile = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(targetDir.TrimEnd('\\')), "include.txt");
            System.IO.File.WriteAllLines(includeFile, relItems.Select(RestoreApplier.IncludePattern), new UTF8Encoding(false));

            var result = new RestoreResult();
            string args = "restore --json " + QuoteArg(snapshotId) + " --target " + QuoteArg(targetDir) + " --include-file " + QuoteArg(includeFile);
            ResticResult r = await Task.Run(() => Run(args, Env(), null, int.MaxValue, line =>
            {
                Dictionary<string, object> msg = ParseJson(line);
                if (msg == null || !msg.TryGetValue("message_type", out object type)) return;
                switch (type as string)
                {
                    case "status":
                        progress?.Report(new BackupProgress
                        {
                            Percent = Num(msg, "percent_done"),
                            FilesDone = (long)Num(msg, "files_restored"),
                            TotalFiles = (long)Num(msg, "total_files"),
                            BytesDone = (long)Num(msg, "bytes_restored"),
                            TotalBytes = (long)Num(msg, "total_bytes"),
                        });
                        break;
                    case "summary":
                        result.Files = (long)Num(msg, "files_restored");
                        result.Bytes = (long)Num(msg, "bytes_restored");
                        break;
                    case "error":
                        result.FileErrors++;
                        break;
                }
            }, ct));

            if (r.ExitCode == ExitCancelled)
            {
                result.Cancelled = true;
                await Task.Delay(1500);
                await RunAsync("unlock", 60000);
                return result;
            }
            result.Check = r.ExitCode == 0 ? new RepoCheck { State = RepoState.Ok } : ErrorOf(r);
            return result;
        }

        // ================= restic 실행 =================

        private const int ExitCancelled = -2;

        private Dictionary<string, string> Env() => new Dictionary<string, string>
        {
            ["RESTIC_REPOSITORY"] = RepositoryUrl,
            ["RESTIC_PASSWORD"] = Credentials.RepoPassword,
            ["RESTIC_REST_USERNAME"] = Credentials.User,
            ["RESTIC_REST_PASSWORD"] = Credentials.ServerPassword,
            ["RESTIC_PROGRESS_FPS"] = "4",   // --json 진행 상황을 초당 4번
        };

        public Task<ResticResult> RunAsync(string arguments, int timeoutMs = 120000) =>
            Task.Run(() => Run(arguments, Env(), null, timeoutMs, null, CancellationToken.None));

        private static ResticResult Run(string arguments, Dictionary<string, string> env, string workDir, int timeoutMs,
            Action<string> onStdoutLine, CancellationToken ct)
        {
            if (ResticBundle.ExePath == null) throw new InvalidOperationException("restic is not prepared");
            var psi = new ProcessStartInfo(ResticBundle.ExePath, arguments + " --no-cache")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            if (workDir != null) psi.WorkingDirectory = workDir;
            // 사용자 PC에 이미 있을지 모르는 restic 환경 변수가 섞이지 않게 지운다
            foreach (string k in new[] { "RESTIC_PASSWORD_FILE", "RESTIC_PASSWORD_COMMAND", "RESTIC_REPOSITORY_FILE", "RESTIC_FROM_REPOSITORY" })
                psi.EnvironmentVariables.Remove(k);
            foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            using (Process p = Process.Start(psi))
            using (ct.Register(() => { try { if (!p.HasExited) p.Kill(); } catch { } }))
            {
                p.OutputDataReceived += (_, e) =>
                {
                    if (e.Data == null) return;
                    if (onStdoutLine != null) { try { onStdoutLine(e.Data); } catch { } }
                    else lock (stdout) stdout.AppendLine(e.Data);
                };
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return new ResticResult { ExitCode = -1, StdOut = stdout.ToString(), StdErr = "timeout" };
                }
                p.WaitForExit(); // 비동기 출력 읽기가 끝날 때까지
                if (ct.IsCancellationRequested) return new ResticResult { ExitCode = ExitCancelled, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
                return new ResticResult { ExitCode = p.ExitCode, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
            }
        }

        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private static Dictionary<string, object> ParseJson(string line)
        {
            if (string.IsNullOrEmpty(line) || line[0] != '{') return null;
            try { return Json.Deserialize<Dictionary<string, object>>(line); }
            catch { return null; }
        }

        private static double Num(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out object v) && v != null ? Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) : 0;

        /// <summary>Windows 명령줄 인수 따옴표 처리 (CommandLineToArgvW 규칙)</summary>
        public static string QuoteArg(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') { sb.Append('\\', backslashes * 2 + 1).Append('"'); backslashes = 0; continue; }
                sb.Append('\\', backslashes).Append(c);
                backslashes = 0;
            }
            sb.Append('\\', backslashes * 2).Append('"');
            return sb.ToString();
        }
    }

    public sealed class SnapshotListResult
    {
        public RepoCheck Check;
        public List<SnapshotInfo> Snapshots = new List<SnapshotInfo>();
    }

    public sealed class SnapshotInfo
    {
        public string Id { get; set; }
        public string ShortId { get; set; }
        public DateTimeOffset Time { get; set; }
        public string Host { get; set; }
        public List<string> Tags { get; set; } = new List<string>();
        public List<string> Paths { get; set; } = new List<string>();
        public string Memo { get; set; }          // memo: 태그의 내용
        public bool IsPreRestore { get; set; }    // 복원 직전 자동 백업 (7단계, 태그 pre-restore)
        public long Files { get; set; }
        public long Bytes { get; set; }

        public static SnapshotInfo From(Dictionary<string, object> d)
        {
            var s = new SnapshotInfo
            {
                Id = d.TryGetValue("id", out object id) ? id as string : "",
                ShortId = d.TryGetValue("short_id", out object sid) ? sid as string : "",
                Host = d.TryGetValue("hostname", out object h) ? h as string : "",
            };
            if (d.TryGetValue("time", out object t) && t is string ts &&
                DateTimeOffset.TryParse(ts, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTimeOffset time))
                s.Time = time;
            if (d.TryGetValue("tags", out object tags) && tags is object[] ta) s.Tags = ta.OfType<string>().ToList();
            if (d.TryGetValue("paths", out object paths) && paths is object[] pa) s.Paths = pa.OfType<string>().ToList();
            string memo = s.Tags.FirstOrDefault(x => x.StartsWith(ResticRepo.MemoTagPrefix, StringComparison.Ordinal));
            s.Memo = memo?.Substring(ResticRepo.MemoTagPrefix.Length);
            s.IsPreRestore = s.Tags.Contains("pre-restore");
            if (d.TryGetValue("summary", out object sum) && sum is Dictionary<string, object> sd)
            {
                s.Files = sd.TryGetValue("total_files_processed", out object f) ? Convert.ToInt64(f) : 0;
                s.Bytes = sd.TryGetValue("total_bytes_processed", out object b) ? Convert.ToInt64(b) : 0;
            }
            if (string.IsNullOrEmpty(s.ShortId) && s.Id?.Length >= 8) s.ShortId = s.Id.Substring(0, 8);
            return s;
        }
    }

    public sealed class SnapshotContentsResult
    {
        public RepoCheck Check;
        public SnapshotContents Contents;
    }

    public sealed class RestoreResult
    {
        public RepoCheck Check;
        public bool Cancelled;
        public long Files, Bytes;
        public int FileErrors;
    }

    public sealed class BackupProgress
    {
        public double Percent;
        public long FilesDone, TotalFiles, BytesDone, TotalBytes;
    }

    public sealed class BackupResult
    {
        public RepoCheck Check;        // Ok가 아니면 실패 (서버·저장소·restic 오류)
        public bool Cancelled;
        public string SnapshotId;
        public long FilesNew, FilesChanged, FilesUnmodified, BytesUploaded, BytesTotal;
        public double Seconds;
        public int FileErrors;         // 읽지 못한 파일 수 (restic 종료 코드 3)
    }
}
