using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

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

        public Task<ResticResult> RunAsync(string arguments, int timeoutMs = 120000)
        {
            var env = new Dictionary<string, string>
            {
                ["RESTIC_REPOSITORY"] = RepositoryUrl,
                ["RESTIC_PASSWORD"] = Credentials.RepoPassword,
                ["RESTIC_REST_USERNAME"] = Credentials.User,
                ["RESTIC_REST_PASSWORD"] = Credentials.ServerPassword,
            };
            return Task.Run(() => Run(arguments, env, timeoutMs));
        }

        private static ResticResult Run(string arguments, Dictionary<string, string> env, int timeoutMs)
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
            // 사용자 PC에 이미 있을지 모르는 restic 환경 변수가 섞이지 않게 지운다
            foreach (string k in new[] { "RESTIC_PASSWORD_FILE", "RESTIC_PASSWORD_COMMAND", "RESTIC_REPOSITORY_FILE", "RESTIC_FROM_REPOSITORY" })
                psi.EnvironmentVariables.Remove(k);
            foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            using (Process p = Process.Start(psi))
            {
                p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (stdout) stdout.AppendLine(e.Data); };
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return new ResticResult { ExitCode = -1, StdOut = stdout.ToString(), StdErr = "timeout" };
                }
                p.WaitForExit(); // 비동기 출력 읽기가 끝날 때까지
                return new ResticResult { ExitCode = p.ExitCode, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
            }
        }
    }
}
