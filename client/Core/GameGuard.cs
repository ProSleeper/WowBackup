using System;
using System.Diagnostics;
using System.IO;

namespace WowBackup.Core
{
    /// <summary>
    /// WoW가 실행 중인지 확인한다. SavedVariables는 게임을 끄거나 /reload 할 때만 저장되므로
    /// 실행 중에 백업하면 최신 설정이 빠지고, 복원하면 게임이 끌 때 덮어쓴다.
    /// Detects a running WoW client (backup/restore must happen with the game closed).
    /// </summary>
    public static class GameGuard
    {
        /// <summary>실행 중인 WoW 프로세스 이름 (없으면 null)</summary>
        public static string FindRunningGame(string foreverPath)
        {
            string forever = string.IsNullOrEmpty(foreverPath) ? null : Path.GetFullPath(foreverPath).TrimEnd('\\') + "\\";
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string name = p.ProcessName;
                    if (!name.StartsWith("Wow", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.StartsWith("WowBackup", StringComparison.OrdinalIgnoreCase)) continue;

                    // 실행 파일 위치를 읽을 수 있으면 _forever_ 안의 것만, 못 읽으면 이름만으로 판단
                    string exe = null;
                    try { exe = p.MainModule?.FileName; } catch { }
                    if (exe == null || forever == null || exe.StartsWith(forever, StringComparison.OrdinalIgnoreCase))
                        return name;
                }
                catch
                {
                    // 이미 종료된 프로세스 등
                }
                finally
                {
                    p.Dispose();
                }
            }
            return null;
        }
    }
}
