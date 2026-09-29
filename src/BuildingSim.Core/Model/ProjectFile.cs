using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingSim.Core.Cost;
using BuildingSim.Core.Schedule;

namespace BuildingSim.Core.Model;

/// <summary>
/// 保存ファイル (*.bsim.json)。建物パラメーターに加えて、見積の単価の上書き・諸経費率・工程の条件・実績進捗を持つ。
/// 以前の形式 (パラメーターだけの JSON) も読める。
/// </summary>
public sealed class ProjectFile
{
    public int Version { get; set; } = 2;
    public BuildingParameters Parameters { get; set; } = new();
    public EstimateSettings Estimate { get; set; } = new();
    public Dictionary<string, double> UnitPriceOverrides { get; set; } = new();
    public ScheduleSettings Schedule { get; set; } = new();
    /// <summary>作業ID → 実績進捗 (0〜1)。</summary>
    public Dictionary<string, double> Progress { get; set; } = new();

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static ProjectFile FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("Parameters", out _))
            return JsonSerializer.Deserialize<ProjectFile>(json, Options) ?? new ProjectFile();
        return new ProjectFile { Parameters = BuildingParameters.FromJson(json) }; // 旧形式
    }
}
