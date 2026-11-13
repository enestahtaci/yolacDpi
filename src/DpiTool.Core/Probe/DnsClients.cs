using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace DpiTool.Probe;

/// <summary>Bir çözümleyicinin tek bir alan adı için verdiği cevap.</summary>
public sealed record DnsAnswer(string Resolver, bool Ok, List<IPAddress> Ips, string? Error, int Rcode = 0, double Ms = 0)
{
    public string IpsText => Ips.Count == 0 ? "" : string.Join(' ', Ips);
}

public static class DnsClients
{
    /// <summary>İşletim sisteminin çözümleyicisi (bu makinede modem / ISS DNS'i).</summary>
    public static async Task<DnsAnswer> SystemAsync(string host, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            var ips = await System.Net.Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cts.Token);
            return new DnsAnswer("system", ips.Length > 0, ips.ToList(), ips.Length == 0 ? "no A" : null, 0, sw.Elapsed.TotalMilliseconds);
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.HostNotFound)
        {
            return new DnsAnswer("system", false, [], "NXDOMAIN/HostNotFound", 3, sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            return new DnsAnswer("system", false, [], Short(ex), 0, sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>
    /// DoH JSON API'si, sunucuya IP ile bağlanılır (alan adı çözmek gerekmez, SNI gönderilmez).
    /// Cloudflare (1.1.1.1) ve Google (8.8.8.8) sertifikaları IP SAN içerir.
    /// </summary>
    public static async Task<DnsAnswer> DohAsync(HttpClient http, string name, string urlTemplate, string host, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, string.Format(urlTemplate, Uri.EscapeDataString(host)));
            req.Headers.Accept.ParseAdd("application/dns-json");
            using var resp = await http.SendAsync(req, cts.Token);
            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            int status = doc.RootElement.GetProperty("Status").GetInt32();
            var ips = new List<IPAddress>();
            if (doc.RootElement.TryGetProperty("Answer", out var ans))
                foreach (var a in ans.EnumerateArray())
                    if (a.GetProperty("type").GetInt32() == 1 && IPAddress.TryParse(a.GetProperty("data").GetString(), out var ip))
                        ips.Add(ip);
            return new DnsAnswer(name, status == 0 && ips.Count > 0, ips, status == 3 ? "NXDOMAIN" : (ips.Count == 0 ? $"rcode={status}, no A" : null), status, sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            return new DnsAnswer(name, false, [], Short(ex), 0, sw.Elapsed.TotalMilliseconds);
        }
    }

    /// <summary>Düz UDP DNS sorgusu (A kaydı). ISS'nin araya girip girmediğini görmek için.</summary>
    public static async Task<DnsAnswer> UdpAsync(string name, IPEndPoint server, string host, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var udp = new UdpClient(server.AddressFamily);
            ushort id = (ushort)Random.Shared.Next(1, 65535);
            var query = BuildQuery(id, host);
            using var cts = new CancellationTokenSource(timeout);
            await udp.SendAsync(query, server, cts.Token);
            while (true)
            {
                var res = await udp.ReceiveAsync(cts.Token);
                if (res.Buffer.Length < 12 || BinaryPrimitives.ReadUInt16BigEndian(res.Buffer) != id) continue;
                var (rcode, ips) = ParseResponse(res.Buffer);
                return new DnsAnswer(name, rcode == 0 && ips.Count > 0, ips, rcode == 3 ? "NXDOMAIN" : (ips.Count == 0 ? $"rcode={rcode}, no A" : null), rcode, sw.Elapsed.TotalMilliseconds);
            }
        }
        catch (OperationCanceledException)
        {
            return new DnsAnswer(name, false, [], "timeout", 0, sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            return new DnsAnswer(name, false, [], Short(ex), 0, sw.Elapsed.TotalMilliseconds);
        }
    }

    static byte[] BuildQuery(ushort id, string host)
    {
        var ms = new MemoryStream();
        Span<byte> hdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(hdr, id);
        hdr[2] = 0x01; // RD
        BinaryPrimitives.WriteUInt16BigEndian(hdr[4..], 1); // QDCOUNT
        ms.Write(hdr);
        foreach (var label in host.TrimEnd('.').Split('.'))
        {
            var b = System.Text.Encoding.ASCII.GetBytes(label);
            ms.WriteByte((byte)b.Length);
            ms.Write(b);
        }
        ms.WriteByte(0);
        ms.Write([0, 1, 0, 1]); // QTYPE=A, QCLASS=IN
        return ms.ToArray();
    }

    static (int rcode, List<IPAddress> ips) ParseResponse(byte[] buf)
    {
        int rcode = buf[3] & 0x0F;
        int qd = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(4));
        int an = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(6));
        int pos = 12;
        for (int i = 0; i < qd; i++) { pos = SkipName(buf, pos) + 4; }
        var ips = new List<IPAddress>();
        for (int i = 0; i < an && pos < buf.Length; i++)
        {
            pos = SkipName(buf, pos);
            ushort type = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(pos));
            ushort rdlen = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(pos + 8));
            pos += 10;
            if (type == 1 && rdlen == 4) ips.Add(new IPAddress(buf.AsSpan(pos, 4)));
            pos += rdlen;
        }
        return (rcode, ips);
    }

    static int SkipName(byte[] buf, int pos)
    {
        while (pos < buf.Length)
        {
            byte len = buf[pos];
            if (len == 0) return pos + 1;
            if ((len & 0xC0) == 0xC0) return pos + 2;
            pos += len + 1;
        }
        return pos;
    }

    public static string Short(Exception ex)
    {
        var e = ex;
        while (e.InnerException != null && e is not SocketException) e = e.InnerException;
        var msg = e is SocketException se ? $"socket:{se.SocketErrorCode}" : $"{e.GetType().Name}:{e.Message}";
        if (ex is OperationCanceledException || ex is TaskCanceledException) msg = "timeout";
        return msg.Length > 120 ? msg[..120] : msg;
    }

    /// <summary>Gerçek bir genel adres değilse (özel, döngü, bogon, ISS uyarı sayfası olabilir) true.</summary>
    public static bool IsBogon(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return false;
        return b[0] == 0 || b[0] == 10 || b[0] == 127 || (b[0] == 169 && b[1] == 254)
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || b[0] >= 224;
    }
}
