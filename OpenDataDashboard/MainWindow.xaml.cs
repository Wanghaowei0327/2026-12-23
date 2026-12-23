using Microsoft.Win32;
using OpenDataDashboard.Models;
using OpenDataDashboard.Services;
using ScottPlot;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OpenDataDashboard;

public partial class MainWindow : Window
{
    private readonly OpenDataService _service = new();
    private readonly ObservableCollection<DashboardRecord> _bikes = new();
    private readonly ObservableCollection<DashboardRecord> _parking = new();
    private readonly ObservableCollection<DashboardRecord> _river = new();
    private bool _isRefreshing;
    private readonly DispatcherTimer _bikeTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _parkingTimer = new() { Interval = TimeSpan.FromMinutes(3) };
    private readonly DispatcherTimer _riverTimer = new() { Interval = TimeSpan.FromMinutes(10) };

    public MainWindow()
    {
        InitializeComponent();
        CountyBox.ItemsSource = new[] { "全部縣市" }.Concat(OpenDataService.Counties).ToArray();
        CountyBox.SelectedIndex = 0;
        BikeGrid.ItemsSource = _bikes;
        ParkingGrid.ItemsSource = _parking;
        RiverGrid.ItemsSource = _river;
        Loaded += async (_, _) =>
        {
            await RefreshAllAsync();
            var captureTarget = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith("--capture-screenshot=", StringComparison.OrdinalIgnoreCase));
            if (captureTarget is not null)
            {
                var captureTab = captureTarget.Split('=', 2)[1].ToLowerInvariant();
                DataTabs.SelectedIndex = captureTab switch { "parking" => 1, "river" => 2, _ => 0 };
                RefreshActiveView();
                await Task.Delay(1200);
                var fileName = captureTab is "parking" or "river" or "youbike" ? $"dashboard-{captureTab}.png" : "dashboard-youbike.png";
                SaveWindowPng(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "docs", "screenshots", fileName)));
                Application.Current.Shutdown();
            }
        };
        _bikeTimer.Tick += async (_, _) => await RefreshOneAsync("YouBike", () => _service.GetYouBikeAsync(), _bikes);
        _parkingTimer.Tick += async (_, _) => await RefreshOneAsync("停車位", () => _service.GetParkingAsync(), _parking);
        _riverTimer.Tick += async (_, _) => await RefreshOneAsync("河川水位", () => _service.GetRiverAsync(), _river);
        Loaded += (_, _) => { _bikeTimer.Start(); _parkingTimer.Start(); _riverTimer.Start(); };
        Closed += (_, _) => { _bikeTimer.Stop(); _parkingTimer.Stop(); _riverTimer.Stop(); };
    }

    private async void RefreshAll_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async void TdxSettings_Click(object sender, RoutedEventArgs e)
    {
        var saved = TdxAccess.LoadCredentials();
        var idBox = new TextBox { Text = saved?.ClientId ?? "", Margin = new Thickness(0, 4, 0, 12), MinWidth = 390 };
        var secretBox = new PasswordBox { Password = saved?.ClientSecret ?? "", Margin = new Thickness(0, 4, 0, 14) };
        var info = new TextBlock
        {
            Text = "TDX 免費會員金鑰可啟用全縣市公共自行車與路外停車資料。請在 TDX 會員中心建立 Client ID / Client Secret；金鑰只保存在這台電腦的使用者資料夾，不要貼到聊天或 GitHub。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Foreground = Brushes.DimGray
        };
        var save = new Button { Content = "儲存並重新讀取", MinWidth = 140 };
        var clear = new Button { Content = "清除金鑰", Background = Brushes.Gray, MinWidth = 100 };
        var dialog = new Window
        {
            Title = "TDX 全台資料 API 設定", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Background = Brushes.White,
            Content = new StackPanel { Margin = new Thickness(22), Children =
            {
                info,
                new TextBlock { Text = "Client ID", FontWeight = FontWeights.SemiBold }, idBox,
                new TextBlock { Text = "Client Secret", FontWeight = FontWeights.SemiBold }, secretBox,
                new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Children = { clear, save } }
            } }
        };
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(idBox.Text) || string.IsNullOrWhiteSpace(secretBox.Password))
            {
                MessageBox.Show(dialog, "請輸入 Client ID 和 Client Secret。", "金鑰尚未完整", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            TdxAccess.SaveCredentials(idBox.Text, secretBox.Password);
            dialog.DialogResult = true;
            dialog.Close();
        };
        clear.Click += (_, _) =>
        {
            TdxAccess.ClearCredentials();
            dialog.DialogResult = false;
            dialog.Close();
        };
        if (dialog.ShowDialog() == true) await RefreshAllAsync();
    }

    private async Task RefreshAllAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        StatusText.Text = "正在讀取三個資料來源…";
        try
        {
            var jobs = new (string Name, Func<Task<List<DashboardRecord>>> Load, ObservableCollection<DashboardRecord> Target)[]
            {
                ("YouBike", () => _service.GetYouBikeAsync(), _bikes),
                ("停車位", () => _service.GetParkingAsync(), _parking),
                ("河川水位", () => _service.GetRiverAsync(), _river)
            };
            var results = await Task.WhenAll(jobs.Select(async job =>
            {
                try { return (job.Name, Data: await job.Load(), Error: (string?)null, Target: job.Target); }
                catch (Exception ex) { return (job.Name, Data: new List<DashboardRecord>(), Error: ex.Message, Target: job.Target); }
            }));

            var errors = new List<string>();
            foreach (var result in results)
            {
                if (result.Error is not null)
                {
                    errors.Add($"{result.Name}讀取失敗：{result.Error}");
                    if (result.Target.Count == 0) ReplacePreservingFlags(result.Target, DemoRows(result.Name));
                    continue;
                }
                ReplacePreservingFlags(result.Target, result.Data);
            }
            RefreshActiveView();
            var updated = DateTime.Now.ToString("HH:mm:ss");
            StatusText.Text = errors.Count == 0
                ? $"更新完成 {updated}｜YouBike {_bikes.Count} 站・停車 {_parking.Count} 場・水位 {_river.Count} 站"
                : $"更新時間 {updated}｜即時來源無法連線，已顯示標記為示範的離線資料｜{string.Join("；", errors)}";
            if (TdxAccess.LoadCredentials() is null)
                StatusText.Text += "｜全縣市 YouBike / 停車資料需先設定 TDX 金鑰（右上「TDX 全台資料設定」）";
        }
        finally { _isRefreshing = false; }
    }

    private async Task RefreshOneAsync(string name, Func<Task<List<DashboardRecord>>> load, ObservableCollection<DashboardRecord> target)
    {
        try
        {
            ReplacePreservingFlags(target, await load());
            RefreshActiveView();
            StatusText.Text = $"{name}自動更新完成 {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            if (target.Count == 0) ReplacePreservingFlags(target, DemoRows(name));
            RefreshActiveView();
            StatusText.Text = $"{name}自動更新失敗；未連線時顯示標記為示範的離線資料：{ex.Message}";
        }
    }

    private static List<DashboardRecord> DemoRows(string name) => name switch
    {
        "YouBike" => new List<DashboardRecord>
        {
            new() { Id="DEMO-B01", Name="示範站 - 臺北車站", Area="中正區", Metric="可借車輛", Value=18, SecondaryMetric="可還車位", SecondaryValue="12", UpdatedAt="離線示範", Note="示範資料，不是即時來源" },
            new() { Id="DEMO-B02", Name="示範站 - 市政府", Area="信義區", Metric="可借車輛", Value=3, SecondaryMetric="可還車位", SecondaryValue="25", UpdatedAt="離線示範", Note="示範資料，不是即時來源" },
            new() { Id="DEMO-B03", Name="示範站 - 公館", Area="大安區", Metric="可借車輛", Value=9, SecondaryMetric="可還車位", SecondaryValue="16", UpdatedAt="離線示範", Note="示範資料，不是即時來源" }
        },
        "停車位" or "新北停車" => new List<DashboardRecord>
        {
            new() { Id="DEMO-P01", Name="示範停車場 A", Area="新北市", Metric="剩餘車位", Value=48, SecondaryMetric="資料狀態", SecondaryValue="示範", UpdatedAt="離線示範", Note="示範資料，不是即時來源" },
            new() { Id="DEMO-P02", Name="示範停車場 B", Area="新北市", Metric="剩餘車位", Value=6, SecondaryMetric="資料狀態", SecondaryValue="示範", UpdatedAt="離線示範", Note="示範資料，不是即時來源" },
            new() { Id="DEMO-P03", Name="示範停車場 C", Area="新北市", Metric="剩餘車位", Value=21, SecondaryMetric="資料狀態", SecondaryValue="示範", UpdatedAt="離線示範", Note="示範資料，不是即時來源" }
        },
        _ => new List<DashboardRecord>
        {
            new() { Id="DEMO-R01", Name="示範測站 R01", Area="示範流域", Metric="水位（公尺）", Value=1.82, SecondaryMetric="觀測時間", SecondaryValue="離線示範", UpdatedAt="離線示範", Note="示範資料，不是即時來源" },
            new() { Id="DEMO-R02", Name="示範測站 R02", Area="示範流域", Metric="水位（公尺）", Value=3.15, SecondaryMetric="觀測時間", SecondaryValue="離線示範", UpdatedAt="離線示範", Note="示範資料，不是即時來源" },
            new() { Id="DEMO-R03", Name="示範測站 R03", Area="示範流域", Metric="水位（公尺）", Value=0.94, SecondaryMetric="觀測時間", SecondaryValue="離線示範", UpdatedAt="離線示範", Note="示範資料，不是即時來源" }
        }
    };

    private static void ReplacePreservingFlags(ObservableCollection<DashboardRecord> target, List<DashboardRecord> incoming)
    {
        var old = target.ToDictionary(x => x.Id, x => (x.IsFavorite, x.IsSelected), StringComparer.OrdinalIgnoreCase);
        target.Clear();
        foreach (var row in incoming)
        {
            if (old.TryGetValue(row.Id, out var flags)) { row.IsFavorite = flags.IsFavorite; row.IsSelected = flags.IsSelected; }
            target.Add(row);
        }
    }

    private void DataTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != DataTabs) return;
        RefreshActiveView();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshActiveView();

    private void CountyBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshActiveView();

    private void RefreshActiveView()
    {
        if (!IsInitialized || DataTabs.SelectedItem is not TabItem tab) return;
        var tag = tab.Tag?.ToString();
        var (grid, records, plot, title, metric) = tag switch
        {
            "parking" => (ParkingGrid, _parking, ParkingPlot, "停車場剩餘車位比較（前 15 筆）", "剩餘車位"),
            "river" => (RiverGrid, _river, RiverPlot, "河川測站最新水位比較（前 15 筆）", "水位（公尺）"),
            _ => (BikeGrid, _bikes, BikePlot, "YouBike 可借車輛比較（前 15 站）", "可借車輛")
        };

        var view = CollectionViewSource.GetDefaultView(grid.ItemsSource);
        var query = SearchBox.Text.Trim();
        var county = CountyBox.SelectedItem as string;
        view.Filter = item =>
        {
            if (item is not DashboardRecord row) return false;
            if (county is not null && county != "全部縣市" && !row.County.Equals(county, StringComparison.Ordinal)) return false;
            return string.IsNullOrWhiteSpace(query) || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || row.Area.Contains(query, StringComparison.OrdinalIgnoreCase) || row.Id.Contains(query, StringComparison.OrdinalIgnoreCase);
        };
        view.Refresh();
        var visibleRows = view.Cast<DashboardRecord>().OrderByDescending(x => x.Value).Take(15).ToList();
        var chartTitle = county is not null && county != "全部縣市" ? $"{county}｜{title}" : title;
        DrawChart(plot, chartTitle, metric, visibleRows);
        if (county is not null && county != "全部縣市" && visibleRows.Count == 0)
            StatusText.Text = tag switch
            {
                "parking" when county is not "新北市" and not "桃園市" => $"{county}：目前沒有已接入的該縣市停車即時來源。",
                "parking" => $"{county}：目前沒有可顯示的停車即時資料。",
                "river" => $"{county}：來源或測站位置資料尚未提供可對應的水位紀錄。",
                _ => $"{county}：目前來源沒有該縣市 YouBike 站點。"
            };
    }

    private static void DrawChart(ScottPlot.WPF.WpfPlot control, string title, string metric, IReadOnlyList<DashboardRecord> rows)
    {
        control.Plot.Clear();
        control.Plot.Title(title);
        control.Plot.YLabel(metric);
        control.Plot.Font.Automatic();
        if (rows.Count > 0)
        {
            control.Plot.Add.Bars(rows.Select(x => x.Value).ToArray());
            var labels = rows.Select(ShortChartLabel).ToArray();
            control.Plot.Axes.Bottom.TickGenerator = new CategoryTickGenerator(labels);
            control.Plot.Axes.Bottom.TickLabelStyle.Rotation = -45;
            control.Plot.Axes.Bottom.TickLabelStyle.FontSize = 10;
            control.Plot.Axes.Margins(bottom: 0);
            control.Plot.Axes.SetLimitsX(-0.6, rows.Count - 0.4);
        }
        else
        {
            control.Plot.Title($"{title}（目前無已接入的即時資料）");
            var message = control.Plot.Add.Text("目前沒有可顯示的縣市資料", 0, 0);
            message.LabelFontSize = 18;
            message.LabelBold = true;
            message.LabelAlignment = Alignment.MiddleCenter;
        }
        control.Refresh();
    }

    private static string ShortChartLabel(DashboardRecord row)
    {
        var label = string.IsNullOrWhiteSpace(row.Name) ? row.Id : row.Name;
        return label.Length <= 8 ? label : label[..8] + "…";
    }

    // 長條圖 X 軸使用站點/場站名稱做為類別刻度，取代預設的數字座標。
    private sealed class CategoryTickGenerator : ScottPlot.ITickGenerator
    {
        private readonly ScottPlot.Tick[] _ticks;

        public CategoryTickGenerator(string[] labels)
        {
            _ticks = labels.Select((label, i) => new ScottPlot.Tick(i, label)).ToArray();
        }

        public ScottPlot.Tick[] Ticks => _ticks;
        public int MaxTickCount { get; set; }

        public void Regenerate(ScottPlot.CoordinateRange range, ScottPlot.Edge edge, ScottPlot.PixelLength size,
            ScottPlot.Paint paint, ScottPlot.LabelStyle labelStyle) { }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (DataTabs.SelectedItem is not TabItem tab) return;
        var records = tab.Tag?.ToString() switch
        {
            "parking" => _parking,
            "river" => _river,
            _ => _bikes
        };
        var selected = records.Where(x => x.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("請先勾選要匯出的資料列。", "尚未選取資料", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog { Title = "匯出勾選資料", Filter = "CSV 檔案 (*.csv)|*.csv", FileName = $"open-data-{DateTime.Now:yyyyMMdd-HHmm}.csv" };
        if (dialog.ShowDialog(this) != true) return;
        var builder = new StringBuilder();
        builder.AppendLine("資料代碼,名稱,縣市,行政區,主要指標,數值,次要指標,次要數值,資料時間,備註");
        foreach (var row in selected)
            builder.AppendLine(string.Join(',', new[] { row.Id, row.Name, row.County, row.Area, row.Metric,
                row.Value.ToString(CultureInfo.InvariantCulture), row.SecondaryMetric, row.SecondaryValue, row.UpdatedAt, row.Note }.Select(CsvCell)));
        File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        StatusText.Text = $"已匯出 {selected.Count} 筆至 {Path.GetFileName(dialog.FileName)}";
        MessageBox.Show($"已匯出 {selected.Count} 筆勾選資料。", "匯出完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string CsvCell(string value) => $"\"{value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ")}\"";

    private void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "儲存儀表板畫面", Filter = "PNG 圖片 (*.png)|*.png", FileName = $"dashboard-{DateTime.Now:yyyyMMdd-HHmm}.png" };
        if (dialog.ShowDialog(this) != true) return;
        SaveWindowPng(dialog.FileName);
        StatusText.Text = $"畫面已儲存：{Path.GetFileName(dialog.FileName)}";
    }

    private void SaveWindowPng(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
