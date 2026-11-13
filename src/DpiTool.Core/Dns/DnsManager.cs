using System.Diagnostics;
using System.Text.Json;
using DpiTool.Config;

namespace DpiTool.Dns;

public sealed class InterfaceDns
{
    public int Index { get; set; }
    public string Alias { get; set; } = "";
    public string Guid { get; set; } = "";
    public List<string> V4 { get; set; } = [];
    public List<string> V6 { get; set; } = [];
    /// <summary>Kullanıcının elle girdiği (statik) sunucular; boşsa DHCP/RA'dan geliyor.</summary>
    public string StaticV4 { get; set; } = "";
    public string StaticV6 { get; set; } = "";
}

public sealed class DohEntry
{
    public string ServerAddress { get; set; } = "";
    public string DohTemplate { get; set; } = "";
    public bool AutoUpgrade { get; set; }
    public bool AllowFallbackToUdp { get; set; }
}

public sealed class DnsSnapshot
{
    public DateTime Taken { get; set; }
    public List<InterfaceDns> Interfaces { get; set; } = [];
    public List<DohEntry> Doh { get; set; } = [];
    /// <summary>apply sırasında bizim eklediğimiz (önceden olmayan) DoH kayıtları; revert bunları siler.</summary>
    public List<string> AddedDoh { get; set; } = [];
}

/// <summary>
/// Windows'un yerleşik DoH'unu kullanarak sistem DNS'ini yönetir. Yalnızca Windows'un kendi
/// DnsClient cmdlet'lerini çağırır. apply önce yedek alır; revert yedeği aynen geri yükler.
/// apply/revert sistem ayarı değiştirir: CLI bunları yalnızca açık onayla (--yes) çalıştırır.
/// </summary>
public sealed class DnsManager
{
    readonly string _backupFile;
    public DnsManager(AppPaths paths) => _backupFile = Path.Combine(paths.State, "dns-backup.json");
    public string BackupFile => _backupFile;
    public bool HasBackup => File.Exists(_backupFile);

    // Varsayılan ağ geçidi olan, "Up" durumundaki arayüzler (Ethernet, Wi-Fi). Sanal/bağlantısız olanlar atlanır.
    const string ListInterfacesPs = """
        $ifs = Get-NetIPConfiguration | Where-Object { $_.NetAdapter.Status -eq 'Up' -and ($_.IPv4DefaultGateway -or $_.IPv6DefaultGateway) }
        $out = foreach ($i in $ifs) {
          $g = $i.NetAdapter.InterfaceGuid
          $v4 = (Get-DnsClientServerAddress -InterfaceIndex $i.InterfaceIndex -AddressFamily IPv4).ServerAddresses
          $v6 = (Get-DnsClientServerAddress -InterfaceIndex $i.InterfaceIndex -AddressFamily IPv6).ServerAddresses
          $s4 = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\$g" -Name NameServer -ErrorAction SilentlyContinue).NameServer
          $s6 = (Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\$g" -Name NameServer -ErrorAction SilentlyContinue).NameServer
          [pscustomobject]@{ Index=$i.InterfaceIndex; Alias=$i.InterfaceAlias; Guid="$g"; V4=@($v4); V6=@($v6); StaticV4="$s4"; StaticV6="$s6" }
        }
        ConvertTo-Json -InputObject @($out) -Depth 4 -Compress
        """;

    const string ListDohPs = """
        $d = Get-DnsClientDohServerAddress | ForEach-Object { [pscustomobject]@{ ServerAddress="$($_.ServerAddress)"; DohTemplate=$_.DohTemplate; AutoUpgrade=[bool]$_.AutoUpgrade; AllowFallbackToUdp=[bool]$_.AllowFallbackToUdp } }
        ConvertTo-Json -InputObject @($d) -Compress
        """;

    public DnsSnapshot Snapshot() => new()
    {
        Taken = DateTime.Now,
        Interfaces = RunJson<List<InterfaceDns>>(ListInterfacesPs),
        Doh = RunJson<List<DohEntry>>(ListDohPs),
    };

    /// <summary>Uygulanacak komutları üretir (önizleme için de kullanılır; çalıştırmaz).</summary>
    public List<string> PlanApply(DnsSnapshot snap, IReadOnlyList<string> servers)
    {
        var cmds = new List<string>();
        var known = snap.Doh.ToDictionary(d => d.ServerAddress, StringComparer.OrdinalIgnoreCase);
        foreach (var s in servers)
        {
            if (known.ContainsKey(s))
                cmds.Add($"Set-DnsClientDohServerAddress -ServerAddress '{s}' -AutoUpgrade $true -AllowFallbackToUdp $false");
            else
                cmds.Add($"Add-DnsClientDohServerAddress -ServerAddress '{s}' -DohTemplate '{TemplateFor(s)}' -AutoUpgrade $true -AllowFallbackToUdp $false");
        }
        var list = string.Join(",", servers.Select(s => $"'{s}'"));
        foreach (var i in snap.Interfaces)
            cmds.Add($"Set-DnsClientServerAddress -InterfaceIndex {i.Index} -ServerAddresses @({list})   # {i.Alias}");
        cmds.Add("Clear-DnsClientCache");
        return cmds;
    }

    /// <summary>
    /// Yerel yönlendirici modu: arayüz DNS'i önce 127.0.0.1 / ::1, ardından yedek olarak profildeki ilk IPv4/IPv6 sunucu (düz).
    /// Yönlendirici çökerse Windows yedeğe düşer: internet kesilmez, yalnız engelli adlar çözülemez.
    /// Windows DoH kayıtlarına dokunulmaz.
    /// </summary>
    public List<string> PlanApplyLocal(DnsSnapshot snap, IReadOnlyList<string> servers)
    {
        var ips = servers.Select(System.Net.IPAddress.Parse).ToList();
        var list = new List<string> { "127.0.0.1" };
        var v4 = ips.FirstOrDefault(i => i.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
        if (v4 != null) list.Add(v4.ToString());
        list.Add("::1");
        var v6 = ips.FirstOrDefault(i => i.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6);
        if (v6 != null) list.Add(v6.ToString());
        var arr = string.Join(",", list.Select(s => $"'{s}'"));
        var cmds = snap.Interfaces.Select(i => $"Set-DnsClientServerAddress -InterfaceIndex {i.Index} -ServerAddresses @({arr})   # {i.Alias}").ToList();
        cmds.Add("Clear-DnsClientCache");
        return cmds;
    }

    public void ApplyLocal(IReadOnlyList<string> servers)
    {
        var snap = Snapshot();
        if (!HasBackup) JsonCfg.Save(_backupFile, snap);
        RunScript(string.Join("\n", PlanApplyLocal(snap, servers).Select(c => c.Split('#')[0])));
    }

    public List<string> PlanRevert(DnsSnapshot backup)
    {
        var cmds = new List<string>();
        foreach (var i in backup.Interfaces)
        {
            var stat = Split(i.StaticV4).Concat(Split(i.StaticV6)).ToList();
            cmds.Add(stat.Count == 0
                ? $"Set-DnsClientServerAddress -InterfaceIndex {i.Index} -ResetServerAddresses   # {i.Alias} (DHCP'ye dön)"
                : $"Set-DnsClientServerAddress -InterfaceIndex {i.Index} -ServerAddresses @({string.Join(",", stat.Select(s => $"'{s}'"))})   # {i.Alias} (eski statik)");
        }
        foreach (var d in backup.Doh)
            cmds.Add($"Set-DnsClientDohServerAddress -ServerAddress '{d.ServerAddress}' -AutoUpgrade ${d.AutoUpgrade.ToString().ToLowerInvariant()} -AllowFallbackToUdp ${d.AllowFallbackToUdp.ToString().ToLowerInvariant()}");
        foreach (var a in backup.AddedDoh)
            cmds.Add($"Remove-DnsClientDohServerAddress -ServerAddress '{a}' -Confirm:$false");
        cmds.Add("Clear-DnsClientCache");
        return cmds;
    }

    public void Apply(IReadOnlyList<string> servers)
    {
        var snap = Snapshot();
        // İlk yedeği asla ezme: art arda apply çağrılırsa en baştaki (kullanıcının) ayarları korunur.
        if (!HasBackup)
        {
            snap.AddedDoh = servers.Where(s => !snap.Doh.Any(d => d.ServerAddress.Equals(s, StringComparison.OrdinalIgnoreCase))).ToList();
            JsonCfg.Save(_backupFile, snap);
        }
        RunScript(string.Join("\n", PlanApply(snap, servers).Select(c => c.Split('#')[0])));
    }

    public void Revert()
    {
        if (!HasBackup) throw new InvalidOperationException("Yedek yok (dns apply hiç yapılmamış ya da zaten geri alınmış).");
        var backup = JsonCfg.Load<DnsSnapshot>(_backupFile);
        RunScript(string.Join("\n", PlanRevert(backup).Select(c => c.Split('#')[0])));
        File.Move(_backupFile, _backupFile + $".reverted-{DateTime.Now:yyyyMMdd-HHmmss}");
    }

    // Kurtarma için: DNS'i 127.0.0.1 ya da ::1 olan TÜM arayüzler (bağlı olmayanlar dahil).
    const string LoopbackPs = """
        $r = Get-DnsClientServerAddress | Where-Object { $_.ServerAddresses -contains '127.0.0.1' -or $_.ServerAddresses -contains '::1' } |
             Sort-Object InterfaceIndex -Unique | ForEach-Object { [pscustomobject]@{ Index=$_.InterfaceIndex; Alias=$_.InterfaceAlias } }
        ConvertTo-Json -InputObject @($r) -Compress
        """;

    public sealed record IfRef(int Index, string Alias);

    /// <summary>DNS sunucusu olarak yerel adres (127.0.0.1 / ::1) gösteren arayüzler — yalnızca okur.</summary>
    public List<IfRef> LoopbackInterfaces() => RunJson<List<IfRef>>(LoopbackPs);

    public static string PlanResetToDhcp(IfRef i) => $"Set-DnsClientServerAddress -InterfaceIndex {i.Index} -ResetServerAddresses   # {i.Alias} (DHCP'ye dön)";

    /// <summary>Verilen arayüzlerin DNS'ini DHCP'ye (otomatiğe) döndürür ve önbelleği temizler.</summary>
    public void ResetToDhcp(IEnumerable<IfRef> ifs) =>
        RunScript(string.Join("\n", ifs.Select(i => PlanResetToDhcp(i).Split('#')[0]).Append("Clear-DnsClientCache")));

    public void ClearCache() => RunScript("Clear-DnsClientCache");

    static IEnumerable<string> Split(string s) => s.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);

    static string TemplateFor(string ip) => ip switch
    {
        "1.1.1.1" or "1.0.0.1" or "2606:4700:4700::1111" or "2606:4700:4700::1001" => "https://cloudflare-dns.com/dns-query",
        "8.8.8.8" or "8.8.4.4" or "2001:4860:4860::8888" or "2001:4860:4860::8844" => "https://dns.google/dns-query",
        "9.9.9.9" or "149.112.112.112" or "2620:fe::fe" or "2620:fe::9" => "https://dns.quad9.net/dns-query",
        _ => throw new ArgumentException($"{ip} için bilinen bir DoH şablonu yok"),
    };

    static T RunJson<T>(string script)
    {
        var json = RunScript(script).Trim();
        if (json.Length == 0) json = "[]";
        return JsonSerializer.Deserialize<T>(json, JsonCfg.Options)!;
    }

    static string RunScript(string script)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                     "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ErrorActionPreference='Stop'; " + script })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"PowerShell hatası ({p.ExitCode}): {stderr.Trim()}");
        return stdout;
    }
}
