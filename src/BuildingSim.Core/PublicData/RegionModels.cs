namespace BuildingSim.Core.PublicData;

/// <summary>住所から集めた地域情報一式 (見積書の別紙「立地・地域情報調査書」の元データ)。</summary>
public sealed class RegionReport
{
    public string Address { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? Elevation { get; set; }
    public string ElevationSource { get; set; } = "";
    /// <summary>市区町村コード (5桁、国土地理院 逆ジオコーダ)。</summary>
    public string MuniCode { get; set; } = "";
    public string Prefecture { get; set; } = "";
    public string City { get; set; } = "";
    /// <summary>町字 (例: 丸の内一丁目)。</summary>
    public string Town { get; set; } = "";
    public DateTime CollectedAt { get; set; } = DateTime.Now;

    public PopulationStats? Population { get; set; }
    public List<CensusPoint> CensusHistory { get; set; } = new();
    public List<StationAccess> Stations { get; set; } = new();
    public int BusStopsWithin400m { get; set; }
    public List<FacilityCategory> Facilities { get; set; } = new();
    public List<Landmark> Landmarks { get; set; } = new();
    public List<HazardResult> Hazards { get; set; } = new();
    public List<NuisanceItem> Nuisances { get; set; } = new();
    public List<ChecklistItem> Checklist { get; set; } = new();
    public RegionProfile? Profile { get; set; }
    public List<SourceRef> Sources { get; set; } = new();
    /// <summary>取得に失敗した情報源 (別紙にも「取得できなかった」と明記する)。</summary>
    public List<string> Errors { get; set; } = new();

    public string MunicipalityName => $"{Prefecture}{City}";
}

/// <summary>住民基本台帳に基づく人口・人口動態 (総務省)。</summary>
public sealed class PopulationStats
{
    public string AsOf { get; set; } = "";          // 例: 令和8年1月1日
    public string MovementPeriod { get; set; } = ""; // 例: 令和7年 (1月1日〜12月31日)
    public long Male { get; set; }
    public long Female { get; set; }
    public long Total { get; set; }
    public long Households { get; set; }
    public long MovedIn { get; set; }
    public long Births { get; set; }
    public long MovedOut { get; set; }
    public long Deaths { get; set; }
    public long Change { get; set; }
    public double ChangeRate { get; set; }           // %
    public long NaturalChange { get; set; }
    public double NaturalRate { get; set; }
    public long SocialChange { get; set; }
    public double SocialRate { get; set; }
    /// <summary>5歳階級別人口 (0-4, 5-9, …, 95-99, 100+) 計。</summary>
    public long[] AgeGroups { get; set; } = Array.Empty<long>();
    /// <summary>全国 (比較用): 増減率・自然増減率・社会増減率・高齢化率。</summary>
    public double NationalChangeRate { get; set; }
    public double NationalNaturalRate { get; set; }
    public double NationalSocialRate { get; set; }
    public double NationalAgedRatio { get; set; }
    public double NationalPersonsPerHousehold { get; set; }
    public double NationalUnder15Ratio { get; set; }
    public double Under15Ratio => AgeGroups.Sum() > 0 ? (double)Under15 / AgeGroups.Sum() : 0;

    public long Under15 => AgeGroups.Length >= 3 ? AgeGroups[0] + AgeGroups[1] + AgeGroups[2] : 0;
    public long Age65Plus => AgeGroups.Length >= 21 ? AgeGroups.Skip(13).Sum() : 0;
    public long Working => AgeGroups.Sum() - Under15 - Age65Plus;
    public double AgedRatio => AgeGroups.Sum() > 0 ? (double)Age65Plus / AgeGroups.Sum() : 0;
    public double PersonsPerHousehold => Households > 0 ? (double)Total / Households : 0;
}

/// <summary>国勢調査の人口 (e-Stat 統計LOD「社会・人口統計体系」)。</summary>
public sealed record CensusPoint(int Year, long Total, long Under15, long Working, long Aged, long Households);

public sealed record StationAccess(string Name, string Lines, double DistanceM)
{
    /// <summary>徒歩分数。不動産の表示に関する公正競争規約の「道路距離 80m = 1分 (端数切上げ)」。直線距離なので実際より短めに出る。</summary>
    public int WalkMinutes => Math.Max(1, (int)Math.Ceiling(DistanceM / 80));
}

public sealed record FacilityCategory(string Category, string? NearestName, double? NearestM, int CountWithin1km);

public sealed record Landmark(string Name, string Kind, double DistanceM);

public enum HazardLevel { None, Low, Medium, High, Unknown }

public sealed record HazardResult(string Name, string AtPoint, string NearbyMax, HazardLevel Level, string Note);

public sealed record NuisanceItem(string Kind, string Name, double DistanceM, string Reason);

public sealed record ChecklistItem(string Item, string WhereToCheck, string Status);

public sealed class RegionProfile
{
    public string WikiTitle { get; set; } = "";
    public string Extract { get; set; } = "";
    public string WikiUrl { get; set; } = "";
    public string OfficialSite { get; set; } = "";
    public double? AreaKm2 { get; set; }
}

public sealed record SourceRef(string Name, string Url, string Note);
