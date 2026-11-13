using DpiTool.Config;
using DpiTool.Probe;

namespace DpiTool.Engine;

public sealed class FindRow
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public bool Started { get; set; }
    public int? ExitCode { get; set; }
    /// <summary>Hedef (target+blocked) alanlarda başarılı TLS+HTTP denemeleri / toplam.</summary>
    public int TargetOk { get; set; }
    public int TargetTotal { get; set; }
    /// <summary>Kontrol alanlarında başarısız deneme sayısı (strateji engelsiz siteleri bozuyor mu?).</summary>
    public int ControlFailures { get; set; }
    public int QuicOk { get; set; }
    public int QuicTotal { get; set; }
    public string? ReportFile { get; set; }
    public double TargetRate => TargetTotal == 0 ? 0 : (double)TargetOk / TargetTotal;
    public double QuicRate => QuicTotal == 0 ? 0 : (double)QuicOk / QuicTotal;
}

/// <summary>
/// Aday stratejileri sırayla dener: winws'i başlatır, probe ile ölçer, durdurur, puanlar.
/// Önce TLS adayları; sonra en iyi TLS sabit tutularak QUIC adayları.
/// DNS'ten bağımsızdır: probe hedefe DoH'tan alınan IP ile bağlanır.
/// </summary>
public sealed class StrategyFinder(AppPaths paths, WinwsEngine engine, StrategyCatalog catalog, Action<string> log)
{
    public ProbeOptions Probe { get; set; } = new() { Trials = 3, CheckDns = false, Parallel = 4, Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>true: ilk kusursuz adayda (hedeflerin hepsi açık, kontrol hatası yok) aramayı bitirir. Katalog sırası "önce az müdahaleli" olduğu için bu en sade çalışan stratejiyi verir.</summary>
    public bool EarlyStop { get; set; }

    public async Task<(List<FindRow> rows, Strategy? tls, Strategy? quic)> RunAsync(IReadOnlyList<DomainSpec> domains, IReadOnlyList<string> hostlistFiles, CancellationToken ct,
        bool searchTls = true, bool searchQuic = true)
    {
        var targets = domains.Where(d => d.Group != "control").Select(d => d.Host).ToList();
        var rows = new List<FindRow>();
        Strategy? bestTls = null; FindRow? bestTlsRow = null;

        if (searchTls)
        {
            foreach (var cand in catalog.Tls)
            {
                ct.ThrowIfCancellationRequested();
                var row = await TryAsync("tls", cand, new Selection(cand, null, null, hostlistFiles, targets), domains, quic: false);
                rows.Add(row);
                if (row.Started && row.TargetRate > 0 && (bestTlsRow == null || Better(row, bestTlsRow)))
                { bestTls = cand; bestTlsRow = row; }
                if (EarlyStop && Perfect(row)) { log($"   kusursuz sonuç; kalan TLS adayları denenmeyecek"); break; }
            }
            if (bestTls == null) { log("Hiçbir TLS adayı hedef alanlara erişim sağlamadı."); return (rows, null, null); }
            log($"En iyi TLS: {bestTls.Id} ({bestTlsRow!.TargetOk}/{bestTlsRow.TargetTotal}, kontrol hatası {bestTlsRow.ControlFailures})");
        }
        if (!searchQuic) return (rows, bestTls, null);

        Strategy? bestQuic = null; FindRow? bestQuicRow = null;
        int ctrlLimit = bestTlsRow?.ControlFailures ?? 0;
        // Kıyas noktası: QUIC desync'i yokken (winws'in çalışması için en az bir bileşen gerekir).
        if (bestTls != null)
            rows.Add(await TryAsync("quic", new Strategy { Id = "(yok)" }, new Selection(bestTls, null, null, hostlistFiles, targets), domains, quic: true));
        foreach (var cand in catalog.Quic)
        {
            ct.ThrowIfCancellationRequested();
            var row = await TryAsync("quic", cand, new Selection(bestTls, cand, null, hostlistFiles, targets), domains, quic: true);
            rows.Add(row);
            if (row.Started && row.QuicRate > 0 && row.ControlFailures <= ctrlLimit &&
                (bestQuicRow == null || row.QuicRate > bestQuicRow.QuicRate))
            { bestQuic = cand; bestQuicRow = row; }
            if (EarlyStop && row.Started && row.QuicTotal > 0 && row.QuicOk == row.QuicTotal && row.ControlFailures <= ctrlLimit) break;
        }
        log(bestQuic == null ? "Hiçbir QUIC adayı engelli adlarda QUIC el sıkışmasını geçiremedi." : $"En iyi QUIC: {bestQuic.Id} ({bestQuicRow!.QuicOk}/{bestQuicRow.QuicTotal})");
        return (rows, bestTls, bestQuic);
    }

    static bool Perfect(FindRow r) => r.Started && r.TargetTotal > 0 && r.TargetOk == r.TargetTotal && r.ControlFailures == 0;

    /// <summary>Hedef oranı yüksek olan; eşitse kontrolü daha az bozan; eşitse listede önce gelen (mevcut) kazanır.</summary>
    static bool Better(FindRow a, FindRow b) =>
        a.TargetRate > b.TargetRate + 1e-9 || (Math.Abs(a.TargetRate - b.TargetRate) < 1e-9 && a.ControlFailures < b.ControlFailures);

    async Task<FindRow> TryAsync(string kind, Strategy cand, Selection sel, IReadOnlyList<DomainSpec> domains, bool quic)
    {
        var row = new FindRow { Kind = kind, Id = cand.Id };
        log($"[{kind}] {cand.Id}: {cand.Args}");
        try
        {
            engine.Start(sel, Path.Combine(paths.State, "logs", $"winws-find-{DateTime.Now:yyyyMMdd}.log"));
            row.Started = await engine.WaitReadyAsync(TimeSpan.FromSeconds(2));
            if (!row.Started) { row.ExitCode = engine.ExitCode; log($"   winws hemen kapandı (çıkış kodu {row.ExitCode}); log'a bakın."); return row; }

            Probe.Quic = quic;
            var rep = await ProbeRunner.RunAsync(domains, Probe, $"find-{kind}-{cand.Id}", _ => { }, stun: false);
            row.ReportFile = ProbeRunner.Save(rep, Path.Combine(paths.Results, "find"));
            foreach (var r in rep.Results.Where(r => r.TestIp != null))
            {
                if (r.Group == "control")
                    row.ControlFailures += (r.Trials - r.TlsOk) + (r.Trials - r.HttpOk);
                else
                {
                    row.TargetOk += r.TlsOk + r.HttpOk;
                    row.TargetTotal += 2 * r.Trials;
                    if (quic && r.QuicCtrl.Any(q => q.Outcome == Outcome.Ok)) { row.QuicOk += r.QuicOk; row.QuicTotal += r.Quic.Count; }
                }
            }
            log($"   hedef {row.TargetOk}/{row.TargetTotal}  kontrol hatası {row.ControlFailures}" + (quic ? $"  QUIC {row.QuicOk}/{row.QuicTotal}" : ""));
        }
        catch (Exception ex) { log($"   hata: {ex.Message}"); }
        finally { engine.Stop(); await Task.Delay(1000); }
        return row;
    }
}
