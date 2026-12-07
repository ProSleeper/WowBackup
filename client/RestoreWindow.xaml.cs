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
            public string Account { get; set; }            // 계정 공용·캐릭터 줄: 백업 안 계정 이름 (8단계 위치 연결용)
            public string Realm { get; set; }              // 캐릭터 줄: 서버
            public string Character { get; set; }          // 캐릭터 줄: 캐릭터 이름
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

        /// <summary>복원 위치 목록의 선택지 하나: 이 PC의 계정, 또는 (계정 안의) 서버/캐릭터.</summary>
        public sealed class MapOption
        {
            public string Label { get; set; }
            public string Account { get; set; }
            public string Realm { get; set; }
            public string Character { get; set; }
            public override string ToString() => Label;
        }

        /// <summary>복원 위치 한 줄: 백업의 계정(또는 캐릭터) → 이 PC의 어디로.</summary>
        public sealed class MapRow : INotifyPropertyChanged
        {
            public string Label { get; set; }
            public Thickness Indent { get; set; }
            public double LabelWidth => 230 - Indent.Left;   // 들여써도 오른쪽 선택 상자는 같은 줄에 맞춤
            public bool IsAccount { get; set; }
            public string SourceAccount { get; set; }
            public string SourceRealm { get; set; }
            public string SourceCharacter { get; set; }
            public List<MapOption> Options { get; } = new List<MapOption>();
            public Action<MapRow> Changed;
            public event PropertyChangedEventHandler PropertyChanged;

            private MapOption _target;
            public MapOption Target
            {
                get => _target;
                set
                {
                    if (value == null || value == _target) return;
                    _target = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Target)));
                    Changed?.Invoke(this);
                }
            }
        }

        private readonly ResticRepo _repo;
        private readonly SnapshotInfo _snap;
        private readonly string _forever;
        private readonly List<PickNode> _roots = new List<PickNode>();
        private SnapshotContents _contents;
        // 이 PC의 WTF\Account: 계정 → (서버, 캐릭터) 목록
        private Dictionary<string, List<(string realm, string character)>> _local =
            new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
        // 사용자가 고른 복원 위치 (선택이 바뀌어 목록을 다시 만들어도 유지)
        private readonly Dictionary<string, string> _accountTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (string realm, string character)> _charTargets =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        private bool _refreshQueued;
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
                _contents = r.Contents;
                _local = ScanLocalAccounts();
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
                        Account = acc.Name,
                    });
                    n.Items.AddRange(acc.CommonItems);
                }
                foreach (WtfRealm realm in acc.Realms.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
                {
                    var realmNode = accNode.Add(new PickNode { Label = Loc.Current.F("RestoreRealm", realm.Name), IsExpanded = true, Kind = "group" });
                    foreach (string ch in realm.Characters.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        var n = realmNode.Add(new PickNode
                        {
                            Label = ch, Kind = "character", Name = ch + " - " + realm.Name,
                            Account = acc.Name, Realm = realm.Name, Character = ch,
                        });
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

        // 모두 선택 등으로 체크가 수십 번 바뀌어도 화면 갱신은 한 번만
        private void OnNodeChanged()
        {
            if (_refreshQueued) return;
            _refreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { _refreshQueued = false; RebuildMap(); UpdateSummary(); }),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OnSelectionChanged(object sender, RoutedEventArgs e) => UpdateSummary();

        // ================= 복원 위치 (8단계: 다른 PC·다른 캐릭터로) =================

        /// <summary>이 PC의 WTF\Account 아래 계정 → (서버, 캐릭터) 목록</summary>
        private Dictionary<string, List<(string realm, string character)>> ScanLocalAccounts()
        {
            var result = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
            string accounts = Path.Combine(_forever, "WTF", "Account");
            if (!Directory.Exists(accounts)) return result;
            try
            {
                foreach (string acc in Directory.GetDirectories(accounts))
                {
                    string accName = Path.GetFileName(acc);
                    if (accName.Equals("SavedVariables", StringComparison.OrdinalIgnoreCase)) continue;
                    var chars = new List<(string, string)>();
                    foreach (string realm in Directory.GetDirectories(acc))
                    {
                        string realmName = Path.GetFileName(realm);
                        if (realmName.Equals("SavedVariables", StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (string ch in Directory.GetDirectories(realm)) chars.Add((realmName, Path.GetFileName(ch)));
                    }
                    result[accName] = chars.OrderBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)
                                           .ThenBy(x => x.Item2, StringComparer.OrdinalIgnoreCase).ToList();
                }
            }
            catch { /* 읽을 수 없으면 같은 이름으로만 복원 */ }
            return result;
        }

        /// <summary>
        /// 기본 복원 계정: 이 PC에 같은 이름이 있으면 그것, 없고 백업·이 PC 모두 계정이 하나뿐이면 이 PC의 그 계정
        /// (PC마다 계정 폴더 이름만 다른 흔한 경우), 아니면 같은 이름으로 새로 만듦.
        /// </summary>
        private string DefaultAccount(string source)
        {
            if (_local.ContainsKey(source)) return _local.Keys.First(k => k.Equals(source, StringComparison.OrdinalIgnoreCase));
            if (_local.Count == 1 && _contents != null && _contents.Accounts.Count == 1) return _local.Keys.First();
            return source;
        }

        private string TargetAccount(string source) =>
            _accountTargets.TryGetValue(source, out string t) ? t : DefaultAccount(source);

        private (string realm, string character) TargetCharacter(PickNode n) =>
            _charTargets.TryGetValue(n.Account + "/" + n.Realm + "/" + n.Character, out var t) ? t : (n.Realm, n.Character);

        private bool LocalHasCharacter(string account, string realm, string character) =>
            _local.TryGetValue(account, out var list) && list.Any(x =>
                x.realm.Equals(realm, StringComparison.OrdinalIgnoreCase) && x.character.Equals(character, StringComparison.OrdinalIgnoreCase));

        /// <summary>고른 계정 공용·캐릭터에 대해 "백업 → 이 PC" 목록을 만든다. 고른 WTF 계정 항목이 없으면 숨긴다.</summary>
        private void RebuildMap()
        {
            if (MapList == null) return;
            List<PickNode> sel = Selected().Where(n => n.Account != null).ToList();
            if (sel.Count == 0) { MapPanel.Visibility = Visibility.Collapsed; MapList.ItemsSource = null; return; }

            var rows = new List<MapRow>();
            foreach (var group in sel.GroupBy(n => n.Account, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                string src = group.Key, target = TargetAccount(src);
                var accRow = new MapRow { Label = Loc.Current.F("RestoreAccount", src), IsAccount = true, SourceAccount = src, Indent = new Thickness(0) };
                foreach (string acc in _local.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                    accRow.Options.Add(new MapOption { Label = Loc.Current.F("RestoreAccount", acc), Account = acc });
                if (!_local.ContainsKey(src))
                    accRow.Options.Insert(0, new MapOption { Label = Loc.Current.F("RestoreMapNew", Loc.Current.F("RestoreAccount", src)), Account = src });
                accRow.Target = accRow.Options.First(o => o.Account.Equals(target, StringComparison.OrdinalIgnoreCase));
                accRow.Changed = OnAccountTargetChanged;
                rows.Add(accRow);

                foreach (PickNode ch in group.Where(n => n.Kind == "character"))
                {
                    var row = new MapRow
                    {
                        Label = ch.Name, SourceAccount = src, SourceRealm = ch.Realm, SourceCharacter = ch.Character,
                        Indent = new Thickness(16, 0, 0, 0),
                    };
                    string same = ch.Realm + " / " + ch.Character;
                    row.Options.Add(new MapOption
                    {
                        Label = Loc.Current.F("RestoreMapSame", LocalHasCharacter(target, ch.Realm, ch.Character) ? same : Loc.Current.F("RestoreMapNew", same)),
                        Account = target, Realm = ch.Realm, Character = ch.Character,
                    });
                    if (_local.TryGetValue(target, out var localChars))
                        foreach (var (realm, character) in localChars)
                            if (!(realm.Equals(ch.Realm, StringComparison.OrdinalIgnoreCase) && character.Equals(ch.Character, StringComparison.OrdinalIgnoreCase)))
                                row.Options.Add(new MapOption { Label = realm + " / " + character, Account = target, Realm = realm, Character = character });
                    var (tr, tc) = TargetCharacter(ch);
                    row.Target = row.Options.FirstOrDefault(o => o.Realm.Equals(tr, StringComparison.OrdinalIgnoreCase) && o.Character.Equals(tc, StringComparison.OrdinalIgnoreCase))
                                 ?? row.Options[0];
                    row.Changed = OnCharacterTargetChanged;
                    rows.Add(row);
                }
            }
            MapList.ItemsSource = rows;
            MapPanel.Visibility = Visibility.Visible;
        }

        private void OnAccountTargetChanged(MapRow row)
        {
            _accountTargets[row.SourceAccount] = row.Target.Account;
            // 계정이 바뀌면 그 계정의 캐릭터 선택지도 바뀌므로 캐릭터 위치는 같은 이름으로 되돌린다
            foreach (string key in _charTargets.Keys.Where(k => k.StartsWith(row.SourceAccount + "/", StringComparison.OrdinalIgnoreCase)).ToList())
                _charTargets.Remove(key);
            Dispatcher.BeginInvoke(new Action(RebuildMap), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OnCharacterTargetChanged(MapRow row) =>
            _charTargets[row.SourceAccount + "/" + row.SourceRealm + "/" + row.SourceCharacter] = (row.Target.Realm, row.Target.Character);

        /// <summary>고른 항목 → (백업 안 경로, 이 PC에 넣을 경로). 확인 창에 보일 이름도 함께.</summary>
        private List<(PickNode node, string label, List<KeyValuePair<string, string>> items)> Plan(List<PickNode> sel)
        {
            var plan = new List<(PickNode, string, List<KeyValuePair<string, string>>)>();
            foreach (PickNode n in sel)
            {
                var items = new List<KeyValuePair<string, string>>();
                string label = n.Name;
                if (n.Kind == "character")
                {
                    string acc = TargetAccount(n.Account);
                    var (realm, character) = TargetCharacter(n);
                    string dst = SnapshotContents.CharacterRel(acc, realm, character);
                    items.Add(new KeyValuePair<string, string>(n.Items[0], dst));
                    if (!dst.Equals(n.Items[0], StringComparison.OrdinalIgnoreCase))
                        label = Loc.Current.F("RestoreMapArrow", n.Name, acc + " / " + realm + " / " + character);
                }
                else if (n.Account != null)
                {
                    string acc = TargetAccount(n.Account);
                    string srcRoot = SnapshotContents.AccountRel(n.Account), dstRoot = SnapshotContents.AccountRel(acc);
                    foreach (string rel in n.Items) items.Add(new KeyValuePair<string, string>(rel, dstRoot + rel.Substring(srcRoot.Length)));
                    if (!acc.Equals(n.Account, StringComparison.OrdinalIgnoreCase))
                        label = Loc.Current.F("RestoreMapArrow", n.Name, Loc.Current.F("RestoreAccount", acc));
                }
                else
                {
                    foreach (string rel in n.Items) items.Add(new KeyValuePair<string, string>(rel, rel));
                }
                plan.Add((n, label, items));
            }
            return plan;
        }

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
            AddOnTree.IsEnabled = WtfTree.IsEnabled = MapList.IsEnabled = !busy;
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

            var plan = Plan(sel);
            List<KeyValuePair<string, string>> pairs = plan.SelectMany(x => x.items).ToList();
            string dup = pairs.GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).FirstOrDefault();
            if (dup != null) { StatusText.Text = Loc.Current.F("RestoreMapDuplicate", dup); return; }

            var names = plan.Select(x => "· " + x.label).ToList();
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

            List<string> items = pairs.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
                var (replaced, deleted) = await Task.Run(() => RestoreApplier.Apply(_forever, pairs, deletes));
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
