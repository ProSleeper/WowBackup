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
            string ver = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            VersionText.Text = Loc.Current.F("AppVersion", ver);
            ResticStatusText.Text = Loc.Current.F(_resticKey, _resticArg);
            RefreshWow();
            RenderTargets();
            RenderRepoStatus();
            RenderBackupStatus();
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
                RepoCheck result = await new ResticRepo(_settings.ServerUrl, creds).CheckAsync();
                ShowRepoResult(result, created: false);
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
            if (_backupFileErrors > 0 && _backupKey == "BackupDone") text += Loc.Current.F("BackupPartial", _backupFileErrors);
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
            SetRepoBusy(busy);
            if (!busy) RepoInitButton.IsEnabled = _repoKey == "RepoNotFound";
        }

        private async void OnBackup(object sender, RoutedEventArgs e)
        {
            if (_backupBusy || _repoBusy) return;
            _backupFileErrors = 0;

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
                BackupResult r = await new ResticRepo(_settings.ServerUrl, creds).BackupAsync(path, tags, progress, _backupCts.Token);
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

        // ================= 이벤트 =================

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
