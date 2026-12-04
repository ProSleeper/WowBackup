using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace WowBackup.Core
{
    /// <summary>
    /// 설정. 휴대용으로 쓰도록 exe 옆 WowBackup.settings.json에 저장하고,
    /// 그 폴더에 쓸 수 없으면 %APPDATA%\WowBackup에 저장한다.
    /// Settings, stored next to the exe (portable) or in %APPDATA%\WowBackup as a fallback.
    /// </summary>
    [DataContract]
    public sealed class AppSettings
    {
        public const string FileName = "WowBackup.settings.json";

        /// <summary>"ko" 또는 "en"</summary>
        [DataMember(Name = "language", Order = 1)]
        public string Language { get; set; }

        /// <summary>등록한 _forever_ 폴더 전체 경로</summary>
        [DataMember(Name = "wowPath", Order = 2)]
        public string WowPath { get; set; }

        /// <summary>서버 주소. 예: https://내도메인/backup, 개발 중 http://localhost:8000</summary>
        [DataMember(Name = "serverUrl", Order = 3)]
        public string ServerUrl { get; set; }

        [DataMember(Name = "user", Order = 4)]
        public string User { get; set; }

        /// <summary>이 PC에 비밀번호를 저장할지 (기본 끔: PC방)</summary>
        [DataMember(Name = "savePassword", Order = 5)]
        public bool SavePassword { get; set; }

        /// <summary>DPAPI(현재 윈도우 사용자)로 암호화한 비밀번호. SavePassword일 때만.</summary>
        [DataMember(Name = "passwordProtected", Order = 6, EmitDefaultValue = false)]
        public string PasswordProtected { get; set; }

        public static string FilePath { get; private set; }

        public static AppSettings Load()
        {
            FilePath = ChooseFilePath();
            AppSettings s = null;
            try
            {
                if (File.Exists(FilePath))
                    using (FileStream f = File.OpenRead(FilePath))
                        s = (AppSettings)new DataContractJsonSerializer(typeof(AppSettings)).ReadObject(f);
            }
            catch
            {
                s = null; // 깨진 설정 파일은 무시하고 기본값으로 시작
            }
            s = s ?? new AppSettings();
            if (s.Language != "ko" && s.Language != "en")
                s.Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko" ? "ko" : "en";
            return s;
        }

        public void Save()
        {
            string tmp = FilePath + ".tmp";
            using (FileStream f = File.Create(tmp))
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(f, this);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        private static string ChooseFilePath()
        {
            string portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);
            if (File.Exists(portable) || CanWrite(AppDomain.CurrentDomain.BaseDirectory)) return portable;

            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WowBackup");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, FileName);
        }

        private static bool CanWrite(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".wowbackup-write-test-" + Guid.NewGuid().ToString("N"));
                using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
