# 臺灣即時開放資料儀表板

以 WPF 製作的政府開放資料期末專題，整合 YouBike 站點、新北市公有停車場與水利署河川水位。專案參考 `chendh/2026_WpfApp6` 的 `ver2`：WPF 主視窗、資料模型、HTTP 讀取、圖表呈現與互動操作。原範例使用 .NET 8 與 LiveCharts.Wpf；本專題升至 .NET 10，採 ScottPlot.WPF，並把三個資料讀取流程集中於 `Services/OpenDataService.cs`。

## 功能

- 啟動時讀取三個政府開放資料來源；各來源依資料更新節奏自動更新：YouBike 每 1 分鐘、停車位每 3 分鐘、河川水位每 10 分鐘。
- 三個分頁呈現資料表和 ScottPlot 長條比較圖；共用縣市選單可篩選 22 個縣市。
- 透過「TDX 全台資料設定」輸入 Client ID / Client Secret 後，改用 TDX 全縣市公共自行車及路外停車 API；憑證保存在目前 Windows 使用者的 LocalAppData，不會寫入 Git 專案。
- 依名稱、行政區或代碼搜尋；以星號標記收藏項目。
- 顯示低車量／低車位提示；對新北停車資料的 `-9` 標記為「目前無即時資料」。
- 勾選資料列後可匯出所選資料為 UTF-8 BOM CSV，方便 Excel 開啟中文。
- YouBike、停車位及水位資料均保留來源時間欄位；讀取失敗會顯示錯誤狀態。

## 資料來源

| 資料 | 來源 | 更新說明 |
|---|---|---|
| YouBike 2.0 多縣市即時資訊 | [YouBike 公開地圖 JSON](https://apis.youbike.com.tw/json/station-yb2.json)；臺北備援 [data.gov.tw/137993](https://data.gov.tw/dataset/137993) | 免金鑰；站點僅存在有 YouBike 服務且 feed 有回傳的縣市，非全台 22 縣市皆有服務 |
| 新北市公有路外停車場即時賸餘車位數 | [data.gov.tw/122902](https://data.gov.tw/dataset/122902) | CSV，平台標示每 3 分鐘更新；`-9` 為無即時車位資料 |
| 桃園市路外停車資訊 | [data.gov.tw/25940](https://data.gov.tw/dataset/25940) | 桃園市政府公開 JSON，即時更新；僅涵蓋與市府連線的場站 |
| 全縣市公共自行車即時車位資訊 | [data.gov.tw/177480](https://data.gov.tw/dataset/177480) | TDX API，需免費建立 Client ID / Client Secret；依各縣市實際公共自行車服務狀況回傳 |
| 全縣市路邊停車格位動態資料 | [data.gov.tw/174357](https://data.gov.tw/dataset/174357) | TDX API，需免費建立 Client ID / Client Secret |
| 即時水位資料 | [data.gov.tw/25768](https://data.gov.tw/dataset/25768) 與 [水位測站站況](https://data.gov.tw/dataset/22227) | JSON，觀測最快每 10 分鐘一筆；以測站行政區代碼對應縣市 |

要查詢完整縣市的公共自行車與停車即時資料，請在 TDX 免費註冊後建立 API 金鑰，於程式右上「TDX 全台資料設定」輸入。政府資料平臺對全縣市自行車即時資料及路邊停車動態資料註明需建立 TDX API Key。未輸入金鑰時程式退回免金鑰地方 feed，範圍較少；未提供公共自行車服務或無即時場站回報的縣市仍會顯示無資料，不會以其他縣市數值代替。河川資料以水利署全台即時觀測及測站站況資料對應縣市。

資料 API 可能離線或調整欄位。河川水位頁面顯示的是原始觀測值，不能當成官方警戒判定；停車資料部分場站也可能沒有即時數據。

## 執行

需求：Windows、.NET 10 SDK 或相容的 Windows Desktop Runtime。

```powershell
dotnet restore
dotnet run --project OpenDataDashboard.csproj
```

若要重做三個離線示範介面的報告截圖，可分別執行 `dotnet run -- --capture-screenshot=youbike`、`dotnet run -- --capture-screenshot=parking`、`dotnet run -- --capture-screenshot=river`；圖片會輸出至 `docs/screenshots/`。一般執行不會自動儲存截圖。

套件：`ScottPlot.WPF 5.1.59`。JSON 使用 .NET 內建 `System.Text.Json`；CSV 匯出使用 WPF 原生存檔對話框與 .NET 內建檔案 API。

## 專案結構

- `MainWindow.xaml`：三分頁、搜尋列、資料表與圖表控制項。
- `MainWindow.xaml.cs`：畫面事件、資料更新排程、篩選、圖表更新與 CSV 匯出。
- `Models/DashboardRecord.cs`：統一呈現三種資料的模型，包含勾選及收藏狀態。
- `Services/OpenDataService.cs`：三個政府資料來源的 HTTP 讀取與格式解析。
- `docs/`：專題報告及畫面截圖目錄。

## 建置

```powershell
dotnet build OpenDataDashboard.csproj
```

初次還原 ScottPlot 套件時，NuGet 可能對其 SkiaSharp WPF 相依套件顯示 `NU1701` 相容性警告；本專案的 .NET 10 WPF 建置可完成。若執行時圖表未顯示，請先更新 Visual Studio / .NET 10 SDK 與 NuGet 套件，再檢查該警告。
