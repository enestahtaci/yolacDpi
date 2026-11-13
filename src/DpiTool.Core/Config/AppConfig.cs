using System.Text.Json;
using System.Text.Json.Serialization;

namespace DpiTool.Config;

/// <summary>
/// Araç kökü: içinde <c>config/</c> klasörü olan dizin. Önce exe'nin yanından, sonra üst dizinlere
/// doğru aranır (geliştirmede bin/… altından çalışırken depo kökü bulunur).
/// </summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string Config => Path.Combine(Root, "config");
    public string Lists => Path.Combine(Config, "lists");
    public string Profiles => Path.Combine(Config, "profiles");
    public string Strategies => Path.Combine(Config, "strategies");
    public string State => Path.Combine(Root, "state");
    public string Results => Path.Combine(Root, "results");

    AppPaths(string root) => Root = root;

    /// <summary>Kök bulunamadığında (ör. config bozulduysa) kurtarma komutu için verilen dizini kök kabul eder.</summary>
    public static AppPaths At(string root) => new(Path.GetFullPath(root));

    public static AppPaths Discover()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "config", "engines.json")))
                    return new AppPaths(d.FullName);
        }
        throw new InvalidOperationException("config/engines.json bulunamadı. Aracı kendi klasöründen çalıştırın.");
    }

    public string Resolve(string relative) => Path.GetFullPath(Path.Combine(Root, relative));
}

public static class JsonCfg
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static T Load<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException($"{path} okunamadı");

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Options));
    }
}

/// <summary>config/engines.json — motor ikililerinin yeri (koddan ayrı, sürüm değişince yalnız bu dosya güncellenir).</summary>
public sealed class EnginesConfig
{
    public WinwsConfig Winws { get; set; } = new();
}

public sealed class WinwsConfig
{
    public string Version { get; set; } = "";
    /// <summary>winws.exe yolu (kök dizine göre).</summary>
    public string Exe { get; set; } = "";
    /// <summary>zapret'in fake payload dosyaları (files/fake), strateji argümanlarında {fake} olarak kullanılır.</summary>
    public string FakeDir { get; set; } = "";
    /// <summary>Beklenen SHA256 değerleri: dosya adı → hash. Başlatmadan önce doğrulanır.</summary>
    public Dictionary<string, string> Sha256 { get; set; } = [];
}

/// <summary>config/strategies/winws.json — sıralı aday stratejiler (önce basit/az riskli).</summary>
public sealed class StrategyCatalog
{
    public string Engine { get; set; } = "winws";
    public List<Strategy> Tls { get; set; } = [];
    public List<Strategy> Quic { get; set; } = [];
    public List<Strategy> Voice { get; set; } = [];

    public Strategy? Find(string kind, string? id) => id == null ? null : (kind switch
    {
        "tls" => Tls, "quic" => Quic, "voice" => Voice, _ => [],
    }).FirstOrDefault(s => s.Id == id);
}

public sealed class Strategy
{
    public string Id { get; set; } = "";
    public string Args { get; set; } = "";
    public string? Note { get; set; }
}

/// <summary>config/profiles/*.json — ISS profili. Yalnızca ölçülmüş değerler yazılır.</summary>
public sealed class IspProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Profilin en son doğrulandığı tarih; null ise doğrulanmamış.</summary>
    public string? Verified { get; set; }
    public string? Notes { get; set; }
    public List<string> SinkholeIps { get; set; } = [];
    /// <summary>DoH sunucuları (IP). "local" modda yönlendiricinin sunucuları + düz yedek; "windows" modda Windows DoH.</summary>
    public List<string> DnsServers { get; set; } = [];
    /// <summary>run sırasında DNS: "local" (yerel DoH yönlendirici, varsayılan), "windows" (Windows yerleşik DoH), "none".</summary>
    public string? DnsMode { get; set; }
    public List<string> Lists { get; set; } = [];
    public string? Tls { get; set; }
    public string? Quic { get; set; }
    public string? Voice { get; set; }
}
