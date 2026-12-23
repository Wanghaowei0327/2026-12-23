from pathlib import Path
from PIL import Image
from reportlab.lib import colors
from reportlab.lib.enums import TA_CENTER, TA_LEFT
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
from reportlab.lib.units import mm
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.cidfonts import UnicodeCIDFont
from reportlab.platypus import SimpleDocTemplate, Paragraph, Spacer, Table, TableStyle, Image as PdfImage, PageBreak, KeepTogether

ROOT = Path(__file__).resolve().parent
SHOT_DIR = ROOT / "screenshots"
OUT = ROOT / "臺灣即時開放資料儀表板_專題報告.pdf"
FONT = "MSung-Light"
pdfmetrics.registerFont(UnicodeCIDFont(FONT))

navy = colors.HexColor("#17345E")
blue = colors.HexColor("#2857A4")
teal = colors.HexColor("#087E8B")
muted = colors.HexColor("#58677B")
pale = colors.HexColor("#EEF3F8")

styles = getSampleStyleSheet()
styles.add(ParagraphStyle(name="CoverTitleZh", fontName=FONT, fontSize=25, leading=34, textColor=navy, alignment=TA_CENTER, spaceAfter=10))
styles.add(ParagraphStyle(name="CoverSubZh", fontName=FONT, fontSize=12, leading=19, textColor=muted, alignment=TA_CENTER, spaceAfter=18))
styles.add(ParagraphStyle(name="HeadingZh", fontName=FONT, fontSize=16, leading=23, textColor=navy, spaceBefore=5, spaceAfter=9, keepWithNext=True))
styles.add(ParagraphStyle(name="SubHeadingZh", fontName=FONT, fontSize=11.5, leading=17, textColor=blue, spaceBefore=6, spaceAfter=4, keepWithNext=True))
styles.add(ParagraphStyle(name="BodyZh", fontName=FONT, fontSize=9.5, leading=15.5, textColor=colors.HexColor("#24344A"), spaceAfter=6))
styles.add(ParagraphStyle(name="SmallZh", fontName=FONT, fontSize=8, leading=12, textColor=muted))
styles.add(ParagraphStyle(name="CellZh", fontName=FONT, fontSize=8.2, leading=12, textColor=colors.HexColor("#24344A")))
styles.add(ParagraphStyle(name="CellHeadZh", fontName=FONT, fontSize=8.2, leading=12, textColor=colors.white))
styles.add(ParagraphStyle(name="CaptionZh", fontName=FONT, fontSize=8, leading=12, textColor=muted, alignment=TA_CENTER, spaceBefore=4, spaceAfter=10))

def P(text, style="BodyZh"):
    return Paragraph(text, styles[style])

def table(data, widths, header=True):
    converted = []
    for row_index, row in enumerate(data):
        converted.append([P(str(value), "CellHeadZh" if header and row_index == 0 else "CellZh") for value in row])
    t = Table(converted, colWidths=widths, repeatRows=1 if header else 0, hAlign="LEFT")
    commands = [
        ("VALIGN", (0, 0), (-1, -1), "TOP"),
        ("LEFTPADDING", (0, 0), (-1, -1), 7), ("RIGHTPADDING", (0, 0), (-1, -1), 7),
        ("TOPPADDING", (0, 0), (-1, -1), 6), ("BOTTOMPADDING", (0, 0), (-1, -1), 6),
        ("GRID", (0, 0), (-1, -1), 0.35, colors.HexColor("#D7E0EA")),
    ]
    if header:
        commands += [("BACKGROUND", (0, 0), (-1, 0), navy)]
        if len(data) > 1: commands += [("ROWBACKGROUNDS", (0, 1), (-1, -1), [colors.white, pale])]
    t.setStyle(TableStyle(commands))
    return t

def crop_screenshot(filename):
    path = SHOT_DIR / filename
    img = Image.open(path).convert("RGB")
    # The captured WPF client area ends at the first black edge from the off-screen render surface.
    img = img.crop((0, 0, min(img.width, 1360), min(img.height, 770)))
    out = SHOT_DIR / (path.stem + "-report.jpg")
    img.save(out, quality=90, optimize=True)
    return out

def footer(canvas, doc):
    canvas.saveState()
    w, _ = A4
    canvas.setStrokeColor(colors.HexColor("#D8E1EB"))
    canvas.line(20 * mm, 15 * mm, w - 20 * mm, 15 * mm)
    canvas.setFont(FONT, 8)
    canvas.setFillColor(muted)
    canvas.drawString(20 * mm, 10 * mm, "臺灣即時開放資料儀表板｜期末專題報告")
    canvas.drawRightString(w - 20 * mm, 10 * mm, str(doc.page))
    canvas.restoreState()

doc = SimpleDocTemplate(str(OUT), pagesize=A4, rightMargin=20*mm, leftMargin=20*mm, topMargin=18*mm, bottomMargin=22*mm, title="臺灣即時開放資料儀表板專題報告", author="OpenDataDashboard")
story = []
story += [Spacer(1, 18*mm), P("臺灣即時開放資料儀表板", "CoverTitleZh"), P("WPF 期末專題報告與功能說明", "CoverSubZh"), Spacer(1, 7*mm)]
story.append(table([["專題範圍", "實作內容"], ["資料來源", "多縣市 YouBike、新北與桃園停車位、水利署全台河川水位"], ["桌面技術", ".NET 10 WPF、C#、ScottPlot.WPF 5.1.59"], ["參考範例", "chendh/2026_WpfApp6 的 ver2 AQI 監測專案"], ["報告狀態", "包含離線示範畫面；此執行環境無法驗證政府 API 即時連線"]], [34*mm, 136*mm]))
story += [Spacer(1, 8*mm), P("專題摘要", "HeadingZh"), P("本專題以 WPF 建立三頁式即時開放資料儀表板，呈現 YouBike 可借與可還數量、新北公有停車場剩餘車位，以及河川測站水位。使用者可搜尋資料、標記收藏、查看圖表，並勾選部分資料匯出為 CSV。程式依各來源公告頻率自動更新，資料連線失敗時會顯示明確標記的離線示範資料。"), P("系統架構", "HeadingZh")]
story.append(table([["流程", "說明"], ["政府資料來源", "官方 JSON / CSV 資源網址；不需要專案內保存金鑰。"], ["OpenDataService", "使用 HttpClient 讀取資料，依來源格式解析並轉換成共用資料模型。"], ["DashboardRecord", "統一欄位、資料時間、提示文字、收藏與匯出勾選狀態。"], ["WPF 主視窗", "分頁表格、搜尋篩選、ScottPlot 長條圖、更新狀態及 CSV 匯出。"]], [38*mm, 132*mm]))
story += [Spacer(1, 5*mm), P("設計依據：範例 ver2 以 WPF 主視窗、AQI 資料模型、HTTP/JSON 讀取、互動圖表和欄位選擇完成監測流程。本專題保留這個操作架構，改為三種資料來源及 ScottPlot 圖表，並集中管理資料讀取服務。", "SmallZh"), PageBreak()]

story += [P("資料來源與功能", "HeadingZh")]
story.append(table([["資料頁", "欄位與視覺化", "自動更新"], ["YouBike 站點", "站名、縣市與行政區、可借車輛、可還車位、更新時間；含全台與地方政府備援來源。", "每 1 分鐘"], ["停車位", "新北與桃園公開來源的場站剩餘位及資料狀態。", "每 3 分鐘"], ["河川水位", "測站代碼、水位公尺、觀測時間；依測站縣市篩選。", "每 10 分鐘"]], [29*mm, 113*mm, 28*mm]))
story += [Spacer(1, 7*mm), P("政府資料集", "SubHeadingZh")]
story.append(table([["來源資料集", "資料網址與備註"], ["YouBike 2.0 多縣市即時 feed", "https://apis.youbike.com.tw/json/station-yb2.json<br/>免金鑰；另有臺北、新北、桃園、臺中地方 feed 備援。"], ["新北停車即時資料", "https://data.gov.tw/dataset/122902<br/>CSV；-9 代表場站目前無即時數值。"], ["桃園路外停車資訊", "https://data.gov.tw/dataset/25940<br/>桃園市政府即時 JSON，涵蓋與市府連線場站。"], ["即時水位及測站站況", "https://data.gov.tw/dataset/25768<br/>搭配 https://data.gov.tw/dataset/22227 對應縣市；觀測最快每 10 分鐘一筆，原始資料未完整品管。"]], [58*mm, 112*mm]))
story += [Spacer(1, 7*mm), P("主要操作", "SubHeadingZh")]
story.append(table([["功能", "操作方式"], ["搜尋", "在搜尋框輸入站名、行政區或資料代碼，篩選目前分頁資料與圖表。"], ["收藏", "在資料列按星號方框標記；自動更新時會依資料代碼保留收藏狀態。"], ["低量提示", "YouBike 可借數不高於 2 或停車位不高於 5 時標記提示；停車 API 的 -9 另行說明。"], ["選取匯出", "勾選「匯出」欄位，按匯出按鈕，僅輸出已勾選列及其時間與備註。"], ["離線示範", "來源連線失敗且尚無資料時顯示三筆示範列；每列註記不是即時來源。"]], [34*mm, 136*mm]))
story += [Spacer(1, 5*mm), P("資料限制：資料集的現況介接不等於歷史資料。若要比較長期趨勢，需另行實作本機快照保存。河川頁只提供原始觀測比較，不代表官方洪水預警。", "SmallZh"), PageBreak()]

story += [P("介面畫面與操作說明", "HeadingZh"), P("以下截圖由 WPF 程式畫面產生。由於截圖環境無法驗證政府資料主機連線，圖表展示介面操作，不作為各來源即時連線成功的證明。縣市選單可切換資料；若該地區無已接入來源，程式顯示空結果提示。")]
for fn, caption in [
    ("dashboard-youbike.png", "圖 1　YouBike 頁面：搜尋欄、更新狀態、ScottPlot 比較圖與勾選匯出表格。"),
    ("dashboard-parking.png", "圖 2　新北停車頁面：停車場代碼、剩餘車位及來源狀態。"),
    ("dashboard-river.png", "圖 3　河川水位頁面：測站水位比較、觀測時間及原始資料提醒。")
]:
    image_path = crop_screenshot(fn)
    story.append(KeepTogether([PdfImage(str(image_path), width=168*mm, height=95*mm), P(caption, "CaptionZh")]))

story += [PageBreak(), P("建置與交付", "HeadingZh"), P("環境需求", "SubHeadingZh"), P("Windows、.NET 10 SDK 或相容的 Windows Desktop Runtime。專案套件為 ScottPlot.WPF 5.1.59；HTTP 與 JSON 讀取使用 .NET 內建 HttpClient 及 System.Text.Json。"), P("執行方式", "SubHeadingZh"), P("在專案資料夾執行 dotnet restore，再執行 dotnet run --project OpenDataDashboard.csproj。第一次建置可能看到 SkiaSharp.Views.WPF 的 NU1701 相容性警告；目前 .NET 10 WPF 專案可成功建置，交付時應在目標電腦實際確認圖表執行情形。"), P("檔案說明", "SubHeadingZh")]
story.append(table([["檔案", "用途"], ["MainWindow.xaml / .cs", "WPF 三分頁介面、圖表、搜尋、更新排程、匯出與截圖。"], ["Services/OpenDataService.cs", "YouBike JSON、新北停車 CSV、河川水位 JSON 讀取及解析。"], ["Models/DashboardRecord.cs", "統一資料模型與收藏／匯出勾選狀態。"], ["README.md", "功能、來源、專案結構與執行方式。"]], [56*mm, 114*mm]))
story += [Spacer(1, 7*mm), P("參考與授權", "SubHeadingZh"), P("政府資料來源依各資料集頁面之政府資料開放授權條款使用。WPF 參考專案：https://github.com/chendh/2026_WpfApp6/tree/ver2。圖表套件：ScottPlot.WPF。", "BodyZh")]
doc.build(story, onFirstPage=footer, onLaterPages=footer)
print(OUT)
