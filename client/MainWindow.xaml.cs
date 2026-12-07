using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WowBackup.Core;

namespace WowBackup
{
    public partial class MainWindow : Window
    {
        private static readonly Brush DotOk = new SolidColorBrush(Color.FromRgb(0x2D, 0xA4, 0x4E));
        private static readonly Brush DotWarn = new SolidColorBrush(Color.FromRgb(0xD9, 0x82, 0x1E));
        private static readonly Brush DotBad = new SolidColorBrush(Color.FromRgb(0xCF, 0x22, 0x2E));
        private static readonly Brush DotNone = new SolidColorBrush(Color.FromRgb(0xA0, 0xA7, 0xB0));

        private readonly AppSettings _settings;
        private bool _loading;
        private string _resticKey = "ResticPreparing";
        private string _resticArg = "";

        // 3단계: 백업 대상
        private TargetScan _scan;
        private bool _scanning;
        private int _scanVersion;

        // 4단계: 저장소 연결
        private string _repoKey = "RepoNotChecked";
        private string _repoArg = "";
        private Brush _repoDot = DotNone;
        private bool _repoBusy;
        private Credentials _creds;          // (사용자, 비밀번호)가 같으면 다시 계산하지 않는다
        private string _credsKey;

        public MainWindow()
        {
            InitializeComponent();

            _settings = AppSettings.Load();
            Loc.Current.Lang = _settings.Language;
            LanguageBox.SelectedIndex = _settings.Language == "en" ? 1 : 0;
            Loc.Current.PropertyChanged += (_, __) => RefreshTexts();

            if (string.IsNullOrEmpty(_settings.WowPath))
            {
                AutoFind(showMessages: false);   // 처음 실행이면 조용히 찾아 본다
            }
            else
            {
                // 저장된 경로가 설치 폴더 등으로 되어 있으면 _forever_로 바로잡는다
                string normalized = WowLocator.Normalize(_settings.WowPath);
                if (normalized != null && normalized != _settings.WowPath) SetWowPath(normalized);
            }

            // 서버 주소가 비어 있으면 이 exe를 받은 주소(https://도메인/download/...)로 채워 둔다 (저장은 연결 확인 때)
            if (string.IsNullOrWhiteSpace(_settings.ServerUrl))
                _settings.ServerUrl = DownloadOrigin.GuessServerUrl(Assembly.GetExecutingAssembly().Location);

            _loading = true;
            ServerUrlBox.Text = _settings.ServerUrl ?? "";
            UserBox.Text = _settings.User ?? "";
            SavePasswordBox.IsChecked = _settings.SavePassword;
            if (_settings.SavePassword && !string.IsNullOrEmpty(_settings.PasswordProtected))
                PasswordInput.Password = Credentials.Unprotect(_settings.PasswordProtected) ?? "";
            _loading = false;

            RefreshTexts();
            StartScan();
            Loaded += async (_, __) => await PrepareResticAsync();
        }

        private void RefreshTexts()
        {
            VersionText.Text = Loc.Current.F("AppVersion", AboutWindow.AppVersion);
            ResticStatusText.Text = Loc.Current.F(_resticKey, _resticArg);
            RefreshWow();
            RenderTargets();
            RenderRepoStatus();
            RenderBackupStatus();
            RenderSnapshots();
        }

        // ================= WoW 폴더 (2단계) =================

        private void RefreshWow()
        {
            string path = _settings.WowPath;
            WowPathBox.Text = path ?? "";
            OpenFolderButton.IsEnabled = false;

            if (string.IsNullOrEmpty(path))
            {
                SetStatus(DotNone, Loc.Current["StatusNone"]);
                return;
            }

            WowFolderInfo info = WowLocator.Inspect(path);
            if (!info.Exists)
            {
                SetStatus(DotWarn, Loc.Current["StatusMissing"]);
                return;
            }

            OpenFolderButton.IsEnabled = true;
            if (!info.LooksLikeGame)
                SetStatus(DotWarn, Loc.Current["StatusNotGame"]);
            else
                SetStatus(DotOk, Loc.Current.F("StatusOk", info.AddOnCount, info.AccountCount, info.CharacterCount));
        }

        private void SetStatus(Brush dot, string text)
        {
            StatusDot.Fill = dot;
            WowStatusText.Text = text;
        }

        private void SetWowPath(string forever)
        {
            _settings.WowPath = forever;
            SaveSettings();
        }

        private void SaveSettings()
        {
            try { _settings.Save(); }
            catch { /* 읽기 전용 위치 등: 이번 실행 동안만 유지 */ }
        }

        private void AutoFind(bool showMessages)
        {
            var candidates = WowLocator.FindCandidates();
            if (candidates.Count == 0)
            {
                if (showMessages) Notice(Loc.Current["FindNone"], MessageBoxImage.Information);
                return;
            }
            SetWowPath(candidates[0]);
            if (showMessages && candidates.Count > 1)
                Notice(Loc.Current.F("FindMany", candidates.Count, string.Join("\n", candidates)), MessageBoxImage.Information);
        }

        private async Task PrepareResticAsync()
        {
            try
            {
                await Task.Run(() => ResticBundle.Prepare());
                _resticKey = "ResticReady";
                _resticArg = ResticBundle.Version;
            }
            catch (Exception ex)
            {
                _resticKey = "ResticFailed";
                _resticArg = ex.Message;
            }
            ResticStatusText.Text = Loc.Current.F(_resticKey, _resticArg);
        }

        private void Notice(string text, MessageBoxImage icon) =>
            MessageBox.Show(this, text, Loc.Current["AppTitle"], MessageBoxButton.OK, icon);

        // ================= 백업 대상 (3단계) =================

        public sealed class AddOnRow
        {
            public string Name { get; set; }
            public string Version { get; set; }
            public string Size { get; set; }
            public string Folder { get; set; }
        }

        private async void StartScan()
        {
            int version = ++_scanVersion;
            string path = _settings.WowPath;
            if (string.IsNullOrEmpty(path) || !WowLocator.Inspect(path).Exists)
            {
                _scan = null;
                _scanning = false;
                RenderTargets();
                return;
            }

            _scanning = true;
            RefreshTargetsButton.IsEnabled = false;
            RenderTargets();
            TargetScan scan = await Task.Run(() => BackupTargets.Scan(path));
            if (version != _scanVersion) return;   // 그사이 폴더가 바뀜
            _scan = scan;
            _scanning = false;
            RefreshTargetsButton.IsEnabled = true;
            RenderTargets();
        }

        private void RenderTargets()
        {
            if (_scanning)
            {
                TargetsSummaryText.Text = Loc.Current["TargetsScanning"];
                return;
            }
            if (_scan == null)
            {
                TargetsSummaryText.Text = Loc.Current["TargetsNoFolder"];
                AddOnList.ItemsSource = null;
                WtfTree.Items.Clear();
                return;
            }

            TargetsSummaryText.Text = Loc.Current.F("TargetsSummary",
                BackupTargets.FormatBytes(_scan.AddOnsBytes), _scan.AddOnsFiles,
                BackupTargets.FormatBytes(_scan.WtfBytes), _scan.WtfFiles);

            bool ko = Loc.Current.Lang == "ko";
            AddOnList.ItemsSource = _scan.AddOns.Select(a => new AddOnRow
            {
                Name = (ko ? a.TitleKo : null) ?? (string.IsNullOrEmpty(a.Title) ? a.Folder : a.Title),
                Version = a.Version ?? "",
                Size = BackupTargets.FormatBytes(a.Bytes),
                Folder = a.Folder,
            }).ToList();

            WtfTree.Items.Clear();
            if (_scan.Accounts.Count == 0)
            {
                WtfTree.Items.Add(new TreeViewItem { Header = Loc.Current["TreeEmpty"], Foreground = Brushes.Gray });
                return;
            }
            foreach (AccountNode acc in _scan.Accounts)
            {
                var accItem = new TreeViewItem { Header = Loc.Current.F("TreeAccount", acc.Name, acc.SavedVariablesCount), IsExpanded = true };
                foreach (RealmNode realm in acc.Realms)
                {
                    var realmItem = new TreeViewItem { Header = Loc.Current.F("TreeRealm", realm.Name), IsExpanded = true };
                    foreach (string ch in realm.Characters) realmItem.Items.Add(new TreeViewItem { Header = ch });
                    accItem.Items.Add(realmItem);
                }
                WtfTree.Items.Add(accItem);
            }
        }

        // ================= 저장소 연결 (4단계) =================

        private void RenderRepoStatus()
        {
            RepoDot.Fill = _repoDot;
            RepoStatusText.Text = Loc.Current.F(_repoKey, _repoArg);
        }

        private void SetRepoStatus(Brush dot, string key, string arg = "")
        {
            _repoDot = dot;
            _repoKey = key;
            _repoArg = arg ?? "";
            RenderRepoStatus();
        }

        private void SetRepoBusy(bool busy)
        {
            _repoBusy = busy;
            RepoCheckButton.IsEnabled = !busy;
            CopyHtpasswdButton.IsEnabled = !busy;
            ServerUrlBox.IsEnabled = UserBox.IsEnabled = PasswordInput.IsEnabled = !busy;
            if (busy) RepoInitButton.IsEnabled = false;
        }

        /// <summary>입력값을 확인하고 설정에 저장한 뒤 자격 증명을 만든다. 입력이 잘못됐으면 null.</summary>
        private async Task<Credentials> ReadCredentialsAsync(bool needServer)
        {
            string url = ServerUrlBox.Text.Trim();
            string user = UserBox.Text.Trim();
            string password = PasswordInput.Password;

            if ((needServer && url.Length == 0) || !ResticRepo.IsValidUser(user) || password.Length == 0)
            {
                SetRepoStatus(DotWarn, "RepoNeedFields");
                return null;
            }
            if (needServer && !ResticRepo.IsValidServerUrl(url))
            {
                SetRepoStatus(DotWarn, "RepoBadUrl");
                return null;
            }

            _settings.ServerUrl = url;
            _settings.User = user;
            _settings.SavePassword = SavePasswordBox.IsChecked == true;
            _settings.PasswordProtected = _settings.SavePassword ? Credentials.Protect(password) : null;
            SaveSettings();

            string key = user + "\n" + password;
            if (_creds == null || _credsKey != key)
            {
                _creds = await Task.Run(() => Credentials.Derive(user, password));
                _credsKey = key;
            }
            return _creds;
        }

        private async void OnRepoCheck(object sender, RoutedEventArgs e)
        {
            if (_repoBusy) return;
            if (ResticBundle.ExePath == null) { SetRepoStatus(DotWarn, "ResticNotReady"); return; }
            SetRepoBusy(true);
            SetRepoStatus(DotNone, "RepoChecking");
            try
            {
                Credentials creds = await ReadCredentialsAsync(needServer: true);
                if (creds == null) return;
                var repo = new ResticRepo(_settings.ServerUrl, creds);
                RepoCheck result = await repo.CheckAsync();
                ShowRepoResult(result, created: false);
                if (result.State == RepoState.Ok)
                {
                    SetSnapStatus("SnapLoading");
                    await LoadSnapshotsAsync(repo);   // 연결되면 백업 목록도 바로 보여 준다
                }
            }
            catch (Exception ex)
            {
                SetRepoStatus(DotBad, "RepoError", ex.Message);
            }
            finally
            {
                SetRepoBusy(false);
                RepoInitButton.IsEnabled = _repoKey == "RepoNotFound";
            }
        }

        private async void OnRepoInit(object sender, RoutedEventArgs e)
        {
            if (_repoBusy) return;
            SetRepoBusy(true);
            SetRepoStatus(DotNone, "RepoChecking");
            try
            {
                Credentials creds = await ReadCredentialsAsync(needServer: true);
                if (creds == null) return;
                RepoCheck result = await new ResticRepo(_settings.ServerUrl, creds).InitAsync();
                ShowRepoResult(result, created: true);
            }
            catch (Exception ex)
            {
                SetRepoStatus(DotBad, "RepoError", ex.Message);
            }
            finally
            {
                SetRepoBusy(false);
                RepoInitButton.IsEnabled = _repoKey == "RepoNotFound";
            }
        }

        private void ShowRepoResult(RepoCheck r, bool created)
        {
            switch (r.State)
            {
                case RepoState.Ok: SetRepoStatus(DotOk, created ? "RepoCreated" : "RepoOk"); break;
                case RepoState.NotFound: SetRepoStatus(DotWarn, "RepoNotFound"); break;
                case RepoState.WrongPassword: SetRepoStatus(DotBad, "RepoWrongPassword"); break;
                case RepoState.Unauthorized: SetRepoStatus(DotBad, "RepoUnauthorized"); break;
                case RepoState.Unreachable: SetRepoStatus(DotBad, "RepoUnreachable", r.Detail); break;
                case RepoState.Locked: SetRepoStatus(DotWarn, "RepoLocked", r.Detail); break;
                default: SetRepoStatus(DotBad, "RepoError", r.Detail); break;
            }
        }

        private async void OnCopyHtpasswd(object sender, RoutedEventArgs e)
        {
            if (_repoBusy) return;
            SetRepoBusy(true);
            try
            {
                Credentials creds = await ReadCredentialsAsync(needServer: false);
                if (creds == null) return;
                string line = creds.HtpasswdLine();
                try { Clipboard.SetText(line); } catch { /* 클립보드가 잠겨 있으면 메시지로만 보여 준다 */ }
                Notice(Loc.Current.F("HtpasswdCopied", line), MessageBoxImage.Information);
            }
            finally
            {
                SetRepoBusy(false);
                RepoInitButton.IsEnabled = _repoKey == "RepoNotFound";
            }
        }

        private void OnSavePasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_settings == null || _loading) return;
            _settings.SavePassword = SavePasswordBox.IsChecked == true;
            if (!_settings.SavePassword) _settings.PasswordProtected = null;   // 끄면 저장된 비밀번호를 바로 지운다
            else if (PasswordInput.Password.Length > 0) _settings.PasswordProtected = Credentials.Protect(PasswordInput.Password);
            SaveSettings();
        }

        // ================= 백업 (5단계) =================

        private string _backupKey = "BackupIdle";
        private object[] _backupArgs = new object[0];
        private int _backupFileErrors;
        private int _backupPruned;           // 백업 뒤 자동 정리로 지운 개수, -1 = 실패
        private string _backupPruneError;
        private bool _backupBusy;
        private CancellationTokenSource _backupCts;

        private void SetBackupStatus(string key, params object[] args)
        {
            _backupKey = key;
            _backupArgs = args ?? new object[0];
            RenderBackupStatus();
        }

        private void RenderBackupStatus()
        {
            string text = Loc.Current.F(_backupKey, _backupArgs);
            if (_backupKey == "BackupDone")
            {
                if (_backupFileErrors > 0) text += Loc.Current.F("BackupPartial", _backupFileErrors);
                if (_backupPruned > 0) text += Loc.Current.F("BackupPruned", _backupPruned);
                else if (_backupPruned < 0 && _backupPruneError != null) text += Loc.Current.F("BackupPruneFailed", _backupPruneError);
            }
            BackupStatusText.Text = text;
        }

        private void SetBackupBusy(bool busy)
        {
            _backupBusy = busy;
            BackupButton.IsEnabled = !busy;
            CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            CancelButton.IsEnabled = busy;
            BackupProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            BackupProgressBar.IsIndeterminate = busy;
            BackupProgressBar.Value = 0;
            MemoBox.IsEnabled = !busy;
            AutoFindButton.IsEnabled = PickButton.IsEnabled = !busy;
            SnapRefreshButton.IsEnabled = SnapDeleteButton.IsEnabled = RestoreButton.IsEnabled = !busy;
            SetRepoBusy(busy);
            if (!busy) RepoInitButton.IsEnabled = _repoKey == "RepoNotFound";
        }

        private async void OnBackup(object sender, RoutedEventArgs e)
        {
            if (_backupBusy || _repoBusy || _snapBusy) return;
            _backupFileErrors = 0;
            _backupPruned = 0;
            _backupPruneError = null;

            string path = _settings.WowPath;
            if (string.IsNullOrEmpty(path) || !WowLocator.Inspect(path).Exists) { SetBackupStatus("BackupNeedFolder"); return; }
            if (ResticBundle.ExePath == null) { SetBackupStatus("ResticNotReady"); return; }
            if (ServerUrlBox.Text.Trim().Length == 0 || UserBox.Text.Trim().Length == 0 || PasswordInput.Password.Length == 0)
            {
                SetBackupStatus("BackupNeedLogin");
                return;
            }
            string game = GameGuard.FindRunningGame(path);
            if (game != null) { SetBackupStatus("BackupGameRunning", game); return; }

            Credentials creds = await ReadCredentialsAsync(needServer: true);
            if (creds == null) { SetBackupStatus("BackupNeedLogin"); return; }

            var tags = new List<string> { "wowbackup", "manual" };
            string memo = MemoBox.Text.Trim();
            if (memo.Length > 0) tags.Add("memo:" + memo);

            _backupCts = new CancellationTokenSource();
            SetBackupBusy(true);
            SetBackupStatus("BackupChecking");
            var progress = new Progress<BackupProgress>(p =>
            {
                if (!_backupBusy || _backupCts.IsCancellationRequested) return;
                if (p.TotalFiles == 0 && p.Percent <= 0) { SetBackupStatus("BackupStarting"); return; }
                BackupProgressBar.IsIndeterminate = false;
                BackupProgressBar.Value = Math.Min(100, p.Percent * 100);
                SetBackupStatus("BackupProgress", p.Percent * 100, p.FilesDone, p.TotalFiles,
                    BackupTargets.FormatBytes(p.BytesDone), BackupTargets.FormatBytes(p.TotalBytes));
            });

            try
            {
                var repo = new ResticRepo(_settings.ServerUrl, creds);
                BackupResult r = await repo.BackupAsync(path, tags, progress, _backupCts.Token);
                if (r.Cancelled)
                {
                    SetBackupStatus("BackupCancelled");
                }
                else if (r.Check.State == RepoState.Ok)
                {
                    _backupFileErrors = r.FileErrors;
                    SetBackupStatus("BackupDone", r.SnapshotId.Substring(0, 8), r.FilesNew, r.FilesChanged, r.FilesUnmodified,
                        BackupTargets.FormatBytes(r.BytesUploaded), BackupTargets.FormatBytes(r.BytesTotal), r.Seconds);
                    SetRepoStatus(DotOk, "RepoOk");
                    MemoBox.Text = "";
                    CancelButton.IsEnabled = false;   // 정리 단계는 취소하지 않는다
                    _backupPruned = await ApplyRetentionAsync(repo);
                    RenderBackupStatus();
                }
                else
                {
                    ShowRepoResult(r.Check, created: false);   // 연결 카드에도 원인을 표시
                    SetBackupStatus("BackupFailed", RepoStatusText.Text);
                }
            }
            catch (Exception ex)
            {
                SetBackupStatus("BackupFailed", ex.Message);
            }
            finally
            {
                _backupCts.Dispose();
                _backupCts = null;
                SetBackupBusy(false);
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            if (_backupCts == null) return;
            CancelButton.IsEnabled = false;
            SetBackupStatus("BackupCancelling");
            _backupCts.Cancel();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            _backupCts?.Cancel();   // 창을 닫으면 진행 중인 restic도 끝낸다
            base.OnClosing(e);
        }

        // ================= 백업 목록 (6단계) =================

        public sealed class SnapshotRow
        {
            public string Id { get; set; }
            public string ShortId { get; set; }
            public string TimeText { get; set; }
            public string MemoText { get; set; }
            public string Host { get; set; }
            public string FilesText { get; set; }
            public string SizeText { get; set; }
        }

        private List<SnapshotInfo> _snapshots;   // null = 아직 안 불러옴
        private string _snapKey = "SnapNotLoaded";
        private object[] _snapArgs = new object[0];
        private bool _snapBusy;

        private void SetSnapStatus(string key, params object[] args)
        {
            _snapKey = key;
            _snapArgs = args ?? new object[0];
            RenderSnapStatus();
        }

        private void RenderSnapStatus()
        {
            string text = Loc.Current.F(_snapKey, _snapArgs);
            if (_snapKey == "SnapDeleted" && _snapshots != null)
                text += " " + (_snapshots.Count == 0 ? Loc.Current["SnapEmpty"]
                    : Loc.Current.F("SnapCount", _snapshots.Count, _snapshots.Count(s => !string.IsNullOrEmpty(s.Memo))));
            SnapStatusText.Text = text;
        }

        private void RenderSnapshots()
        {
            if (_snapshots == null) { SnapshotList.ItemsSource = null; RenderSnapStatus(); return; }
            SnapshotList.ItemsSource = _snapshots.Select(s => new SnapshotRow
            {
                Id = s.Id,
                ShortId = s.ShortId,
                TimeText = s.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                MemoText = s.Memo ?? (s.IsPreRestore ? Loc.Current["SnapPreRestore"] : ""),
                Host = s.Host,
                FilesText = s.Files.ToString("N0"),
                SizeText = BackupTargets.FormatBytes(s.Bytes),
            }).ToList();
            RenderSnapStatus();
        }

        private void SetSnapBusy(bool busy)
        {
            _snapBusy = busy;
            SnapRefreshButton.IsEnabled = SnapDeleteButton.IsEnabled = RestoreButton.IsEnabled = !busy && !_backupBusy;
            BackupButton.IsEnabled = !busy && !_backupBusy;
            SetRepoBusy(busy || _backupBusy);
            if (!busy && !_backupBusy) RepoInitButton.IsEnabled = _repoKey == "RepoNotFound";
        }

        /// <summary>서버에서 목록을 다시 읽는다. 실패하면 false (원인은 연결 카드와 목록 상태에 표시).</summary>
        private async Task<bool> LoadSnapshotsAsync(ResticRepo repo)
        {
            SnapshotListResult r = await repo.ListSnapshotsAsync();
            if (r.Check.State != RepoState.Ok)
            {
                ShowRepoResult(r.Check, created: false);
                SetSnapStatus("SnapFailed", RepoStatusText.Text);
                return false;
            }
            _snapshots = r.Snapshots;
            if (_snapshots.Count == 0) SetSnapStatus("SnapEmpty");
            else SetSnapStatus("SnapCount", _snapshots.Count, _snapshots.Count(s => !string.IsNullOrEmpty(s.Memo)));
            RenderSnapshots();
            return true;
        }

        private async void OnSnapRefresh(object sender, RoutedEventArgs e)
        {
            if (_snapBusy || _backupBusy || _repoBusy) return;
            if (ResticBundle.ExePath == null) { SetSnapStatus("ResticNotReady"); return; }
            Credentials creds = await ReadCredentialsAsync(needServer: true);
            if (creds == null) { SetSnapStatus("BackupNeedLogin"); return; }
            SetSnapBusy(true);
            SetSnapStatus("SnapLoading");
            try
            {
                if (await LoadSnapshotsAsync(new ResticRepo(_settings.ServerUrl, creds))) SetRepoStatus(DotOk, "RepoOk");
            }
            catch (Exception ex) { SetSnapStatus("SnapFailed", ex.Message); }
            finally { SetSnapBusy(false); }
        }

        private async void OnSnapDelete(object sender, RoutedEventArgs e)
        {
            if (_snapBusy || _backupBusy || _repoBusy) return;
            var rows = SnapshotList.SelectedItems.OfType<SnapshotRow>().ToList();
            if (rows.Count == 0) { SetSnapStatus("SnapDeleteNone"); return; }

            string listText = string.Join("\n", rows.Take(10).Select(r => r.TimeText + "  " + r.ShortId + (r.MemoText.Length > 0 ? "  " + r.MemoText : "")))
                              + (rows.Count > 10 ? "\n..." : "");
            if (MessageBox.Show(this, Loc.Current.F("SnapDeleteConfirm", rows.Count, listText), Loc.Current["AppTitle"],
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            Credentials creds = await ReadCredentialsAsync(needServer: true);
            if (creds == null) { SetSnapStatus("BackupNeedLogin"); return; }
            SetSnapBusy(true);
            SetSnapStatus("SnapDeleting");
            try
            {
                var repo = new ResticRepo(_settings.ServerUrl, creds);
                RepoCheck r = await repo.ForgetAsync(rows.Select(x => x.Id));
                if (r.State != RepoState.Ok)
                {
                    ShowRepoResult(r, created: false);
                    SetSnapStatus("SnapFailed", RepoStatusText.Text);
                    return;
                }
                await LoadSnapshotsAsync(repo);
                SetSnapStatus("SnapDeleted", rows.Count);
            }
            catch (Exception ex) { SetSnapStatus("SnapFailed", ex.Message); }
            finally { SetSnapBusy(false); }
        }

        /// <summary>백업 직후: 목록을 읽고 자동 정리 대상(최신 30개 밖 + 메모 없음)을 지운다. 지운 개수, 실패 시 -1.</summary>
        private async Task<int> ApplyRetentionAsync(ResticRepo repo)
        {
            if (!await LoadSnapshotsAsync(repo)) return -1;
            List<SnapshotInfo> old = ResticRepo.RetentionCandidates(_snapshots);
            if (old.Count == 0) return 0;
            RepoCheck r = await repo.ForgetAsync(old.Select(s => s.Id));
            if (r.State != RepoState.Ok)
            {
                _backupPruneError = r.State == RepoState.Locked ? Loc.Current.F("RepoLocked", r.Detail) : (r.Detail ?? r.State.ToString());
                return -1;
            }
            await LoadSnapshotsAsync(repo);
            return old.Count;
        }

        // ================= 복원 (7단계) =================

        private void OnSnapDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(SnapshotList, d) is ListViewItem)
                OnRestore(sender, e);
        }

        private async void OnRestore(object sender, RoutedEventArgs e)
        {
            if (_snapBusy || _backupBusy || _repoBusy) return;
            var rows = SnapshotList.SelectedItems.OfType<SnapshotRow>().ToList();
            SnapshotInfo snap = rows.Count == 1 ? _snapshots?.FirstOrDefault(s => s.Id == rows[0].Id) : null;
            if (snap == null) { SetSnapStatus("RestoreSelectOne"); return; }

            string path = _settings.WowPath;
            if (string.IsNullOrEmpty(path) || !WowLocator.Inspect(path).Exists) { SetSnapStatus("BackupNeedFolder"); return; }
            if (ResticBundle.ExePath == null) { SetSnapStatus("ResticNotReady"); return; }
            Credentials creds = await ReadCredentialsAsync(needServer: true);
            if (creds == null) { SetSnapStatus("BackupNeedLogin"); return; }

            var repo = new ResticRepo(_settings.ServerUrl, creds);
            var win = new RestoreWindow(repo, snap, path) { Owner = this };
            win.ShowDialog();
            if (!win.Restored) return;

            // 복원 뒤: 백업 대상을 다시 훑고, 목록에 "복원 전 자동 백업"이 보이게 다시 읽는다
            RefreshWow();
            StartScan();
            SetSnapBusy(true);
            SetSnapStatus("SnapLoading");
            try { await LoadSnapshotsAsync(repo); }
            catch (Exception ex) { SetSnapStatus("SnapFailed", ex.Message); }
            finally { SetSnapBusy(false); }
        }

        // ================= 이벤트 =================

        private void OnAbout(object sender, RoutedEventArgs e)
        {
            // 클릭 처리가 끝난 뒤에 연다 (Hyperlink의 자동화 Invoke가 모달 창이 닫힐 때까지 막히지 않게)
            Dispatcher.BeginInvoke(new Action(() => new AboutWindow { Owner = this }.ShowDialog()));
        }

        private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_settings == null) return;   // InitializeComponent 중
            string lang = (LanguageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "ko";
            if (lang == _settings.Language) return;
            _settings.Language = lang;
            SaveSettings();
            Loc.Current.Lang = lang;
        }

        private void OnAutoFind(object sender, RoutedEventArgs e)
        {
            AutoFind(showMessages: true);
            RefreshWow();
            StartScan();
        }

        private void OnPickFolder(object sender, RoutedEventArgs e)
        {
            IntPtr owner = new WindowInteropHelper(this).Handle;
            string picked = FolderPicker.Pick(owner, Loc.Current["PickTitle"], _settings.WowPath);
            if (picked == null) return;

            string forever = WowLocator.Normalize(picked);
            if (forever == null)
            {
                Notice(Loc.Current["PickInvalid"], MessageBoxImage.Warning);
                return;
            }
            SetWowPath(forever);
            RefreshWow();
            StartScan();
        }

        private void OnOpenFolder(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_settings.WowPath))
                Process.Start("explorer.exe", "\"" + _settings.WowPath + "\"");
        }

        private void OnRefreshTargets(object sender, RoutedEventArgs e)
        {
            RefreshWow();
            StartScan();
        }
    }
}
