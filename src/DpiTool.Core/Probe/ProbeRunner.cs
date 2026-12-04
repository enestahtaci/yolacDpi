#pragma warning disable CA1416
using System.Globalization;
using System.Net;
using System.Net.Quic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DpiTool.Probe;

public sealed record DomainSpec(string Host, string Group, string Path);

public sealed class ProbeOptions
{
    public int Trials { get; set; } = 5;
    public int Parallel { get; set; } = 3;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(6);
    public string ControlSni { get; set; } = "example.com";
    public bool Quic { get; set; } = true;
    public bool CheckDns { get; set; } = true;
}

public sealed class DomainResult
{
    public string Domain { get; set; } = "";
    public string Group { get; set; } = "";
    public string Verdict { get; set; } = "";
    public string DnsVerdict { get; set; } = "";
    public string? TestIp { get; set; }
    public int Trials { get; set; }
    public int CtrlTrials { get; set; } = 2;
    public int QuicTrials { get; set; } = 3;
    public List<DnsAnswer> Dns { get; set; } = [];
    public Dictionary<string, string> DnsValidity { get; set; } = [];
    public List<TlsTrial> TlsCtrl { get; set; } = [];
    public List<TlsTrial> Tls { get; set; } = [];
    public List<HttpTrial> Http { get; set; } = [];
    public List<QuicTrial> QuicCtrl { get; set; } = [];
    public List<QuicTrial> Quic { get; set; } = [];
    [JsonIgnore] public int TlsOk => Tls.Count(x => x.Outcome == Outcome.Ok);
    [JsonIgnore] public int TlsCtrlResponded => TlsCtrl.Count(x => x.ServerResponded);
    [JsonIgnore] public int HttpOk => Http.Count(h => h.Outcome == Outcome.Ok && !h.Partial);
    [JsonIgnore] public bool H3Advertised => Http.Any(h => h.H3Advertised);
    [JsonIgnore] public int QuicOk => Quic.Count(q => q.Outcome == Outcome.Ok);
    /// <summary>Bu alan adı QUIC konuşuyor mu (kontrol SNI ile bile el sıkışma tamamlanıyor mu)?</summary>
    [JsonIgnore] public bool QuicCapable => QuicCtrl.Any(q => q.Outcome == Outcome.Ok) || Quic.Any(q => q.Outcome == Outcome.Ok);
}

public sealed class ProbeReport
{
    public string Label { get; set; } = "";
    public DateTime Started { get; set; }
    public int Trials { get; set; }
    public double TimeoutSec { get; set; }
    public List<string> Engines { get; set; } = [];
    public bool QuicSupported { get; set; }
    public List<object> Stun { get; set; } = [];
    public List<string> Sinkholes { get; set; } = [];
    public List<DomainResult> Results { get; set; } = [];
    public string? Note { get; set; }
}

/// <summary>
/// Alan adı başına engel türünü ölçer. Yalnızca bu bilgisayardan dışarı, normal bir tarayıcının
/// yapacağı kadar bağlantı açar; hiçbir sistem ayarına dokunmaz.
/// </summary>
public static class ProbeRunner
{
    public static List<DomainSpec> LoadDomains(string file) => File.ReadAllLines(file)
        .Select(l => l.Split('#')[0].Trim())
        .Where(l => l.Length > 0)
        .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        .Select(p => new DomainSpec(p[0], p.Length > 1 ? p[1] : "target", p.Length > 2 ? p[2] : "/"))
        .ToList();

    public static async Task<ProbeReport> RunAsync(IReadOnlyList<DomainSpec> domains, ProbeOptions opt, string label, Action<string>? log = null, bool stun = true)
    {
        log ??= _ => { };
        var report = new ProbeReport
        {
            Label = label, Started = DateTime.Now, Trials = opt.Trials, TimeoutSec = opt.Timeout.TotalSeconds,
            QuicSupported = QuicConnection.IsSupported, Engines = EngineProcesses.Running(),
        };
        if (stun)
        {
            foreach (var (h, p) in new[] { ("stun.l.google.com", 19302), ("stun.cloudflare.com", 3478) })
            {
                var r = await Checks.StunAsync(h, p, TimeSpan.FromSeconds(3));
                report.Stun.Add(new { host = h, port = p, r.ok, r.ms, r.detail });
                log($"UDP/STUN {h}:{p}  {(r.ok ? "OK" : "YOK")}  {r.ms:F0}ms  {r.detail}");
            }
        }

        using var dohHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = opt.Timeout }) { Timeout = opt.Timeout * 2 };
        var results = new DomainResult[domains.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, domains.Count), new ParallelOptions { MaxDegreeOfParallelism = opt.Parallel }, async (i, _) =>
        {
            results[i] = await ProbeDomain(domains[i], opt, dohHttp);
            log($"  {results[i].Domain,-24} {results[i].Verdict}");
        });
        report.Results = results.ToList();
        ApplySinkholes(report);
        return report;
    }

    static async Task<DomainResult> ProbeDomain(DomainSpec d, ProbeOptions opt, HttpClient dohHttp)
    {
        var t = opt.Timeout;
        var cf = await DnsClients.DohAsync(dohHttp, "doh-cloudflare", "https://1.1.1.1/dns-query?name={0}&type=A", d.Host, t);
        var gg = await DnsClients.DohAsync(dohHttp, "doh-google", "https://8.8.8.8/resolve?name={0}&type=A", d.Host, t);
        var dns = new List<DnsAnswer>();
        DnsAnswer sys;
        if (opt.CheckDns)
        {
            sys = await DnsClients.SystemAsync(d.Host, t);
            var u53 = await DnsClients.UdpAsync("udp-8.8.8.8:53", new IPEndPoint(IPAddress.Parse("8.8.8.8"), 53), d.Host, t);
            var yx = await DnsClients.UdpAsync("udp-77.88.8.8:1253", new IPEndPoint(IPAddress.Parse("77.88.8.8"), 1253), d.Host, t);
            dns.AddRange([sys, cf, gg, u53, yx]);
        }
        else
        {
            sys = new DnsAnswer("system", false, [], "atlandı");
            dns.AddRange([cf, gg]);
        }

        var r = new DomainResult { Domain = d.Host, Group = d.Group, Trials = opt.Trials, Dns = dns, QuicTrials = opt.Quic ? 3 : 0 };
        var refIps = cf.Ok ? cf.Ips : gg.Ok ? gg.Ips : sys.Ok ? sys.Ips : [];
        if (refIps.Count == 0)
        {
            r.DnsVerdict = "hiçbir çözümleyici A kaydı vermedi";
            r.Verdict = "çözümlenemedi";
            return r;
        }
        var ip = refIps[0];
        r.TestIp = ip.ToString();

        if (opt.CheckDns)
        {
            foreach (var a in dns.Where(a => a.Ok))
            {
                var first = a.Ips[0];
                if (DnsClients.IsBogon(first)) { r.DnsValidity[a.Resolver] = "bogon"; continue; }
                var tr = await Checks.TlsAsync(first, d.Host, t);
                r.DnsValidity[a.Resolver] = tr.Outcome != Outcome.Ok ? $"belirsiz({tr.Outcome})"
                    : (tr.CertPolicy ?? "").Contains("NameMismatch") ? "sahte(sertifika adı uymuyor)" : "geçerli";
            }
            r.DnsVerdict = DnsVerdict(sys, cf, gg, r.DnsValidity);
        }
        else r.DnsVerdict = "ölçülmedi";

        for (int i = 0; i < r.CtrlTrials; i++) { r.TlsCtrl.Add(await Checks.TlsAsync(ip, opt.ControlSni, t)); await Task.Delay(250); }
        for (int i = 0; i < opt.Trials; i++) { r.Tls.Add(await Checks.TlsAsync(ip, d.Host, t)); await Task.Delay(250); }
        for (int i = 0; i < opt.Trials; i++) { r.Http.Add(await Checks.HttpAsync(ip, d.Host, d.Path, t, t * 3)); await Task.Delay(250); }
        if (opt.Quic)
        {
            r.QuicCtrl.Add(await Checks.QuicAsync(ip, opt.ControlSni, t));
            for (int i = 0; i < r.QuicTrials; i++) { r.Quic.Add(await Checks.QuicAsync(ip, d.Host, t)); await Task.Delay(250); }
        }
        r.Verdict = Classify(r);
        return r;
    }

    static string DnsVerdict(DnsAnswer sys, DnsAnswer cf, DnsAnswer gg, Dictionary<string, string> validity)
    {
        bool dohOk = cf.Ok || gg.Ok;
        if (!sys.Ok && dohOk) return $"DNS engeli: sistem DNS {sys.Error}";
        if (sys.Ok && DnsClients.IsBogon(sys.Ips[0])) return $"DNS engeli: sistem DNS bogon {sys.Ips[0]}";
        if (validity.TryGetValue("system", out var v) && v.StartsWith("sahte")) return $"DNS engeli: sistem DNS {sys.Ips[0]} {v}";
        if (!dohOk) return "DoH erişilemedi";
        var doh = (cf.Ok ? cf.Ips : gg.Ips).Select(x => x.ToString()).ToHashSet();
        if (sys.Ips.Any(x => doh.Contains(x.ToString()))) return "aynı";
        var sv = validity.GetValueOrDefault("system", "?");
        if (sv == "geçerli") return "farklı ama geçerli (CDN)";
        bool dohValid = validity.GetValueOrDefault(cf.Ok ? "doh-cloudflare" : "doh-google", "") == "geçerli";
        return dohValid ? $"DNS engeli: sistem DNS {sys.Ips[0]} bu ada hizmet vermiyor ({sv})" : $"farklı, {sv}";
    }

    static string Classify(DomainResult r)
    {
        var labels = new List<string>();
        if (r.DnsVerdict.StartsWith("DNS engeli")) labels.Add("DNS engeli");

        int tcpOk = r.Tls.Count(x => x.TcpOk) + r.TlsCtrl.Count(x => x.TcpOk);
        if (tcpOk == 0)
        {
            labels.Add("IP engeli (TCP 443 kurulamıyor)");
            return string.Join(" + ", labels);
        }
        if (r.TlsOk == 0)
            labels.Add(r.TlsCtrlResponded > 0 ? "SNI-DPI engeli" : "IP engeli (TLS cevapsız, kontrol SNI de cevapsız)");
        else if (r.TlsOk < r.Trials)
            labels.Add($"kararsız (TLS {r.TlsOk}/{r.Trials})");

        if (r.TlsOk > 0)
        {
            if (r.Http.Any(h => h.Partial)) labels.Add($"yarım yükleme ({r.Http.Count(h => h.Partial)}/{r.Trials})");
            else if (r.HttpOk == 0) labels.Add("HTTP başarısız");
            else if (r.HttpOk < r.Trials) labels.Add($"kararsız (HTTP {r.HttpOk}/{r.Trials})");
        }

        // QUIC: yalnızca "cevapsız kalma" (timeout) engel belirtisi sayılır. Kontrol SNI de aynı hızlı
        // hatayı alıyorsa (ör. www.google.com + msquic) bu istemci/sunucu uyumsuzluğudur.
        if (r.Quic.Count > 0 && !r.Quic.All(q => q.Outcome == Outcome.Unsupported))
        {
            int quicSilent = r.Quic.Count(q => q.Outcome == Outcome.Timeout);
            bool ctrlAnswered = r.QuicCtrl.Any(q => q.ServerResponded);
            if (r.QuicOk == 0 && quicSilent == r.Quic.Count && (r.H3Advertised || ctrlAnswered))
                labels.Add(ctrlAnswered ? "QUIC engeli (SNI'ya göre, cevapsız)" : "QUIC engeli (cevapsız)");
            else if (r.QuicOk > 0 && r.QuicOk < r.Quic.Count && quicSilent > 0)
                labels.Add($"QUIC kararsız ({r.QuicOk}/{r.Quic.Count})");
            else if (r.QuicOk == 0 && r.H3Advertised && !r.QuicCtrl.All(q => q.Outcome == r.Quic[0].Outcome))
                labels.Add("QUIC reddedildi (h3 ilan edilmiş ama hızlı red)");
        }
        return labels.Count == 0 ? "sorunsuz" : string.Join(" + ", labels);
    }

    /// <summary>Only suspicious shared answers count: CDNs legitimately share IP addresses.</summary>
    internal static void ApplySinkholes(ProbeReport rep)
    {
        bool Trusted(DomainResult r) => r.DnsVerdict == "aynı" || r.DnsValidity.GetValueOrDefault("system") == "geçerli";
        var counts = rep.Results
            .Where(r => !Trusted(r))
            .SelectMany(r => r.Dns.Where(a => a.Resolver == "system" && a.Ok).SelectMany(a => a.Ips.Select(i => i.ToString()).Distinct()))
            .GroupBy(x => x).Where(g => g.Count() >= 3).ToDictionary(g => g.Key, g => g.Count());
        rep.Sinkholes = counts.Keys.ToList();
        foreach (var r in rep.Results)
        {
            if (Trusted(r)) continue;
            var hit = r.Dns.FirstOrDefault(a => a.Resolver == "system")?.Ips.Select(i => i.ToString()).FirstOrDefault(counts.ContainsKey);
            if (hit == null || r.DnsVerdict.StartsWith("DNS engeli")) continue;
            r.DnsVerdict = $"DNS engeli: sistem DNS {hit} (sinkhole, {counts[hit]} alan adında aynı IP)";
            if (!r.Verdict.Contains("DNS engeli")) r.Verdict = r.Verdict == "sorunsuz" ? "DNS engeli" : "DNS engeli + " + r.Verdict;
        }
    }

    // ---------------------------------------------------------------- çıktılar

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(), new IpConverter() },
    };

    public static string Save(ProbeReport rep, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var baseName = Path.Combine(outDir, $"{rep.Started:yyyyMMdd-HHmmss}-{rep.Label}");
        WriteCsv(baseName + ".csv", rep.Results);
        File.WriteAllText(baseName + ".json", JsonSerializer.Serialize(rep, Json));
        return baseName;
    }

    public static ProbeReport Load(string jsonFile) => JsonSerializer.Deserialize<ProbeReport>(File.ReadAllText(jsonFile), Json)!;

    public static void PrintTable(ProbeReport rep, Action<string> w)
    {
        w($"{"alan adı",-24} {"grup",-8} {"DNS",-28} {"TLS",-6} {"ctrl",-5} {"HTTP",-6} {"h3?",-4} {"QUIC",-5} sonuç");
        foreach (var r in rep.Results)
            w($"{r.Domain,-24} {r.Group,-8} {Trim(r.DnsVerdict, 28),-28} {r.TlsOk}/{r.Trials,-4} {r.TlsCtrlResponded}/{r.CtrlTrials,-3} {r.HttpOk}/{r.Trials,-4} {(r.H3Advertised ? "e" : "-"),-4} {r.QuicOk}/{r.Quic.Count,-3} {r.Verdict}");
    }

    static void WriteCsv(string path, IEnumerable<DomainResult> rs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("domain,group,verdict,dns_verdict,sys_ips,doh_cf_ips,doh_google_ips,udp53_google_ips,udp1253_yandex_ips,test_ip,tcp_ok,tls_ok,tls_ctrl_responded,tls_errors,http_ok,http_partial,http_status,h3_advertised,quic_ok,quic_ctrl_responded,quic_errors");
        foreach (var r in rs)
        {
            string Ips(string resolver) => r.Dns.FirstOrDefault(a => a.Resolver == resolver) is { } a ? (a.Ok ? a.IpsText : "ERR:" + a.Error) : "";
            string Errs<T>(IEnumerable<T> xs, Func<T, Outcome> f) => string.Join(';', xs.Select(f).Where(o => o != Outcome.Ok).GroupBy(x => x).Select(g => $"{g.Key}x{g.Count()}"));
            string[] cols =
            [
                r.Domain, r.Group, r.Verdict, r.DnsVerdict, Ips("system"), Ips("doh-cloudflare"), Ips("doh-google"), Ips("udp-8.8.8.8:53"), Ips("udp-77.88.8.8:1253"), r.TestIp ?? "",
                $"{r.Tls.Count(x => x.TcpOk)}/{r.Tls.Count}", $"{r.TlsOk}/{r.Tls.Count}", $"{r.TlsCtrlResponded}/{r.TlsCtrl.Count}", Errs(r.Tls, x => x.Outcome),
                $"{r.HttpOk}/{r.Http.Count}", r.Http.Count(h => h.Partial).ToString(CultureInfo.InvariantCulture), string.Join(';', r.Http.Select(h => h.Status).Distinct()), r.H3Advertised ? "1" : "0",
                $"{r.QuicOk}/{r.Quic.Count}", $"{r.QuicCtrl.Count(q => q.ServerResponded)}/{r.QuicCtrl.Count}", Errs(r.Quic, x => x.Outcome),
            ];
            sb.AppendLine(string.Join(',', cols.Select(c => c.Contains(',') || c.Contains('"') ? $"\"{c.Replace("\"", "\"\"")}\"" : c)));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}

public sealed class IpConverter : JsonConverter<IPAddress>
{
    public override IPAddress Read(ref Utf8JsonReader reader, Type t, JsonSerializerOptions o) => IPAddress.Parse(reader.GetString()!);
    public override void Write(Utf8JsonWriter writer, IPAddress value, JsonSerializerOptions o) => writer.WriteStringValue(value.ToString());
}

/// <summary>Bilinen DPI aracı süreçleri (WinDivert kullananlar ve yardımcıları).</summary>
public static class EngineProcesses
{
    public static readonly string[] Names = ["winws", "winws2", "goodbyedpi", "ciadpi", "dnsproxy", "splitcordservice"];
    public static List<string> Running() => System.Diagnostics.Process.GetProcesses()
        .Select(p => p.ProcessName.ToLowerInvariant()).Where(Names.Contains).Distinct().ToList();
}
