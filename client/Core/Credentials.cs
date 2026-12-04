using System;
using System.Security.Cryptography;
using System.Text;

namespace WowBackup.Core
{
    /// <summary>
    /// 사용자가 입력한 비밀번호 하나에서 두 가지 값을 만든다.
    ///  - 서버 비밀번호: rest-server 로그인(HTTP Basic)에 쓴다. 서버의 .htpasswd에는 이 값의 해시가 들어간다.
    ///  - 저장소 비밀번호: restic 저장소 암호화에 쓴다. 서버에는 절대 보내지 않는다.
    /// 서버 비밀번호가 새어도 저장소 비밀번호는 거꾸로 알아낼 수 없다.
    ///
    /// ⚠ 이 계산 방식(v1)을 바꾸면 기존 저장소를 열 수 없게 된다. 바꾸려면 새 버전 이름을 붙이고 옛 방식도 남길 것.
    /// One password → server password (HTTP Basic) + repository password (restic). Changing v1 breaks existing repos.
    /// </summary>
    public sealed class Credentials
    {
        public const int Iterations = 200_000;

        public string User { get; }
        public string ServerPassword { get; }
        public string RepoPassword { get; }

        private Credentials(string user, string serverPassword, string repoPassword)
        {
            User = user;
            ServerPassword = serverPassword;
            RepoPassword = repoPassword;
        }

        /// <summary>
        /// v1: master = PBKDF2-HMAC-SHA256(password, salt = "wow-backup/v1/" + 소문자 사용자 이름, 200000회, 32바이트)
        ///     server = base64url(HMAC-SHA256(master, "server")), repo = base64url(HMAC-SHA256(master, "repo"))
        /// </summary>
        public static Credentials Derive(string user, string password)
        {
            byte[] salt = Encoding.UTF8.GetBytes("wow-backup/v1/" + user.ToLowerInvariant());
            byte[] master;
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256))
                master = kdf.GetBytes(32);
            using (var hmac = new HMACSHA256(master))
            {
                string server = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes("server")));
                string repo = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes("repo")));
                Array.Clear(master, 0, master.Length);
                return new Credentials(user, server, repo);
            }
        }

        /// <summary>맥 서버 .htpasswd에 넣을 줄. rest-server가 읽는 {SHA} 형식.</summary>
        public string HtpasswdLine()
        {
            using (SHA1 sha = SHA1.Create())
                return User + ":{SHA}" + Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(ServerPassword)));
        }

        private static string Base64Url(byte[] data) =>
            Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        // ---- 이 PC에 비밀번호 저장 (Windows DPAPI, 현재 윈도우 사용자만 풀 수 있음) ----

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("wow-backup/dpapi/v1");

        public static string Protect(string password) =>
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Entropy, DataProtectionScope.CurrentUser));

        /// <summary>다른 PC·다른 윈도우 계정에서 저장한 값이면 null.</summary>
        public static string Unprotect(string protectedValue)
        {
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), Entropy, DataProtectionScope.CurrentUser));
            }
            catch
            {
                return null;
            }
        }
    }
}
