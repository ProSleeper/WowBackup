using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WowBackup.Core;

namespace WowBackup
{
    /// <summary>
    /// 백업 하나를 골라 애드온·WTF를 항목별로 복원하는 창.
    /// 순서: 내용 읽기(restic ls) → 고르기 → 게임 실행 확인 → 복원 전 자동 백업 → restic restore(작업 폴더) → 항목별 교체.
    /// </summary>
    public partial class RestoreWindow : Window
    {
        /// <summary>트리의 체크 상자 한 줄. 부모를 체크하면 자식 전체, 자식 일부만 체크되면 부모는 중간 상태.</summary>
        public sealed class PickNode : INotifyPropertyChanged
        {
            public string Label { get; set; }
            public string Kind { get; set; }               // addon / character / other (요약 개수용)
            public string Name { get; set; }               // 확인 창에 보여 줄 이름
            public List<string> Items { get; } = new List<string>();   // 이 줄을 고르면 복원할 항목 (_forever_ 기준 상대 경로)
            public ObservableCollection<PickNode> Children { get; } = new ObservableCollection<PickNode>();
            public PickNode Parent { get; private set; }
            public bool IsExpanded { get; set; }
            public event PropertyChangedEventHandler PropertyChanged;
            public static event Action AnyChanged;

            private bool? _checked = false;
            public bool? IsChecked
            {
                get => _checked;
                set => Set(value ?? false, down: true, up: true);   // 사용자가 누르면 중간 상태 없이 켜기/끄기
            }

            public PickNode Add(PickNode child)
            {
                child.Parent = this;
                Children.Add(child);
                return child;
            }

            private void Set(bool? value, bool down, bool up)
            {
                if (_checked == value) return;
                _checked = value;
                if (down && value.HasValue) foreach (PickNode c in Children) c.Set(value, true, false);
                if (up) Parent?.Recompute();
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                AnyChanged?.Invoke();
            }

            private void Recompute()
            {
                bool? state = Children.All(c => c.IsChecked == true) ? true
                            : Children.All(c => c.IsChecked == false) ? false : (bool?)null;
                Set(state, down: false, up: true);
            }

            public IEnumerable<PickNode> CheckedLeaves()
            {
                if (Children.Count == 0) { if (_checked == true) yield return this; yield break; }
                foreach (PickNode c in Children)
                    foreach (PickNode leaf in c.CheckedLeaves()) yield return leaf;
            }
        }

        private readonly ResticRepo _repo;
        private readonly SnapshotInfo _snap;
        private readonly string _forever;
        private readonly List<PickNode> _roots = new List<PickNode>();
        private List<string> _extraAddOns = new List<string>();
        private bool _busy, _applying;
        private CancellationTokenSource _cts;

        /// <summary>복원을 끝까지 했으면 true (메인 창이 백업 대상·목록을 다시 읽는다)</summary>
        public bool Restored { get; private set; }

        public RestoreWindow(ResticRepo repo, SnapshotInfo snap, string forever)
        {
            InitializeComponent();
            _repo = repo;
            _snap = snap;
            _forever = forever;
            string memo = snap.Memo ?? (snap.IsPreRestore ? Loc.Current["SnapPreRestore"] : "");
            SnapshotText.Text = Loc.Current.F("RestoreFrom", TimeText(snap), snap.Host, snap.ShortId) + (memo.Length > 0 ? " · " + memo : "");
            DeleteExtraBox.Content = Loc.Current["RestoreDeleteExtraNone"];
            PickNode.AnyChanged += OnNodeChanged;
            Closed += (_, __) => PickNode.AnyChanged -= OnNodeChanged;
            Loaded += async (_, __) => await LoadAsync();
        }

        private static string TimeText(SnapshotInfo s) => s.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

        // ================= 내용 읽기 =================

        private async Task LoadAsync()
        {
            StatusText.Text = Loc.Current["RestoreLoading"];
            RunProgressBar.Visibility = Visibility.Visible;
            RunProgressBar.IsIndeterminate = true;
            try
            {
                SnapshotContentsResult r = await _repo.ListContentsAsync(_snap.Id);
                if (r.Check.State != RepoState.Ok) { StatusText.Text = Loc.Current.F("RestoreLoadFailed", Describe(r.Check)); return; }
                if (r.Contents.IsEmpty) { StatusText.Text = Loc.Current["RestoreEmptySnapshot"]; return; }
                BuildTrees(r.Contents);
                StatusText.Text = "";
                StartButton.IsEnabled = SelectAllButton.IsEnabled = SelectNoneButton.IsEnabled = true;
                UpdateSummary();
            }
            catch (Exception ex)
            {
                StatusText.Text = Loc.Current.F("RestoreLoadFailed", ex.Message);
            }
            finally
            {
                RunProgressBar.Visibility = Visibility.Collapsed;
            }
        }

        private void BuildTrees(SnapshotContents c)
        {
            string localAddOns = Path.Combine(_forever, "Interface", "AddOns");
            var local = Directory.Exists(localAddOns)
                ? new HashSet<string>(Directory.GetDirectories(localAddOns).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var addOnRoot = new PickNode { Label = Loc.Current.F("RestoreAddOnsRoot", c.AddOns.Count), IsExpanded = true, Kind = "group" };
            foreach (string a in c.AddOns.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var n = addOnRoot.Add(new PickNode
                {
                    Label = local.Contains(a) ? a : Loc.Current.F("RestoreNotHere", a),
                    Kind = "addon",
                    Name = a,
                });
                n.Items.Add(SnapshotContents.AddOnRel(a));
            }
            var addOnSet = new HashSet<string>(c.AddOns, StringComparer.OrdinalIgnoreCase);
            _extraAddOns = local.Where(x => !addOnSet.Contains(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            DeleteExtraBox.IsEnabled = _extraAddOns.Count > 0;
            DeleteExtraBox.Content = _extraAddOns.Count > 0 ? Loc.Current.F("RestoreDeleteExtra", _extraAddOns.Count) : Loc.Current["RestoreDeleteExtraNone"];
            if (_extraAddOns.Count > 0) DeleteExtraBox.ToolTip = string.Join("\n", _extraAddOns);

            var wtfRoot = new PickNode { Label = Loc.Current["RestoreWtfRoot"], IsExpanded = true, Kind = "group" };
            if (c.WtfRootItems.Count > 0)
            {
                var n = wtfRoot.Add(new PickNode { Label = Loc.Current.F("RestoreWtfCommon", c.WtfRootItems.Count), Kind = "other", Name = Loc.Current["RestoreWtfCommonName"] });
                n.Items.AddRange(c.WtfRootItems);
            }
            foreach (WtfAccount acc in c.Accounts.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                var accNode = wtfRoot.Add(new PickNode { Label = Loc.Current.F("RestoreAccount", acc.Name), IsExpanded = true, Kind = "group" });
                if (acc.CommonItems.Count > 0)
                {
                    var n = accNode.Add(new PickNode
                    {
                        Label = Loc.Current.F("RestoreAccountCommon", acc.CommonItems.Count),
                        Kind = "other",
                        Name = Loc.Current.F("RestoreAccountCommonName", acc.Name),
                    });
                    n.Items.AddRange(acc.CommonItems);
                }
                foreach (WtfRealm realm in acc.Realms.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var realmNode = accNode.Add(new PickNode { Label = Loc.Current.F("RestoreRealm", realm.Name), IsExpanded = true, Kind = "group" });
                    foreach (string ch in realm.Characters.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        var n = realmNode.Add(new PickNode { Label = ch, Kind = "character", Name = ch + " - " + realm.Name });
                        n.Items.Add(SnapshotContents.CharacterRel(acc.Name, realm.Name, ch));
                    }
                    if (realmNode.Children.Count == 0) accNode.Children.Remove(realmNode);
                }
                if (accNode.Children.Count == 0) wtfRoot.Children.Remove(accNode);
            }

            _roots.Clear();
            if (addOnRoot.Children.Count > 0) _roots.Add(addOnRoot);
            if (wtfRoot.Children.Count > 0) _roots.Add(wtfRoot);
            AddOnTree.ItemsSource = addOnRoot.Children.Count > 0 ? new[] { addOnRoot } : new PickNode[0];
            WtfTree.ItemsSource = wtfRoot.Children.Count > 0 ? new[] { wtfRoot } : new PickNode[0];
        }

        private List<PickNode> Selected() => _roots.SelectMany(r => r.CheckedLeaves()).ToList();
        private bool DeleteExtra => DeleteExtraBox.IsEnabled && DeleteExtraBox.IsChecked == true;

        private void OnNodeChanged() => UpdateSummary();
        private void OnSelectionChanged(object sender, RoutedEventArgs e) => UpdateSummary();

        private void UpdateSummary()
        {
            if (SummaryText == null) return;
            List<PickNode> sel = Selected();
            string text = Loc.Current.F("RestoreSummary", sel.Count(n => n.Kind == "addon"), sel.Count(n => n.Kind == "character"),
                sel.Count(n => n.Kind == "other"));
            if (DeleteExtra) text += Loc.Current.F("RestoreSummaryDelete", _extraAddOns.Count);
            SummaryText.Text = text;
        }

        private void OnSelectAll(object sender, RoutedEventArgs e) { foreach (PickNode r in _roots) r.IsChecked = true; }
        private void OnSelectNone(object sender, RoutedEventArgs e) { foreach (PickNode r in _roots) r.IsChecked = false; }

        // ================= 복원 =================

        private void SetBusy(bool busy)
        {
            _busy = busy;
            StartButton.IsEnabled = SelectAllButton.IsEnabled = SelectNoneButton.IsEnabled = !busy;
            AddOnTree.IsEnabled = WtfTree.IsEnabled = !busy;
            DeleteExtraBox.IsEnabled = !busy && _extraAddOns.Count > 0;
            CloseButton.IsEnabled = !busy;
            CancelRunButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            CancelRunButton.IsEnabled = busy;
            RunProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            RunProgressBar.IsIndeterminate = busy;
            RunProgressBar.Value = 0;
        }

        private IProgress<BackupProgress> ProgressTo(Func<BackupProgress, string> format) => new Progress<BackupProgress>(p =>
        {
            if (!_busy || _cts == null || _cts.IsCancellationRequested || p.TotalFiles == 0) return;
            RunProgressBar.IsIndeterminate = false;
            RunProgressBar.Value = Math.Min(100, p.Percent * 100);
            StatusText.Text = format(p);
        });

        private async void OnStart(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            List<PickNode> sel = Selected();
            bool deleteExtra = DeleteExtra;
            if (sel.Count == 0 && !deleteExtra) { StatusText.Text = Loc.Current["RestoreNothing"]; return; }

            string game = GameGuard.FindRunningGame(_forever);
            if (game != null) { StatusText.Text = Loc.Current.F("BackupGameRunning", game); return; }

            var names = sel.Select(n => "· " + n.Name).ToList();
            string listText = string.Join("\n", names.Take(12)) + (names.Count > 12 ? "\n· ... (+" + (names.Count - 12) + ")" : "");
            if (deleteExtra)
                listText += Loc.Current.F("RestoreConfirmDelete", _extraAddOns.Count,
                    string.Join(", ", _extraAddOns.Take(8)) + (_extraAddOns.Count > 8 ? ", ..." : ""));
            if (MessageBox.Show(this, Loc.Current.F("RestoreConfirm", TimeText(_snap), listText.TrimStart('\n')), Loc.Current["RestoreTitle"],
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            string leftover;
            try { leftover = RestoreApplier.Prepare(_forever); }
            catch (Exception ex) { StatusText.Text = Loc.Current.F("RestoreFailed", ex.Message); return; }
            if (leftover != null) { StatusText.Text = Loc.Current.F("RestoreLeftover", leftover); return; }

            List<string> items = sel.SelectMany(n => n.Items).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            List<string> deletes = deleteExtra ? _extraAddOns.Select(SnapshotContents.AddOnRel).ToList() : new List<string>();
            bool succeeded = false;
            _cts = new CancellationTokenSource();
            SetBusy(true);
            try
            {
                // 1) 복원 전 자동 백업 (지금 있는 것이 없으면 건너뜀)
                string preId = null;
                if (BackupTargets.RelativePaths.Any(rel => Directory.Exists(Path.Combine(_forever, rel))))
                {
                    StatusText.Text = Loc.Current["RestorePreBackup"];
                    BackupResult b = await _repo.BackupAsync(_forever, new[] { ResticRepo.AppTag, ResticRepo.PreRestoreTag },
                        ProgressTo(p => Loc.Current.F("RestorePreBackupProgress", p.Percent * 100, p.FilesDone, p.TotalFiles)), _cts.Token);
                    if (b.Cancelled) { StatusText.Text = Loc.Current["RestoreCancelled"]; return; }
                    if (b.Check.State != RepoState.Ok) { StatusText.Text = Loc.Current.F("RestorePreBackupFailed", Describe(b.Check)); return; }
                    preId = b.SnapshotId.Substring(0, 8);
                }

                // 2) 고른 항목을 작업 폴더에 받기
                StatusText.Text = Loc.Current["RestoreDownloading"];
                RunProgressBar.IsIndeterminate = true;
                if (items.Count > 0)
                {
                    RestoreResult r = await _repo.RestoreAsync(_snap.Id, items, RestoreApplier.NewDir(_forever),
                        ProgressTo(p => Loc.Current.F("RestoreProgress", p.Percent * 100, p.FilesDone, p.TotalFiles,
                            BackupTargets.FormatBytes(p.BytesDone), BackupTargets.FormatBytes(p.TotalBytes))), _cts.Token);
                    if (r.Cancelled) { StatusText.Text = Loc.Current["RestoreCancelled"]; return; }
                    if (r.Check.State != RepoState.Ok) { StatusText.Text = Loc.Current.F("RestoreFailed", Describe(r.Check)); return; }
                }

                // 3) 교체 (여기부터는 취소하지 않는다 — 중간에 멈추면 반쯤 바뀐 상태가 되므로)
                _applying = true;
                CancelRunButton.IsEnabled = false;
                RunProgressBar.IsIndeterminate = true;
                StatusText.Text = Loc.Current["RestoreApplying"];
                var (replaced, deleted) = await Task.Run(() => RestoreApplier.Apply(_forever, items, deletes));
                succeeded = true;
                Restored = true;
                string del = deleted > 0 ? Loc.Current.F("RestoreDoneDeleted", deleted) : "";
                StatusText.Text = preId != null ? Loc.Current.F("RestoreDone", replaced, del, preId) : Loc.Current.F("RestoreDoneNoPre", replaced, del);
            }
            catch (Exception ex)
            {
                StatusText.Text = Loc.Current.F("RestoreFailed", ex.Message);
            }
            finally
            {
                _applying = false;
                RestoreApplier.Cleanup(_forever, succeeded);
                _cts.Dispose();
                _cts = null;
                SetBusy(false);
            }
        }

        private string Describe(RepoCheck c)
        {
            switch (c.State)
            {
                case RepoState.WrongPassword: return Loc.Current["RepoWrongPassword"];
                case RepoState.Unauthorized: return Loc.Current["RepoUnauthorized"];
                case RepoState.Unreachable: return Loc.Current.F("RepoUnreachable", c.Detail);
                case RepoState.NotFound: return Loc.Current["RepoNotFound"];
                case RepoState.Locked: return Loc.Current.F("RepoLocked", c.Detail);
                default: return c.Detail ?? c.State.ToString();
            }
        }

        private void OnCancelRun(object sender, RoutedEventArgs e)
        {
            if (_cts == null || _applying) return;
            CancelRunButton.IsEnabled = false;
            StatusText.Text = Loc.Current["RestoreCancelling"];
            _cts.Cancel();
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_applying) { e.Cancel = true; return; }   // 폴더 교체 중에는 닫지 않는다
            if (_busy) _cts?.Cancel();
            base.OnClosing(e);
        }
    }
}
