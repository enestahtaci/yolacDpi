using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace DpiTool.Dns;

/// <summary>
/// Yerel DNS yönlendirici: 127.0.0.1 / ::1 üzerinde UDP + TCP DNS dinler, her sorguyu
/// RFC 8484 DoH (application/dns-message) ile IP adresiyle bağlanılan sunuculara iletir.
/// Böylece kendi DNS istemcisini kullanan uygulamalar (Electron/Chromium, oyunlar) da şifreli DNS alır.
/// Yalnızca loopback'te dinler: başka makineler bu sunucuyu kullanamaz.
/// </summary>
public sealed class DohForwarder : IDisposable
{
    readonly IReadOnlyList<Uri> _upstreams;
    readonly int _port;
    readonly Action<string> _log;
    readonly HttpClient _http;
    readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    readonly CancellationTokenSource _cts = new();
    readonly List<Socket> _sockets = [];
    readonly List<TcpListener> _listeners = [];
    volatile int _preferred;
    long _queries, _cacheHits, _failures;
    DateTime _lastFailLog = DateTime.MinValue;

    public static readonly TimeSpan UpstreamTimeout = TimeSpan.FromSeconds(2);
    const int MaxCacheEntries = 10_000;

    sealed record CacheEntry(byte[] Response, DateTime Stored, DateTime Expires, (int Offset, uint Ttl)[] Ttls);

    public DohForwarder(IReadOnlyList<Uri> upstreams, int port, Action<string> log)
    {
        if (upstreams.Count == 0) throw new ArgumentException("En az bir DoH sunucusu gerekli.");
        _upstreams = upstreams; _port = port; _log = log;
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = UpstreamTimeout,
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            EnableMultipleHttp2Connections = true,
            AutomaticDecompression = DecompressionMethods.None,
            UseProxy = false,
        };
        _http = new HttpClient(handler)
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>Profildeki DNS IP'lerinden DoH adresleri (önce IPv4). Sunucuya IP ile bağlanılır, ad çözmek gerekmez.</summary>
    public static List<Uri> UpstreamsFrom(IEnumerable<string> ips) => ips
        .Select(IPAddress.Parse)
        .OrderBy(ip => ip.AddressFamily == AddressFamily.InterNetworkV6 ? 1 : 0)
        .Select(ip => new Uri(ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"https://[{ip}]/dns-query" : $"https://{ip}/dns-query"))
        .ToList();

    public (long Queries, long CacheHits, long Failures) Stats => (Interlocked.Read(ref _queries), Interlocked.Read(ref _cacheHits), Interlocked.Read(ref _failures));

    public void Start()
    {
        BindUdp(IPAddress.Loopback, required: true);
        BindTcp(IPAddress.Loopback, required: true);
        BindUdp(IPAddress.IPv6Loopback, required: false);
        BindTcp(IPAddress.IPv6Loopback, required: false);
    }

    void BindUdp(IPAddress addr, bool required)
    {
        Socket s;
        try
        {
            s = new Socket(addr.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            if (addr.AddressFamily == AddressFamily.InterNetworkV6) s.DualMode = false;
            // Windows: karşı taraf kapalıyken gelen ICMP "port unreachable" sonraki ReceiveFrom'u bozmasın (SIO_UDP_CONNRESET = kapalı).
            s.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null);
            s.Bind(new IPEndPoint(addr, _port));
        }
        catch (Exception ex)
        {
            if (required) throw new InvalidOperationException($"UDP {addr}:{_port} dinlenemiyor ({DpiTool.Probe.DnsClients.Short(ex)}). Başka bir DNS sunucusu bu portu kullanıyor olabilir.", ex);
            _log($"Uyarı: UDP [{addr}]:{_port} açılamadı, yalnız IPv4 kullanılacak ({DpiTool.Probe.DnsClients.Short(ex)})");
            return;
        }
        _sockets.Add(s);
        _ = Task.Run(() => UdpLoop(s));
    }

    void BindTcp(IPAddress addr, bool required)
    {
        TcpListener l;
        try
        {
            l = new TcpListener(addr, _port);
            if (addr.AddressFamily == AddressFamily.InterNetworkV6) l.Server.DualMode = false;
            l.Start(64);
        }
        catch (Exception ex)
        {
            if (required) throw new InvalidOperationException($"TCP {addr}:{_port} dinlenemiyor ({DpiTool.Probe.DnsClients.Short(ex)}).", ex);
            _log($"Uyarı: TCP [{addr}]:{_port} açılamadı ({DpiTool.Probe.DnsClients.Short(ex)})");
            return;
        }
        _listeners.Add(l);
        _ = Task.Run(() => TcpLoop(l));
    }

    async Task UdpLoop(Socket s)
    {
        var buf = new byte[4096];
        EndPoint any = new IPEndPoint(s.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
        while (!_cts.IsCancellationRequested)
        {
            SocketReceiveFromResult r;
            try { r = await s.ReceiveFromAsync(buf, SocketFlags.None, any, _cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            var query = buf.AsSpan(0, r.ReceivedBytes).ToArray();
            var client = r.RemoteEndPoint;
            _ = Task.Run(async () =>
            {
                try
                {
                    var resp = await ResolveAsync(query, _cts.Token);
                    if (resp == null) return;
                    resp = FitUdp(query, resp);
                    await s.SendToAsync(resp, SocketFlags.None, client, _cts.Token);
                }
                catch { /* istemci gitmiş olabilir */ }
            });
        }
    }

    async Task TcpLoop(TcpListener l)
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(_cts.Token); }
            catch { if (_cts.IsCancellationRequested) return; continue; }
            _ = Task.Run(async () =>
            {
                using var client = c;
                try
                {
                    var stream = client.GetStream();
                    var len = new byte[2];
                    while (true)
                    {
                        using var idle = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                        idle.CancelAfter(TimeSpan.FromSeconds(10));
                        await stream.ReadExactlyAsync(len, idle.Token);
                        var q = new byte[BinaryPrimitives.ReadUInt16BigEndian(len)];
                        await stream.ReadExactlyAsync(q, idle.Token);
                        var resp = await ResolveAsync(q, _cts.Token);
                        if (resp == null) return;
                        var outBuf = new byte[resp.Length + 2];
                        BinaryPrimitives.WriteUInt16BigEndian(outBuf, (ushort)resp.Length);
                        resp.CopyTo(outBuf, 2);
                        await stream.WriteAsync(outBuf, _cts.Token);
                    }
                }
                catch { /* bağlantı kapandı / zaman aşımı */ }
            });
        }
    }

    /// <summary>Bir DNS sorgusunu (wire format) çözer. Geçersiz paket için null; sunuculara ulaşılamazsa SERVFAIL.</summary>
    public async Task<byte[]?> ResolveAsync(byte[] query, CancellationToken ct)
    {
        if (query.Length < 12 || (query[2] & 0x80) != 0) return null; // çok kısa ya da bu bir cevap
        Interlocked.Increment(ref _queries);
        ushort id = BinaryPrimitives.ReadUInt16BigEndian(query);
        int qd = BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4));
        int qEnd = qd == 1 ? QuestionEnd(query) : -1;
        string? key = qEnd > 0 ? CacheKey(query, qEnd) : null;

        if (key != null && _cache.TryGetValue(key, out var hit))
        {
            var now = DateTime.UtcNow;
            if (now < hit.Expires)
            {
                Interlocked.Increment(ref _cacheHits);
                var copy = (byte[])hit.Response.Clone();
                BinaryPrimitives.WriteUInt16BigEndian(copy, id);
                uint age = (uint)(now - hit.Stored).TotalSeconds;
                foreach (var (off, ttl) in hit.Ttls) BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(off), ttl > age ? ttl - age : 0);
                return copy;
            }
            _cache.TryRemove(key, out _);
        }

        // RFC 8484 §4.1: önbellek dostu olsun diye kimlik 0 gönderilir, cevapta istemcinin kimliği geri yazılır.
        var wire = (byte[])query.Clone();
        BinaryPrimitives.WriteUInt16BigEndian(wire, 0);
        int start = _preferred;
        for (int i = 0; i < _upstreams.Count; i++)
        {
            int idx = (start + i) % _upstreams.Count;
            var resp = await PostAsync(_upstreams[idx], wire, ct);
            if (resp == null) continue;
            _preferred = idx;
            BinaryPrimitives.WriteUInt16BigEndian(resp, id);
            if (key != null) TryCache(key, resp);
            return resp;
        }
        Interlocked.Increment(ref _failures);
        if (DateTime.UtcNow - _lastFailLog > TimeSpan.FromSeconds(30))
        {
            _lastFailLog = DateTime.UtcNow;
            _log($"Uyarı: hiçbir DoH sunucusuna ulaşılamadı ({string.Join(", ", _upstreams)}); SERVFAIL dönülüyor.");
        }
        return ServFail(query, qEnd);
    }

    async Task<byte[]?> PostAsync(Uri url, byte[] wire, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(UpstreamTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(wire) };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            var body = await resp.Content.ReadAsByteArrayAsync(cts.Token);
            return body.Length >= 12 && (body[2] & 0x80) != 0 ? body : null;
        }
        catch { return null; }
    }

    /// <summary>Sistem DNS'ini değiştirmeden önce: sunuculardan biri gerçekten cevap veriyor mu?</summary>
    public async Task<(bool Ok, string Detail)> SelfTestAsync(string name = "example.com")
    {
        var q = BuildQuery(name, 1);
        var sw = Stopwatch.StartNew();
        var r = await ResolveAsync(q, _cts.Token);
        if (r == null || (r[3] & 0x0F) != 0) return (false, $"{name}: cevap yok / rcode={(r == null ? -1 : r[3] & 0x0F)}");
        return (true, $"{name} {sw.ElapsedMilliseconds} ms ({_upstreams[_preferred]})");
    }

    void TryCache(string key, byte[] resp)
    {
        int rcode = resp[3] & 0x0F;
        if ((resp[2] & 0x02) != 0 || (rcode != 0 && rcode != 3)) return; // kesik (TC) ya da hata cevabı saklanmaz
        if (_cache.Count >= MaxCacheEntries) _cache.Clear();
        var ttls = CollectTtls(resp, out uint min);
        if (ttls == null) return;
        uint life = ttls.Length == 0 ? 60u : Math.Clamp(min, 5u, 3600u);
        var now = DateTime.UtcNow;
        _cache[key] = new CacheEntry((byte[])resp.Clone(), now, now.AddSeconds(life), ttls);
    }

    // ------------------------------------------------------------------ DNS wire-format yardımcıları

    public static byte[] BuildQuery(string name, ushort qtype)
    {
        var ms = new MemoryStream();
        Span<byte> hdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(hdr, (ushort)Random.Shared.Next(1, 65535));
        hdr[2] = 0x01; // RD
        BinaryPrimitives.WriteUInt16BigEndian(hdr[4..], 1);
        ms.Write(hdr);
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var b = System.Text.Encoding.ASCII.GetBytes(label);
            ms.WriteByte((byte)b.Length); ms.Write(b);
        }
        ms.WriteByte(0);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(tail, qtype);
        BinaryPrimitives.WriteUInt16BigEndian(tail[2..], 1);
        ms.Write(tail);
        return ms.ToArray();
    }

    static int SkipName(ReadOnlySpan<byte> b, int pos)
    {
        while (pos < b.Length)
        {
            byte len = b[pos];
            if (len == 0) return pos + 1;
            if ((len & 0xC0) == 0xC0) return pos + 2 <= b.Length ? pos + 2 : -1;
            pos += len + 1;
        }
        return -1;
    }

    /// <summary>Tek sorulu bir mesajda soru bölümünün bittiği konum; bozuksa -1.</summary>
    static int QuestionEnd(ReadOnlySpan<byte> b)
    {
        int p = SkipName(b, 12);
        return p < 0 || p + 4 > b.Length ? -1 : p + 4;
    }

    /// <summary>Önbellek anahtarı: küçük harfe çevrilmiş soru bölümü + DO biti (DNSSEC isteyen ile istemeyen ayrı).</summary>
    static string CacheKey(byte[] q, int qEnd)
    {
        var s = q.AsSpan(12, qEnd - 12).ToArray();
        for (int i = 0; i < s.Length; i++) if (s[i] >= 'A' && s[i] <= 'Z') s[i] = (byte)(s[i] | 0x20);
        bool cd = (q[3] & 0x10) != 0;
        return Convert.ToHexString(s) + (cd ? "|cd" : "") + (HasDoBit(q, qEnd) ? "|do" : "");
    }

    static bool HasDoBit(byte[] q, int qEnd)
    {
        var opt = FindOpt(q, qEnd);
        // opt → CLASS(2) | ext-RCODE(1) VERSION(1) FLAGS(2): DO, FLAGS'ın en üst biti.
        return opt >= 0 && opt + 6 <= q.Length && (q[opt + 4] & 0x80) != 0;
    }

    /// <summary>Ek bölümdeki OPT kaydının (EDNS) TYPE alanından sonraki konumu: [CLASS(2) TTL(4) RDLEN(2)]; yoksa -1.</summary>
    static int FindOpt(byte[] m, int qEnd)
    {
        int an = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(6)), ns = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(8)), ar = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(10));
        int p = qEnd;
        for (int i = 0; i < an + ns + ar; i++)
        {
            p = SkipName(m, p);
            if (p < 0 || p + 10 > m.Length) return -1;
            ushort type = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p));
            if (i >= an + ns && type == 41) return p + 2;
            p += 10 + BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p + 8));
        }
        return -1;
    }

    /// <summary>OPT dışındaki tüm kayıtların TTL konumları ve en küçük TTL. Bozuk mesajda null.</summary>
    static (int, uint)[]? CollectTtls(byte[] m, out uint min)
    {
        min = uint.MaxValue;
        int qd = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(4));
        int total = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(6)) + BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(8)) + BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(10));
        int p = 12;
        for (int i = 0; i < qd; i++) { p = SkipName(m, p); if (p < 0) return null; p += 4; }
        var list = new List<(int, uint)>();
        for (int i = 0; i < total; i++)
        {
            p = SkipName(m, p);
            if (p < 0 || p + 10 > m.Length) return null;
            ushort type = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p));
            if (type != 41)
            {
                uint ttl = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p + 4));
                list.Add((p + 4, ttl));
                min = Math.Min(min, ttl);
            }
            p += 10 + BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p + 8));
            if (p > m.Length) return null;
        }
        return list.ToArray();
    }

    /// <summary>UDP istemcisinin kabul ettiği boyutu aşan cevabı keser (TC=1); istemci TCP ile yeniden sorar.</summary>
    static byte[] FitUdp(byte[] query, byte[] resp)
    {
        int qEnd = BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4)) == 1 ? QuestionEnd(query) : -1;
        int max = 512;
        if (qEnd > 0) { var opt = FindOpt(query, qEnd); if (opt >= 0) max = Math.Max(512, (int)BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(opt))); }
        if (resp.Length <= max) return resp;
        int qLen = qEnd > 0 ? qEnd - 12 : 0;
        var t = new byte[12 + qLen];
        resp.AsSpan(0, 4).CopyTo(t);
        t[2] |= 0x02; // TC
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(4), (ushort)(qLen > 0 ? 1 : 0));
        if (qLen > 0) query.AsSpan(12, qLen).CopyTo(t.AsSpan(12));
        return t;
    }

    static byte[] ServFail(byte[] query, int qEnd)
    {
        int qLen = qEnd > 0 ? qEnd - 12 : 0;
        var r = new byte[12 + qLen];
        query.AsSpan(0, 4).CopyTo(r);
        r[2] = (byte)(0x80 | (query[2] & 0x79)); // QR + opcode + RD
        r[3] = 0x80 | 0x02;                       // RA + SERVFAIL
        BinaryPrimitives.WriteUInt16BigEndian(r.AsSpan(4), (ushort)(qLen > 0 ? 1 : 0));
        if (qLen > 0) query.AsSpan(12, qLen).CopyTo(r.AsSpan(12));
        return r;
    }

    public void Dispose()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        foreach (var s in _sockets) { try { s.Dispose(); } catch { } }
        foreach (var l in _listeners) { try { l.Stop(); } catch { } }
        _http.Dispose();
    }
}
