using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WowBackup.Core
{
    /// <summary>
    /// 이 exe를 어디서 받았는지로 서버 주소를 짐작한다.
    /// 브라우저는 받은 파일에 Zone.Identifier(대체 데이터 스트림)를 붙이고 HostUrl=받은 주소를 적는다.
    /// https://내도메인/download/WowBackup.exe 에서 받았다면 서버 주소는 https://내도메인/backup.
    /// PC방에서 서버 주소를 손으로 치지 않게 하려는 것. 설정에 주소가 없을 때만 쓴다.
    /// Guesses the server address from the browser's Zone.Identifier HostUrl of this exe.
    /// </summary>
    public static class DownloadOrigin
    {
        public static string GuessServerUrl(string exePath)
        {
            try
            {
                string zone = ReadStream(exePath, "Zone.Identifier");
                return zone == null ? null : FromZoneIdentifier(zone);
            }
            catch
            {
                return null;   // 스트림이 없거나(직접 복사·빌드한 exe) 읽을 수 없으면 짐작하지 않는다
            }
        }

        /// <summary>Zone.Identifier 내용에서 HostUrl을 찾아 /download/ 앞부분 + /backup 을 돌려준다.</summary>
        public static string FromZoneIdentifier(string zone)
        {
            foreach (string raw in zone.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("HostUrl=", StringComparison.OrdinalIgnoreCase)) continue;
                if (!Uri.TryCreate(line.Substring(8).Trim(), UriKind.Absolute, out Uri u)) return null;
                if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return null;
                string path = u.AbsolutePath;
                int i = path.LastIndexOf("/download/", StringComparison.OrdinalIgnoreCase);
                if (i < 0 || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
                // /download/ 바로 뒤가 파일 이름이어야 함 (GitHub 릴리스의 /releases/download/v1.0.0/x.exe 같은 주소는 제외)
                if (path.IndexOf('/', i + "/download/".Length) >= 0) return null;
                string prefix = path.Substring(0, i);                 // 보통 "" (도메인 바로 아래)
                return u.GetLeftPart(UriPartial.Authority) + prefix + "/backup";
            }
            return null;
        }

        private static string ReadStream(string path, string stream)
        {
            // .NET Framework의 File API는 "파일:스트림" 경로를 거부할 수 있어 CreateFile을 직접 쓴다
            using (SafeFileHandle h = CreateFileW(path + ":" + stream, GENERIC_READ, FILE_SHARE_READ, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                using (var fs = new FileStream(h, FileAccess.Read))
                {
                    if (fs.Length > 64 * 1024) return null;
                    var buf = new byte[fs.Length];
                    int n = 0;
                    while (n < buf.Length)
                    {
                        int r = fs.Read(buf, n, buf.Length - n);
                        if (r <= 0) break;
                        n += r;
                    }
                    return Encoding.UTF8.GetString(buf, 0, n);
                }
            }
        }

        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint OPEN_EXISTING = 3;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
                                                         uint disposition, uint flags, IntPtr template);
    }
}
