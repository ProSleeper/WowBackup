using System.Collections.Generic;
using System.ComponentModel;

namespace WowBackup.Core
{
    /// <summary>
    /// 한글/영어 문구. XAML에서는 {Binding [키], Source={x:Static c:Loc.Current}} 로 쓰고,
    /// Lang을 바꾸면 화면 문구가 바로 바뀐다.
    /// Korean/English strings; changing Lang refreshes every bound text immediately.
    /// </summary>
    public sealed class Loc : INotifyPropertyChanged
    {
        public static Loc Current { get; } = new Loc();

        private string _lang = "ko";

        public event PropertyChangedEventHandler PropertyChanged;

        public string Lang
        {
            get => _lang;
            set
            {
                string v = value == "en" ? "en" : "ko";
                if (v == _lang) return;
                _lang = v;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Lang)));
            }
        }

        public string this[string key] =>
            Strings.TryGetValue(key, out var t) ? (_lang == "en" ? t.en : t.ko) : key;

        public string F(string key, params object[] args) => string.Format(this[key], args);

        private static readonly Dictionary<string, (string ko, string en)> Strings = new Dictionary<string, (string ko, string en)>
        {
            ["AppTitle"] = ("WoW 애드온 백업", "WoW Addon Backup"),
            ["AppSubtitle"] = ("WoW Forever 애드온과 설정(WTF)을 서버에 백업하고 복원합니다.",
                               "Back up and restore your WoW Forever add-ons and settings (WTF) on your server."),

            ["WowFolderHeader"] = ("WoW Forever 폴더", "WoW Forever folder"),
            ["WowFolderHelp"] = ("게임이 설치된 _forever_ 폴더입니다. 그 안의 Interface\\AddOns와 WTF를 백업합니다.",
                                 "The _forever_ folder of your game install. Interface\\AddOns and WTF inside it are backed up."),
            ["AutoFind"] = ("자동으로 찾기", "Find automatically"),
            ["PickFolder"] = ("폴더 선택...", "Choose folder..."),
            ["OpenFolder"] = ("탐색기에서 열기", "Open in Explorer"),
            ["PickTitle"] = ("WoW 설치 폴더(World of Warcraft) 또는 _forever_ 폴더를 선택하세요",
                             "Select your WoW install folder (World of Warcraft) or its _forever_ folder"),

            ["StatusNone"] = ("아직 등록된 폴더가 없습니다. [자동으로 찾기] 또는 [폴더 선택]을 눌러 주세요.",
                              "No folder registered yet. Click [Find automatically] or [Choose folder]."),
            ["StatusOk"] = ("확인됨 · 애드온 {0}개 · 계정 {1}개 · 캐릭터 {2}개",
                            "Found · {0} add-ons · {1} accounts · {2} characters"),
            ["StatusMissing"] = ("등록된 폴더를 찾을 수 없습니다. 다시 등록해 주세요.",
                                 "The registered folder can't be found. Please register it again."),
            ["StatusNotGame"] = ("이 폴더에서 WoW Forever 게임 파일(WTF, Interface)을 찾지 못했습니다. 게임을 한 번 실행한 뒤 다시 확인해 주세요.",
                                 "No WoW Forever game files (WTF, Interface) were found in this folder. Start the game once, then check again."),

            ["FindNone"] = ("이 PC에서 WoW Forever(_forever_) 폴더를 찾지 못했습니다.\n[폴더 선택]으로 직접 지정해 주세요.",
                            "Couldn't find a WoW Forever (_forever_) folder on this PC.\nUse [Choose folder] to select it yourself."),
            ["FindMany"] = ("_forever_ 폴더를 {0}개 찾아서 첫 번째 폴더를 등록했습니다.\n다른 폴더를 쓰려면 [폴더 선택]으로 지정해 주세요.\n\n{1}",
                            "Found {0} _forever_ folders and registered the first one.\nTo use another, pick it with [Choose folder].\n\n{1}"),
            ["PickInvalid"] = ("선택한 폴더에서 _forever_ 폴더를 찾지 못했습니다.\nWoW 설치 폴더(World of Warcraft) 또는 그 안의 _forever_ 폴더를 선택해 주세요.",
                               "No _forever_ folder was found in the selected folder.\nSelect your WoW install folder (World of Warcraft) or the _forever_ folder inside it."),

            // 3단계: 백업 대상
            ["TargetsHeader"] = ("백업 대상", "What gets backed up"),
            ["TargetsHelp"] = ("Interface\\AddOns와 WTF 전체를 백업합니다 (Config.wtf 포함, Cache 제외).",
                               "Everything in Interface\\AddOns and WTF is backed up (Config.wtf included, Cache excluded)."),
            ["TargetsRefresh"] = ("다시 읽기", "Refresh"),
            ["TargetsScanning"] = ("읽는 중...", "Reading..."),
            ["TargetsNoFolder"] = ("WoW Forever 폴더를 먼저 등록해 주세요.", "Register your WoW Forever folder first."),
            ["TargetsSummary"] = ("AddOns {0} (파일 {1:N0}개) · WTF {2} (파일 {3:N0}개)",
                                  "AddOns {0} ({1:N0} files) · WTF {2} ({3:N0} files)"),
            ["ColAddOn"] = ("애드온", "Add-on"),
            ["ColVersion"] = ("버전", "Version"),
            ["ColSize"] = ("크기", "Size"),
            ["TreeAccount"] = ("계정 {0} (공통 설정 {1}개)", "Account {0} ({1} shared settings files)"),
            ["TreeRealm"] = ("서버 {0}", "Realm {0}"),
            ["TreeEmpty"] = ("WTF\\Account에 계정이 없습니다.", "No accounts in WTF\\Account."),

            // 4단계: 저장소 연결
            ["RepoHeader"] = ("저장소(서버) 연결", "Server connection"),
            ["RepoHelp"] = ("비밀번호 하나로 서버 로그인용과 백업 암호화용 값을 만들어 씁니다. 백업 암호화 값은 서버로 보내지 않습니다.",
                            "One password makes both the server login and the backup encryption key. The encryption key never goes to the server."),
            ["ServerUrl"] = ("서버 주소", "Server address"),
            ["ServerUrlHint"] = ("예: https://내도메인/backup  (받기 페이지에 나온 주소. 그 페이지에서 받은 exe는 자동으로 채워짐)",
                                 "e.g. https://your-domain/backup  (shown on the download page; filled in automatically for an exe downloaded there)"),
            ["User"] = ("사용자 이름", "User name"),
            ["Password"] = ("비밀번호", "Password"),
            ["SavePassword"] = ("이 PC에 비밀번호 저장 (PC방에서는 끄세요)", "Save password on this PC (turn off at internet cafés)"),
            ["RepoCheck"] = ("연결 확인", "Check connection"),
            ["RepoInit"] = ("저장소 만들기", "Create repository"),
            ["CopyHtpasswd"] = ("서버 계정 줄 복사", "Copy server account line"),
            ["RepoChecking"] = ("확인 중...", "Checking..."),
            ["RepoNotChecked"] = ("아직 확인하지 않았습니다.", "Not checked yet."),
            ["RepoOk"] = ("연결됨 · 저장소 확인 완료", "Connected · repository OK"),
            ["RepoCreated"] = ("저장소를 만들었습니다. 이제 백업할 수 있습니다.", "Repository created. You can back up now."),
            ["RepoNotFound"] = ("서버에 연결됐지만 저장소가 아직 없습니다. 처음이면 [저장소 만들기]를 눌러 주세요.",
                                "Connected, but there's no repository yet. If this is your first time, click [Create repository]."),
            ["RepoWrongPassword"] = ("저장소 비밀번호가 맞지 않습니다. 저장소를 만들 때 쓴 비밀번호를 입력해 주세요.",
                                     "Wrong repository password. Enter the password you used when creating the repository."),
            ["RepoUnauthorized"] = ("서버 로그인에 실패했습니다. 사용자 이름·비밀번호를 확인하고, 서버의 .htpasswd에 [서버 계정 줄]이 들어가 있는지 확인해 주세요.",
                                    "Server login failed. Check the user name and password, and that the [server account line] is in the server's .htpasswd."),
            ["RepoUnreachable"] = ("서버에 연결할 수 없습니다. 주소와 서버 실행 여부를 확인해 주세요.\n{0}",
                                   "Can't reach the server. Check the address and that the server is running.\n{0}"),
            ["RepoError"] = ("오류: {0}", "Error: {0}"),
            ["RepoNeedFields"] = ("서버 주소, 사용자 이름(영문·숫자·._-), 비밀번호를 모두 입력해 주세요.",
                                  "Enter the server address, a user name (letters, digits, ._-) and a password."),
            ["RepoBadUrl"] = ("서버 주소는 http:// 또는 https:// 로 시작해야 합니다.", "The server address must start with http:// or https://."),
            ["HtpasswdCopied"] = ("서버 계정 줄을 복사했습니다. 서버의 .htpasswd 파일에 한 줄로 붙여 넣으세요.\n\n{0}",
                                  "Copied the server account line. Paste it as one line into the server's .htpasswd file.\n\n{0}"),
            ["ResticNotReady"] = ("restic이 아직 준비되지 않았습니다.", "restic isn't ready yet."),

            ["BackupHeader"] = ("백업", "Backup"),
            ["BackupHelp"] = ("게임을 완전히 끈 상태에서 백업하세요. 애드온 설정은 게임을 끌 때 저장됩니다. 두 번째 백업부터는 바뀐 부분만 올라갑니다.",
                              "Back up with the game fully closed: add-on settings are saved when the game exits. After the first backup only changes are uploaded."),
            ["Memo"] = ("메모 (선택)", "Note (optional)"),
            ["MemoHint"] = ("예: 패치 전, UI 정리 끝. 메모를 붙인 백업은 자동 정리에서 지워지지 않습니다.",
                            "e.g. before patch, UI done. Backups with a note are never removed by automatic cleanup."),
            ["BackupNow"] = ("지금 백업", "Back up now"),
            ["Cancel"] = ("취소", "Cancel"),
                        ["BackupIdle"] = ("", ""),
            ["BackupNeedFolder"] = ("WoW Forever 폴더를 먼저 등록해 주세요.", "Register your WoW Forever folder first."),
            ["BackupNeedLogin"] = ("위의 저장소(서버) 연결 정보를 먼저 입력해 주세요.", "Fill in the server connection above first."),
            ["BackupGameRunning"] = ("WoW가 실행 중입니다 ({0}). 게임을 완전히 끈 뒤 다시 시도해 주세요.",
                                     "WoW is running ({0}). Close the game completely and try again."),
            ["BackupChecking"] = ("서버 확인 중...", "Checking the server..."),
            ["BackupStarting"] = ("백업 준비 중... (파일 훑는 중)", "Preparing backup... (scanning files)"),
            ["BackupProgress"] = ("백업 중 {0:0}% · 파일 {1:N0}/{2:N0} · {3}/{4}", "Backing up {0:0}% · files {1:N0}/{2:N0} · {3}/{4}"),
            ["BackupCancelling"] = ("취소하는 중...", "Cancelling..."),
            ["BackupCancelled"] = ("백업을 취소했습니다. 이번 백업은 저장되지 않았습니다.", "Backup cancelled. Nothing from this run was saved."),
            ["BackupDone"] = ("백업 완료 · 스냅샷 {0} · 새 파일 {1:N0}, 바뀐 파일 {2:N0}, 그대로 {3:N0} · 올린 양 {4} (전체 {5}) · {6:0.0}초",
                              "Backup done · snapshot {0} · {1:N0} new, {2:N0} changed, {3:N0} unchanged files · uploaded {4} (total {5}) · {6:0.0}s"),
            ["BackupPartial"] = ("\n⚠ 읽지 못한 파일이 {0}개 있습니다 (다른 프로그램이 사용 중일 수 있음).",
                                 "\n⚠ {0} files couldn't be read (another program may be using them)."),
            ["BackupFailed"] = ("백업 실패: {0}", "Backup failed: {0}"),
            ["BackupPruned"] = ("\n오래된 백업 {0}개를 자동으로 정리했습니다.", "\nAutomatically removed {0} old backups."),
            ["BackupPruneFailed"] = ("\n⚠ 오래된 백업 자동 정리는 하지 못했습니다: {0}", "\n⚠ Couldn't remove old backups automatically: {0}"),

            // 6단계: 백업 목록
            ["SnapHeader"] = ("백업 목록", "Backups"),
            ["SnapHelp"] = ("복원할 백업을 골라 [복원...]을 누르세요(두 번 클릭해도 됩니다). 최근 30개와 메모를 붙인 백업은 남기고, 그보다 오래된 백업은 새로 백업할 때 자동으로 지웁니다.",
                            "Pick a backup and click [Restore...] (or double-click it). The latest 30 backups and any backup with a note are kept; older ones are removed automatically after each new backup."),
            ["SnapRefresh"] = ("목록 새로고침", "Refresh list"),
            ["SnapDelete"] = ("선택 삭제", "Delete selected"),
            ["SnapNotLoaded"] = ("[목록 새로고침]을 누르면 서버의 백업 목록을 불러옵니다.", "Click [Refresh list] to load the backups on the server."),
            ["SnapLoading"] = ("목록 불러오는 중...", "Loading list..."),
            ["SnapCount"] = ("백업 {0}개 (메모 붙은 것 {1}개)", "{0} backups ({1} with a note)"),
            ["SnapEmpty"] = ("아직 백업이 없습니다.", "No backups yet."),
            ["SnapPreRestore"] = ("(복원 전 자동 백업)", "(automatic, before restore)"),
            ["ColTime"] = ("시간", "Time"),
            ["ColMemo"] = ("메모", "Note"),
            ["ColHost"] = ("PC", "PC"),
            ["ColFiles"] = ("파일", "Files"),
            ["SnapDeleteNone"] = ("지울 백업을 목록에서 선택해 주세요.", "Select the backups to delete in the list."),
            ["SnapDeleteConfirm"] = ("선택한 백업 {0}개를 서버에서 지웁니다.\n지운 백업은 되돌릴 수 없습니다. 계속할까요?\n\n{1}",
                                     "Delete {0} selected backups from the server?\nThis can't be undone.\n\n{1}"),
            ["SnapDeleting"] = ("지우는 중... (서버 공간 정리 포함)", "Deleting... (including server cleanup)"),
            ["SnapDeleted"] = ("백업 {0}개를 지웠습니다.", "Deleted {0} backups."),
            ["SnapFailed"] = ("목록 작업 실패: {0}", "List operation failed: {0}"),
            ["RepoLocked"] = ("다른 작업이 저장소를 사용 중입니다 ({0}). 다른 PC에서 백업 중이 아니라면 잠시 뒤 다시 시도해 주세요.",
                              "The repository is in use by another operation ({0}). If no other PC is backing up, try again shortly."),

            // 7단계: 복원
            ["Restore"] = ("복원...", "Restore..."),
            ["RestoreSelectOne"] = ("복원할 백업을 목록에서 하나만 선택해 주세요.", "Select exactly one backup in the list to restore."),
            ["RestoreTitle"] = ("백업 복원", "Restore backup"),
            ["RestoreFrom"] = ("{0} · {1} · {2}", "{0} · {1} · {2}"),
            ["RestoreHelp"] = ("되돌릴 것을 고르세요. 고른 애드온·캐릭터 폴더는 이 백업 시점의 것으로 통째로 바뀌고, 고르지 않은 것과 백업에 없는 것은 그대로 둡니다. 복원 직전에 지금 상태를 자동으로 백업합니다.",
                               "Choose what to bring back. Each chosen add-on or character folder is replaced as a whole with this backup's copy; anything not chosen or not in the backup is left alone. The current state is backed up automatically right before restoring."),
            ["RestoreLoading"] = ("백업 내용 읽는 중...", "Reading the backup's contents..."),
            ["RestoreLoadFailed"] = ("백업 내용을 읽지 못했습니다: {0}", "Couldn't read the backup's contents: {0}"),
            ["RestoreEmptySnapshot"] = ("이 백업에는 복원할 애드온이나 WTF가 없습니다.", "This backup has no add-ons or WTF to restore."),
            ["RestoreAddOnsRoot"] = ("애드온 ({0}개)", "Add-ons ({0})"),
            ["RestoreNotHere"] = ("{0}  — 이 PC에 없음", "{0}  — not on this PC"),
            ["RestoreWtfRoot"] = ("WTF 설정", "WTF settings"),
            ["RestoreWtfCommon"] = ("공용 설정 (Config.wtf 등, {0}개)", "Shared settings (Config.wtf etc., {0})"),
            ["RestoreWtfCommonName"] = ("WTF 공용 설정 (Config.wtf 등)", "WTF shared settings (Config.wtf etc.)"),
            ["RestoreAccountCommonName"] = ("계정 {0}의 공용 설정", "Account {0}: account-wide settings"),
            ["RestoreAccount"] = ("계정 {0}", "Account {0}"),
            ["RestoreAccountCommon"] = ("계정 공용 설정 (애드온 설정·매크로·단축키, {0}개)", "Account-wide settings (add-on settings, macros, key bindings, {0})"),
            ["RestoreRealm"] = ("서버 {0}", "Realm {0}"),
            // 8단계: 복원 위치
            ["RestoreMapHeader"] = ("복원 위치 (다른 PC·다른 캐릭터로)", "Restore to (another PC or character)"),
            ["RestoreMapHelp"] = ("이 PC의 계정·캐릭터 이름이 백업과 다르면 어디에 넣을지 고르세요. 기본은 같은 이름입니다. 계정 공용 설정 안에 캐릭터 이름으로 저장된 애드온 설정은 다른 캐릭터로 넣어도 이름이 바뀌지 않습니다.",
                                  "If account or character names on this PC differ from the backup, choose where each goes. The default is the same name. Add-on settings stored by character name inside the account-wide settings keep the old name."),
            ["RestoreMapNew"] = ("{0} (새로 만듦)", "{0} (new)"),
            ["RestoreMapSame"] = ("같은 이름: {0}", "Same name: {0}"),
            ["RestoreMapArrow"] = ("{0} → {1}", "{0} → {1}"),
            ["RestoreMapDuplicate"] = ("두 항목을 같은 곳에 복원할 수 없습니다: {0}\n복원 위치를 다시 골라 주세요.",
                                       "Two items can't be restored to the same place: {0}\nChoose the restore locations again."),
            ["RestoreSelectAll"] = ("모두 선택", "Select all"),
            ["RestoreSelectNone"] = ("선택 해제", "Clear"),
            ["RestoreDeleteExtra"] = ("이 백업에 없는 애드온은 이 PC에서 지우기 ({0}개)", "Delete add-ons that aren't in this backup from this PC ({0})"),
            ["RestoreDeleteExtraNone"] = ("이 백업에 없는 애드온은 이 PC에서 지우기", "Delete add-ons that aren't in this backup from this PC"),
            ["RestoreSummary"] = ("선택: 애드온 {0}개 · 캐릭터 {1}명 · 그 밖의 설정 {2}개", "Selected: {0} add-ons · {1} characters · {2} other settings"),
            ["RestoreSummaryDelete"] = (" · 지울 애드온 {0}개", " · {0} add-ons to delete"),
            ["RestoreStart"] = ("복원", "Restore"),
            ["Close"] = ("닫기", "Close"),
            ["RestoreNothing"] = ("복원할 것을 하나 이상 골라 주세요.", "Choose at least one thing to restore."),
            ["RestoreConfirm"] = ("아래 내용을 {0} 백업 시점으로 되돌립니다.\n\n{1}\n\n복원 직전에 지금 상태를 자동으로 백업합니다. 계속할까요?",
                                  "The following will be restored to the backup from {0}.\n\n{1}\n\nThe current state is backed up automatically first. Continue?"),
            ["RestoreConfirmDelete"] = ("\n이 백업에 없는 애드온 {0}개는 지웁니다: {1}", "\n{0} add-ons not in this backup will be deleted: {1}"),
            ["RestoreLeftover"] = ("지난번 복원이 중간에 끊겨 원래 파일이 아래 폴더에 남아 있습니다. 내용을 확인해 옮기거나 지운 뒤 다시 시도해 주세요.\n{0}",
                                   "A previous restore was interrupted and original files were left in the folder below. Check it, move or delete them, then try again.\n{0}"),
            ["RestorePreBackup"] = ("복원 전 현재 상태 백업 중...", "Backing up the current state before restoring..."),
            ["RestorePreBackupProgress"] = ("복원 전 백업 {0:0}% · 파일 {1:N0}/{2:N0}", "Pre-restore backup {0:0}% · files {1:N0}/{2:N0}"),
            ["RestorePreBackupFailed"] = ("복원 전 백업에 실패해서 복원하지 않았습니다: {0}", "The pre-restore backup failed, so nothing was restored: {0}"),
            ["RestoreDownloading"] = ("백업에서 파일 받는 중...", "Downloading files from the backup..."),
            ["RestoreProgress"] = ("받는 중 {0:0}% · 파일 {1:N0}/{2:N0} · {3}/{4}", "Downloading {0:0}% · files {1:N0}/{2:N0} · {3}/{4}"),
            ["RestoreApplying"] = ("폴더 교체 중...", "Replacing folders..."),
            ["RestoreCancelling"] = ("취소하는 중...", "Cancelling..."),
            ["RestoreCancelled"] = ("복원을 취소했습니다. 이 PC의 파일은 바뀌지 않았습니다.", "Restore cancelled. No files on this PC were changed."),
            ["RestoreFailed"] = ("복원 실패: {0}\n이 PC의 파일은 원래대로 두었습니다.", "Restore failed: {0}\nFiles on this PC were left as they were."),
            ["RestoreDone"] = ("복원 완료 · {0}개 항목 교체{1} · 복원 전 백업 {2}", "Restore done · {0} items replaced{1} · pre-restore backup {2}"),
            ["RestoreDoneDeleted"] = (", 애드온 {0}개 삭제", ", {0} add-ons deleted"),
            ["RestoreDoneNoPre"] = ("복원 완료 · {0}개 항목 교체{1} · (이 PC에 백업할 기존 파일이 없어 복원 전 백업은 건너뜀)",
                                    "Restore done · {0} items replaced{1} · (no existing files, so the pre-restore backup was skipped)"),
            ["RestorePartial"] = ("\n⚠ 받지 못한 파일이 {0}개 있습니다.", "\n⚠ {0} files couldn't be restored."),

            ["ResticPreparing"] = ("restic 준비 중...", "Preparing restic..."),
            ["ResticReady"] = ("restic {0} 준비됨", "restic {0} ready"),
            ["ResticFailed"] = ("restic 준비 실패: {0}", "restic failed to start: {0}"),
            ["AppVersion"] = ("버전 {0}", "Version {0}"),
            ["About"] = ("정보", "About"),
            ["AboutTitle"] = ("정보", "About"),
            ["AboutVersion"] = ("버전 {0} · restic {1}", "Version {0} · restic {1}"),
            ["AboutSource"] = ("소스 코드", "Source code"),
            ["AboutSettingsFile"] = ("설정 파일: {0}", "Settings file: {0}"),
            ["AboutNotices"] = ("제3자 소프트웨어 고지", "Third-party notices"),
            ["UnexpectedError"] = ("예상하지 못한 오류가 발생했습니다.\n\n{0}", "An unexpected error occurred.\n\n{0}"),
        };
    }
}
