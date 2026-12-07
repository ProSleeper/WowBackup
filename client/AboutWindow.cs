using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WowBackup.Core;

namespace WowBackup
{
    /// <summary>
    /// 정보 창: 버전, restic 버전, 설정 파일 위치, 소스 주소, 제3자 고지(restic BSD 라이선스).
    /// exe만 따로 배포되므로 restic 라이선스 고지를 프로그램 안에서 보여 준다.
    /// About window: versions, settings file, source link and bundled third-party notices.
    /// </summary>
    public sealed class AboutWindow : Window
    {
        public const string SourceUrl = "https://github.com/ProSleeper/WowBackup";

        public AboutWindow()
        {
            Loc t = Loc.Current;
            Title = t["AboutTitle"];
            Width = 620; Height = 560; MinWidth = 480; MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7));
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
            FontSize = 13;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var muted = (Brush)Application.Current.FindResource("Muted");
            var root = new DockPanel { Margin = new Thickness(20) };

            // 머리: 아이콘 + 이름 + 버전
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var icon = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            try { icon.Source = BitmapFrame.Create(new Uri("pack://application:,,,/Resources/app.ico")); } catch { }
            DockPanel.SetDock(icon, Dock.Left);
            head.Children.Add(icon);
            var names = new StackPanel();
            names.Children.Add(new TextBlock { Text = t["AppTitle"], FontSize = 20, FontWeight = FontWeights.SemiBold });
            names.Children.Add(new TextBlock { Text = t.F("AboutVersion", AppVersion, ResticBundle.Version ?? "?"), Foreground = muted, Margin = new Thickness(0, 3, 0, 0) });
            var src = new TextBlock { Margin = new Thickness(0, 3, 0, 0) };
            var link = new Hyperlink(new Run(SourceUrl)) { NavigateUri = new Uri(SourceUrl) };
            link.RequestNavigate += (_, e) => { try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { } };
            src.Inlines.Add(new Run(t["AboutSource"] + "  "));
            src.Inlines.Add(link);
            names.Children.Add(src);
            names.Children.Add(new TextBlock
            {
                Text = t.F("AboutSettingsFile", AppSettings.FilePath ?? "-"),
                Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0)
            });
            head.Children.Add(names);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            // 아래: 닫기
            var close = new Button { Content = t["Close"], IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            close.Click += (_, __) => Close();
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);

            // 고지
            var label = new TextBlock { Text = t["AboutNotices"], FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(label, Dock.Top);
            root.Children.Add(label);
            root.Children.Add(new TextBox
            {
                Name = "NoticesBox",
                Text = ReadNotices(),
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas, Malgun Gothic"),
                FontSize = 12,
                Padding = new Thickness(6),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD5, 0xDC))
            });

            Content = root;
        }

        public static string AppVersion =>
            typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

        private static string ReadNotices()
        {
            try
            {
                using (Stream s = typeof(AboutWindow).Assembly.GetManifestResourceStream("THIRD-PARTY-NOTICES.md"))
                using (var r = new StreamReader(s))
                    return r.ReadToEnd().Replace("```text", "").Replace("```", "").Trim();
            }
            catch
            {
                return SourceUrl + "/blob/main/THIRD-PARTY-NOTICES.md";
            }
        }
    }
}
