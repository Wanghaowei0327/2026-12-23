using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Xml.Linq;
using OpenDataDashboard.Models;

namespace OpenDataDashboard.Services;

public sealed class OpenDataService
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };
    // YouBike's public map feed carries current stations for multiple service areas.
    private const string YouBikeUrl = "https://apis.youbike.com.tw/json/station-yb2.json";
    private const string TaipeiYouBikeUrl = "https://tcgbusfs.blob.core.windows.net/dotapp/youbike/v2/youbike_immediate.json";
    private const string NewTaipeiYouBikeUrl = "https://data.ntpc.gov.tw/api/datasets/010E5B15-3823-4B20-B401-B1CF000550C5/json?page=0&size=5000";
    private const string TaoyuanYouBikeUrl = "https://opendata.tycg.gov.tw/api/v1/dataset.api_access?rid=08274d61-edbe-419d-8fcc-7a643831283d&format=json&limit=2000";
    private const string TaichungYouBikeUrl = "https://newdatacenter.taichung.gov.tw/api/v1/no-auth/resource.download?rid=9468c0d0-e1ed-4ecc-a86f-ab5a9fd590ff";
    private const string NewTaipeiParkingUrl = "https://data.ntpc.gov.tw/api/datasets/e09b35a5-a738-48cc-b0f5-570b67ad9c78/csv/file";
    private const string TaoyuanParkingUrl = "https://opendata.tycg.gov.tw/api/dataset/f4cc0b12-86ac-40f9-8745-885bddc18f79/resource/0daad6e6-0632-44f5-bd25-5e1de1e9146f/download";
    private const string RiverUrl = "https://opendata.wra.gov.tw/api/v2/73c4c3de-4045-4765-abeb-89f9f9cd5ff0?format=JSON&sort=_importdate%20asc";
    private const string RiverStationsUrl = "https://opendata.wra.gov.tw/api/v2/c4acc691-7416-40ca-9464-292c0c00da92?format=JSON&sort=_importdate%20asc";
    private static readonly (string County, string TdxCity)[] TdxCities =
    {
        ("臺北市", "Taipei"), ("新北市", "NewTaipei"), ("桃園市", "Taoyuan"), ("臺南市", "Tainan"), ("高雄市", "Kaohsiung"),
        ("基隆市", "Keelung"), ("新竹市", "Hsinchu"), ("嘉義市", "Chiayi"), ("新竹縣", "HsinchuCounty"), ("苗栗縣", "MiaoliCounty"),
        ("彰化縣", "ChanghuaCounty"), ("南投縣", "NantouCounty"), ("雲林縣", "YunlinCounty"), ("嘉義縣", "ChiayiCounty"),
        ("屏東縣", "PingtungCounty"), ("宜蘭縣", "YilanCounty"), ("花蓮縣", "HualienCounty"), ("臺東縣", "TaitungCounty"),
        ("澎湖縣", "PenghuCounty"), ("金門縣", "KinmenCounty"), ("連江縣", "LienchiangCounty")
    };

    public async Task<List<DashboardRecord>> GetYouBikeAsync(CancellationToken cancellationToken = default)
    {
        if (TdxAccess.LoadCredentials() is not null)
        {
            var tdxRows = (await Task.WhenAll(TdxCities.Select(city => GetTdxBikeCityAsync(city.County, city.TdxCity, cancellationToken)))).SelectMany(x => x).ToList();
            if (tdxRows.Count > 0) return tdxRows;
        }
        try
        {
            using var stream = await Client.GetStreamAsync(YouBikeUrl, cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var rows = ParseYouBike(document.RootElement, nationwide: true);
            if (rows.Count >= 100 && rows.Select(r => r.County).Distinct(StringComparer.Ordinal).Count() > 1) return rows;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or System.Xml.XmlException or TaskCanceledException) { }

        var feeds = new (string Url, string County)[]
        {
            (TaipeiYouBikeUrl, "臺北市"), (NewTaipeiYouBikeUrl, "新北市"), (TaoyuanYouBikeUrl, "桃園市"), (TaichungYouBikeUrl, "臺中市")
        };
        var fallbackRows = (await Task.WhenAll(feeds.Select(feed => GetBikeFallbackAsync(feed.Url, feed.County, cancellationToken)))).SelectMany(x => x).ToList();
        if (fallbackRows.Count > 0) return fallbackRows;
        throw new HttpRequestException("全台與地方政府 YouBike 來源均無法連線，請檢查網路或稍後重試。");
    }

    private static async Task<List<DashboardRecord>> GetTdxBikeCityAsync(string county, string city, CancellationToken cancellationToken)
    {
        try
        {
            var stationTask = TdxAccess.GetJsonAsync($"https://tdx.transportdata.tw/api/basic/v2/Bike/Station/City/{city}?$format=JSON", cancellationToken);
            var statusTask = TdxAccess.GetJsonAsync($"https://tdx.transportdata.tw/api/basic/v2/Bike/Availability/City/{city}?$format=JSON", cancellationToken);
            using var stations = await stationTask;
            using var status = await statusTask;
            var stationMap = EnumerateRows(stations.RootElement).ToDictionary(
                row => Text(row, "StationUID", "StationID"), row => row.Clone(), StringComparer.OrdinalIgnoreCase);
            var rows = new List<DashboardRecord>();
            foreach (var item in EnumerateRows(status.RootElement))
            {
                var uid = Text(item, "StationUID", "StationID");
                stationMap.TryGetValue(uid, out var station);
                var name = station.ValueKind == JsonValueKind.Object ? NestedText(station, "StationName", "Zh_tw") : "";
                if (name.Length == 0) name = Text(item, "StationName", "StationID", "StationUID");
                var address = station.ValueKind == JsonValueKind.Object ? NestedText(station, "StationAddress", "Zh_tw") : "";
                var rented = Number(item, "AvailableRentBikes", "AvailableRentBikesDetail");
                var returned = Number(item, "AvailableReturnBikes");
                rows.Add(new DashboardRecord { Id = uid, Name = name, County = county, Area = address,
                    Metric = "可借車輛", Value = rented, SecondaryMetric = "可還車位", SecondaryValue = returned.ToString(CultureInfo.InvariantCulture),
                    UpdatedAt = Text(item, "UpdateTime", "SrcUpdateTime"), Note = Text(item, "ServiceStatus") is "0" ? "暫停營運" : rented <= 2 ? "可借車輛偏少" : "營運中" });
            }
            return rows;
        }
        catch (HttpRequestException) { return new(); }
    }

    private static async Task<List<DashboardRecord>> GetBikeFallbackAsync(string url, string county, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await Client.GetStreamAsync(url, cancellationToken);
            using var parsed = await JsonDocument.ParseAsync(response, cancellationToken: cancellationToken);
            return ParseYouBike(parsed.RootElement, nationwide: false, forcedCounty: county);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException) { return new(); }
    }

    // 全台 YouBike 地圖 feed 沒有縣市欄位，僅以站號前綴與 area_code 對應縣市。
    private static readonly Dictionary<string, string> YouBikeAreaCodeCounty = new(StringComparer.OrdinalIgnoreCase)
    {
        ["00"] = "臺北市", ["01"] = "臺中市", ["05"] = "新北市", ["07"] = "桃園市", ["08"] = "嘉義市",
        ["09"] = "新竹市", ["0A"] = "苗栗縣", ["0B"] = "新竹縣", ["10"] = "新竹縣", ["11"] = "嘉義縣",
        ["12"] = "高雄市", ["13"] = "臺南市", ["14"] = "屏東縣", ["15"] = "臺東縣"
    };

    private static string CountyFromStationNo(string stationNo)
    {
        if (string.IsNullOrWhiteSpace(stationNo) || stationNo.Length < 5) return "";
        return stationNo[..5] switch
        {
            "50010" or "50011" => "臺北市",
            "50020" or "50021" or "50022" or "50023" => "新北市",
            "50030" or "50031" => "桃園市",
            "50040" => "新竹市",
            "50050" or "50051" or "50820" => "新竹縣",
            "50060" or "50061" or "50062" => "臺中市",
            "50070" or "50071" => "苗栗縣",
            "50100" => "嘉義市",
            "50110" or "50111" => "嘉義縣",
            "50120" or "50121" or "50122" or "50123" => "高雄市",
            "50130" or "50131" or "50132" or "50133" => "臺南市",
            "50140" or "50141" or "50142" or "50143" => "屏東縣",
            "50150" or "50151" => "臺東縣",
            _ => ""
        };
    }

    private static List<DashboardRecord> ParseYouBike(JsonElement root, bool nationwide, string forcedCounty = "")
    {
        var result = new List<DashboardRecord>();
        foreach (var item in EnumerateRows(root))
        {
            var rented = Number(item, "available_rent_bikes", "available_spaces", "sbi", "sbi_quantity");
            var returns = Number(item, "available_return_bikes", "empty_spaces", "bemp");
            var address = Text(item, "address", "address_tw", "ar", "sarea");
            var stationNo = Text(item, "sno", "station_no", "station_id");
            string city = forcedCounty.Length > 0 ? forcedCounty : CountyFromStationNo(stationNo);
            if (city.Length == 0) city = NormalizeCounty(Text(item, "scity", "city", "city_name", "area_name"));
            if (city.Length == 0) city = YouBikeAreaCodeCounty.GetValueOrDefault(Text(item, "area_code", "country_code")) ?? "";
            if (city.Length == 0) city = FindCounty(address);
            if (!nationwide && city.Length == 0) city = "臺北市";
            if (city.Length == 0) continue;
            result.Add(new DashboardRecord
            {
                Id = Text(item, "sno", "station_no", "station_id"), Name = Text(item, "sna", "name_tw", "station_name", "name"),
                County = city, Area = Text(item, "sarea", "district_tw", "district", "sareaen"), Metric = "可借車輛", Value = rented,
                SecondaryMetric = "可還車位", SecondaryValue = returns.ToString(CultureInfo.InvariantCulture),
                UpdatedAt = Text(item, "mday", "updated_at", "updateTime", "srcUpdateTime"),
                Note = Text(item, "act") == "0" ? "暫停營運" : rented <= 2 ? "可借車輛偏少" : "營運中"
            });
        }
        return result;
    }

    public async Task<List<DashboardRecord>> GetParkingAsync(CancellationToken cancellationToken = default)
    {
        if (TdxAccess.LoadCredentials() is not null)
        {
            var allCityRows = (await Task.WhenAll(TdxCities.Select(city => GetTdxParkingCityAsync(city.County, city.TdxCity, cancellationToken)))).SelectMany(x => x).ToList();
            if (allCityRows.Count > 0) return allCityRows;
        }
        var csv = await Client.GetStringAsync(NewTaipeiParkingUrl, cancellationToken);
        var rows = new List<DashboardRecord>();
        var lines = csv.TrimStart('\uFEFF').Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) throw new InvalidDataException("新北市停車位資料沒有可顯示的資料列。");
        var headers = lines[0].Split(',').Select(h => h.Trim().Trim('"')).ToArray();
        int idIndex = Array.FindIndex(headers, h => h.Equals("ID", StringComparison.OrdinalIgnoreCase) || h.Contains("PARK", StringComparison.OrdinalIgnoreCase));
        int countIndex = Array.FindIndex(headers, h => h.Contains("AVAILABLE", StringComparison.OrdinalIgnoreCase));
        if (idIndex < 0 || countIndex < 0) { idIndex = 0; countIndex = Math.Min(1, headers.Length - 1); }
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',').Select(c => c.Trim().Trim('"')).ToArray();
            if (cells.Length <= Math.Max(idIndex, countIndex) || !double.TryParse(cells[countIndex], NumberStyles.Any, CultureInfo.InvariantCulture, out var count)) continue;
            var unavailable = count < 0;
            rows.Add(new DashboardRecord { Id = cells[idIndex], Name = $"停車場 {cells[idIndex]}", County = "新北市", Area = "新北市",
                Metric = "剩餘車位", Value = unavailable ? 0 : count, SecondaryMetric = "資料狀態", SecondaryValue = unavailable ? "目前無即時資料" : "可使用",
                UpdatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), Note = unavailable ? "來源回傳 -9，代表無即時資料" : count <= 5 ? "剩餘車位偏少" : "有剩餘車位" });
        }
        try
        {
            var xml = await Client.GetStringAsync(TaoyuanParkingUrl, cancellationToken);
            var taoyuanDoc = XDocument.Parse(xml);
            foreach (var parkIdNode in taoyuanDoc.Descendants().Where(e => e.Name.LocalName.Equals("parkId", StringComparison.OrdinalIgnoreCase)))
            {
                var item = parkIdNode.Parent;
                if (item is null) continue;
                string Field(string name) => item.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? "";
                var id = parkIdNode.Value.Trim();
                var name = Field("parkName");
                if (!double.TryParse(Field("surplusSpace"), NumberStyles.Any, CultureInfo.InvariantCulture, out var available)) continue;
                var total = Field("totalSpace");
                rows.Add(new DashboardRecord { Id = id, Name = name, County = "桃園市", Area = Field("areaName"),
                    Metric = "剩餘車位", Value = Math.Max(0, available), SecondaryMetric = "總車位", SecondaryValue = total,
                    UpdatedAt = Field("updateTime"), Note = available < 0 ? "來源未提供即時數量" : available <= 5 ? "剩餘車位偏少" : "有剩餘車位" });
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or System.Xml.XmlException or TaskCanceledException) { }
        return rows;
    }

    private static async Task<List<DashboardRecord>> GetTdxParkingCityAsync(string county, string city, CancellationToken cancellationToken)
    {
        try
        {
            using var doc = await TdxAccess.GetJsonAsync($"https://tdx.transportdata.tw/api/basic/v1/Parking/OffStreet/ParkingAvailability/City/{city}?$format=JSON", cancellationToken);
            var rows = new List<DashboardRecord>();
            foreach (var item in EnumerateRows(doc.RootElement))
            {
                var id = Text(item, "CarParkID", "CarParkId", "ID");
                var name = NestedText(item, "CarParkName", "Zh_tw");
                if (name.Length == 0) name = Text(item, "CarParkName", "Name");
                var available = Number(item, "AvailableCarSpaces", "AvailableSmallCarSpaces", "AvailableSpaces", "AvailableCar");
                rows.Add(new DashboardRecord { Id = id, Name = name.Length == 0 ? $"停車場 {id}" : name, County = county,
                    Area = NestedText(item, "Address", "Zh_tw"), Metric = "剩餘車位", Value = available,
                    SecondaryMetric = "資料時間", SecondaryValue = Text(item, "UpdateTime", "SrcUpdateTime"),
                    UpdatedAt = Text(item, "UpdateTime", "SrcUpdateTime"), Note = "TDX 即時停車資料" });
            }
            return rows;
        }
        catch (HttpRequestException) { return new(); }
    }

    public async Task<List<DashboardRecord>> GetRiverAsync(CancellationToken cancellationToken = default)
    {
        var stationCounties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stationsStream = await Client.GetStreamAsync(RiverStationsUrl, cancellationToken);
            using var stationsDoc = await JsonDocument.ParseAsync(stationsStream, cancellationToken: cancellationToken);
            foreach (var station in EnumerateRows(stationsDoc.RootElement))
            {
                var basinId = Text(station, "basinidentifier", "stationid");
                var obsId = Text(station, "observatoryidentifier", "stationid");
                var code = Text(station, "areacode");
                var stationAddr = Text(station, "locationaddress", "address", "englishaddress");
                var county = FindCounty(stationAddr);
                if (county.Length == 0) county = NormalizeCounty(Text(station, "englishaddress", "englishname", "englishrivername"));
                if (county.Length == 0) county = CountyFromAreaCode(code);
                if (county.Length == 0) continue;
                if (basinId.Length > 0) stationCounties[basinId] = county;
                if (obsId.Length > 0) stationCounties[obsId] = county;
            }
        }
        catch (HttpRequestException) { }
        using var stream = await Client.GetStreamAsync(RiverUrl, cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var result = new List<DashboardRecord>();
        foreach (var item in EnumerateRows(document.RootElement))
        {
            if (!TryNumber(item, out var level, "waterlevel", "waterLevel", "WaterLevel")) continue;
            var station = Text(item, "stationid", "stationidentifier", "observatoryidentifier", "StationId", "StationID");
            var address = Text(item, "address", "locationaddress", "LocationAddress", "county");
            var stationKey = station.EndsWith("_API", StringComparison.OrdinalIgnoreCase) ? station[..^4] : station;
            string? city;
            if (!stationCounties.TryGetValue(station, out city) && !stationCounties.TryGetValue(stationKey, out city))
                city = FindCounty(address);
            result.Add(new DashboardRecord { Id = station, Name = string.IsNullOrWhiteSpace(station) ? "河川測站" : $"測站 {station}", County = city ?? "",
                Area = address, Metric = "水位（公尺）", Value = level, SecondaryMetric = "觀測時間", SecondaryValue = Text(item, "recordtime", "datetime", "observationtime", "DateTime"),
                UpdatedAt = Text(item, "recordtime", "datetime", "observationtime", "DateTime"), Note = "原始觀測值；請勿視為官方警戒判定" });
        }
        return result;
    }

    public static string FindCounty(string value)
    {
        foreach (var county in Counties)
            if (value.Contains(county, StringComparison.OrdinalIgnoreCase)) return county;
        return "";
    }

    public static string NormalizeCounty(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var normalized = value.Replace("台", "臺", StringComparison.Ordinal);
        var match = Counties.FirstOrDefault(c => normalized.Contains(c, StringComparison.OrdinalIgnoreCase));
        if (match is not null) return match;
        return normalized.ToLowerInvariant() switch
        {
            var s when s.Contains("new taipei") => "新北市", var s when s.Contains("taipei") => "臺北市",
            var s when s.Contains("taoyuan") => "桃園市", var s when s.Contains("taichung") => "臺中市",
            var s when s.Contains("tainan") => "臺南市", var s when s.Contains("kaohsiung") => "高雄市",
            var s when s.Contains("keelung") => "基隆市", var s when s.Contains("hsinchu city") => "新竹市",
            var s when s.Contains("hsinchu county") => "新竹縣", var s when s.Contains("chiayi city") => "嘉義市",
            var s when s.Contains("chiayi county") => "嘉義縣", var s when s.Contains("miaoli") => "苗栗縣",
            var s when s.Contains("changhua") => "彰化縣", var s when s.Contains("nantou") => "南投縣",
            var s when s.Contains("yunlin") => "雲林縣", var s when s.Contains("pingtung") => "屏東縣",
            var s when s.Contains("yilan") => "宜蘭縣", var s when s.Contains("hualien") => "花蓮縣",
            var s when s.Contains("taitung") => "臺東縣", var s when s.Contains("penghu") => "澎湖縣",
            var s when s.Contains("kinmen") => "金門縣", var s when s.Contains("lienchiang") => "連江縣",
            _ => ""
        };
    }

    private static string CountyFromAreaCode(string code)
    {
        if (code.Length < 3) return "";
        var cityCode = code[..3];
        var countyCode = code.Length >= 5 ? code[..5] : code;
        return cityCode switch
        {
            "630" => "臺北市", "650" => "新北市", "680" => "桃園市", "660" => "臺中市", "670" => "臺南市", "640" => "高雄市",
            _ => countyCode switch
            {
                "10002" => "基隆市", "10004" => "新竹市", "10005" => "新竹縣", "10007" => "彰化縣", "10008" => "南投縣",
                "10009" => "雲林縣", "10010" => "嘉義縣", "10020" => "嘉義市", "10013" => "屏東縣", "10014" => "宜蘭縣",
                "10015" => "花蓮縣", "10016" => "臺東縣", "10017" => "金門縣", "10018" => "澎湖縣", "09007" => "連江縣",
                _ => ""
            }
        };
    }

    public static readonly string[] Counties = { "臺北市", "新北市", "桃園市", "臺中市", "臺南市", "高雄市", "基隆市", "新竹市", "嘉義市", "新竹縣", "苗栗縣", "彰化縣", "南投縣", "雲林縣", "嘉義縣", "屏東縣", "宜蘭縣", "花蓮縣", "臺東縣", "澎湖縣", "金門縣", "連江縣" };

    private static IEnumerable<JsonElement> EnumerateRows(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array) { foreach (var item in root.EnumerateArray()) yield return item; yield break; }
        if (root.ValueKind != JsonValueKind.Object) yield break;
        foreach (var property in root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Array) { foreach (var item in property.Value.EnumerateArray()) yield return item; yield break; }
            if (property.Value.ValueKind == JsonValueKind.Object) { var nested = EnumerateRows(property.Value).ToList(); if (nested.Count > 0) { foreach (var item in nested) yield return item; yield break; } }
        }
    }

    private static string Text(JsonElement row, params string[] names)
    {
        if (row.ValueKind != JsonValueKind.Object) return "";
        foreach (var property in row.EnumerateObject()) if (names.Any(n => n.Equals(property.Name, StringComparison.OrdinalIgnoreCase))) return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.ToString();
        return "";
    }
    private static string NestedText(JsonElement row, string objectName, string childName)
    {
        if (row.ValueKind != JsonValueKind.Object) return "";
        foreach (var property in row.EnumerateObject())
            if (property.Name.Equals(objectName, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.Object)
                foreach (var child in property.Value.EnumerateObject())
                    if (child.Name.Equals(childName, StringComparison.OrdinalIgnoreCase)) return child.Value.ToString();
        return Text(row, objectName);
    }
    private static double Number(JsonElement row, params string[] names) => TryNumber(row, out var value, names) ? value : 0;
    private static bool TryNumber(JsonElement row, out double value, params string[] names) => double.TryParse(Text(row, names), NumberStyles.Any, CultureInfo.InvariantCulture, out value);
}
