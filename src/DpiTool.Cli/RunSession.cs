using DpiTool.Config;
using DpiTool.Dns;
using DpiTool.Engine;

namespace DpiTool.Cli;

/// <summary>
/// Bir çalışma oturumu: winws + (dns=local ise) DoH yönlendirici + sistem DNS değişikliği.
/// Hem konsoldaki `run` hem Windows servisi bunu kullanır. Tek geri alma yolu <see cref="Cleanup"/>:
/// DNS'i yedekten döndürür, yönlendiriciyi ve winws'i kapatır. Birden çok kez çağrılabilir.
/// </summary>
sealed class RunSession : IDisposable
{
    readonly WinwsEngine _eng;
    readonly Selection _sel;
    readonly IspProfile _profile;
    readonly DnsManager _dns;
    readonly Action<string> _log;
    readonly object _gate = new();
    DohForwarder? _fwd;
    bool _dnsChanged, _cleaned;

    public string DnsMode { get; }
    public string LogFile { get; }

    public RunSession(AppPaths paths, WinwsEngine eng, Selection sel, IspProfile profile, string dnsMode, Action<string> log)
    {
        if (dnsMode is not ("local" or "windows" or "none")) throw new ArgumentException("dns modu local|windows|none olmalı");
        _eng = eng; _sel = sel; _profile = profile; _log = log;
        _dns = new DnsManager(paths);
        DnsMode = dnsMode;
        LogFile = Path.Combine(paths.State, "logs", $"winws-run-{DateTime.Now:yyyyMMdd}.log");
    }

    public bool EngineRunning => !_sel.HasEngine || _eng.IsRunning;
    public int? EngineExitCode => _eng.ExitCode;
    public string Describe() =>
        $"profil={_profile.Id} dns={DnsMode} tls={_sel.Tls?.Id ?? "-"} quic={_sel.Quic?.Id ?? "-"} voice={_sel.Voice?.Id ?? "-"}  winws PID {_eng.Pid}";

    /// <summary>winws'i başlatır; hemen kapanırsa (geçersiz argüman, sürücü hatası) false.</summary>
    public async Task<bool> StartEngineAsync()
    {
        if (!_sel.HasEngine) return true;
        _eng.Start(_sel, LogFile);
        if (await _eng.WaitReadyAsync(TimeSpan.FromSeconds(2))) return true;
        _log($"winws başlar başlamaz kapandı (çıkış kodu {_eng.ExitCode}). Log: {LogFile}");
        return false;
    }

    /// <summary>dns=local ise 127.0.0.1:53 / [::1]:53'te yönlendiriciyi açar (sistem DNS'i henüz değişmez).</summary>
    public void StartForwarder()
    {
        if (DnsMode != "local") return;
        _fwd = new DohForwarder(DohForwarder.UpstreamsFrom(_profile.DnsServers), 53, _log);
        _fwd.Start();
    }

    /// <summary>Yönlendirici DoH sunucularına ulaşabiliyor mu (dns=local değilse her zaman true).</summary>
    public async Task<(bool Ok, string Detail)> SelfTestAsync() =>
        _fwd == null ? (true, "yönlendirici yok") : await _fwd.SelfTestAsync();

    /// <summary>Sistem DNS'ini değiştirir (önce yedek). Cleanup çalıştıysa hiçbir şey yapmaz.</summary>
    public void ApplyDns()
    {
        lock (_gate)
        {
            if (_cleaned || DnsMode == "none") return;
            try
            {
                if (DnsMode == "local") _dns.ApplyLocal(_profile.DnsServers);
                else _dns.Apply(_profile.DnsServers);
            }
            finally { _dnsChanged = _dns.HasBackup; } // also restore a partially applied script
        }
    }

    public void Cleanup()
    {
        lock (_gate)
        {
            if (_cleaned) return;
            _cleaned = true;
            if (_dnsChanged)
            {
                try { _dns.Revert(); _log("DNS eski haline döndü."); }
                catch (Exception ex) { _log($"DNS geri alınamadı: {ex.Message}  Elle: yolacdpi dns revert --yes  (ya da kurtar.cmd)"); }
            }
            if (_fwd != null)
            {
                var (q, h, f) = _fwd.Stats;
                _log($"DNS yönlendirici: {q} sorgu, {h} önbellekten, {f} başarısız.");
                _fwd.Dispose();
                _fwd = null;
            }
            _eng.Stop();
        }
    }

    public void Dispose() => Cleanup();
}
