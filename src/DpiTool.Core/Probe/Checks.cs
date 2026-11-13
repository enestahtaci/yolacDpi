#pragma warning disable CA1416 // Windows hedefli; QUIC desteği çalışma anında kontrol ediliyor.
using System.Diagnostics;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace DpiTool.Probe;

/// <summary>
/// Bir denemenin sonucu.
/// Ok: tamamlandı. Alert: sunucu TLS/QUIC düzeyinde cevap verdi ama reddetti (yani paket karşıya ulaştı).
/// Reset: TCP RST geldi. Closed: bağlantı sessizce kapandı (FIN/EOF). Timeout: cevap yok.
/// Refused: TCP bağlantısı reddedildi. TcpTimeout: TCP el sıkışması bile tamamlanmadı.
/// </summary>
public enum Outcome { Ok, Alert, Reset, Closed, Timeout, Refused, TcpTimeout, TcpReset, Unsupported, Error }

public sealed record TlsTrial(string Sni, Outcome Outcome, bool TcpOk, double Ms, string? Detail, string? CertPolicy, string? Protocol)
{
    /// <summary>Paket sunucuya ulaştı ve sunucu bir şey söyledi mi?</summary>
    public bool ServerResponded => Outcome is Outcome.Ok or Outcome.Alert;
}

public sealed record HttpTrial(Outcome Outcome, int Status, string? Version, long Bytes, long? ContentLength, bool Partial, bool H3Advertised, double Ms, string? Detail);

public sealed record QuicTrial(string Sni, Outcome Outcome, double Ms, string? Detail)
{
    public bool ServerResponded => Outcome is Outcome.Ok or Outcome.Alert;
}

public static class Checks
{
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36";

    public static async Task<TlsTrial> TlsAsync(IPAddress ip, string sni, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        using var sock = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await sock.ConnectAsync(ip, 443, cts.Token);
        }
        catch (Exception ex)
        {
            var o = ex is OperationCanceledException ? Outcome.TcpTimeout
                : ex is SocketException { SocketErrorCode: SocketError.ConnectionRefused } ? Outcome.Refused
                : ex is SocketException { SocketErrorCode: SocketError.ConnectionReset } ? Outcome.TcpReset
                : ex is SocketException { SocketErrorCode: SocketError.TimedOut } ? Outcome.TcpTimeout
                : Outcome.Error;
            return new TlsTrial(sni, o, false, sw.Elapsed.TotalMilliseconds, DnsClients.Short(ex), null, null);
        }

        string? policy = null;
        using var ns = new NetworkStream(sock, ownsSocket: false);
        using var ssl = new SslStream(ns, false, (_, _, _, errors) => { policy = errors.ToString(); return true; });
        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = sni,
                ApplicationProtocols = [SslApplicationProtocol.Http11],
                CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
            }, cts.Token);
            return new TlsTrial(sni, Outcome.Ok, true, sw.Elapsed.TotalMilliseconds, null, policy, ssl.SslProtocol.ToString());
        }
        catch (Exception ex)
        {
            return new TlsTrial(sni, ClassifyStreamError(ex), true, sw.Elapsed.TotalMilliseconds, DnsClients.Short(ex), policy, null);
        }
    }

    static Outcome ClassifyStreamError(Exception ex)
    {
        if (ex is OperationCanceledException) return Outcome.Timeout;
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is SocketException se)
                return se.SocketErrorCode switch
                {
                    SocketError.ConnectionReset or SocketError.ConnectionAborted => Outcome.Reset,
                    SocketError.TimedOut => Outcome.Timeout,
                    _ => Outcome.Error,
                };
            if (e is OperationCanceledException) return Outcome.Timeout;
            if (e is IOException && e.Message.Contains("EOF", StringComparison.OrdinalIgnoreCase)) return Outcome.Closed;
        }
        // Soket hatası yoksa ve kimlik doğrulama hatasıysa: sunucu TLS alert ile cevap verdi.
        return ex is AuthenticationException ? Outcome.Alert : Outcome.Error;
    }

    /// <summary>HTTPS GET; bağlantı verilen IP'ye sabitlenir (DNS'ten bağımsız). Her deneme yeni bağlantı.</summary>
    public static async Task<HttpTrial> HttpAsync(IPAddress ip, string host, string path, TimeSpan connectTimeout, TimeSpan totalTimeout, long cap = 4 * 1024 * 1024)
    {
        var sw = Stopwatch.StartNew();
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = connectTimeout,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.Zero,
            UseProxy = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
                CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck,
            },
            ConnectCallback = async (ctx, ct) =>
            {
                var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await s.ConnectAsync(ip, ctx.DnsEndPoint.Port, ct); return new NetworkStream(s, ownsSocket: true); }
                catch { s.Dispose(); throw; }
            },
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var cts = new CancellationTokenSource(totalTimeout);
        int status = 0; string? ver = null; long bytes = 0; long? cl = null; bool h3 = false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://{host}{path}")
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            req.Headers.UserAgent.ParseAdd(UserAgent);
            req.Headers.Accept.ParseAdd("text/html,application/json,*/*");
            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            status = (int)resp.StatusCode; ver = resp.Version.ToString();
            cl = resp.Content.Headers.ContentLength;
            if (resp.Headers.TryGetValues("alt-svc", out var alt)) h3 = alt.Any(a => a.Contains("h3", StringComparison.OrdinalIgnoreCase));
            await using var body = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new byte[64 * 1024];
            int n;
            while (bytes < cap && (n = await body.ReadAsync(buf, cts.Token)) > 0) bytes += n;
            bool partial = cl.HasValue && bytes < cl.Value && bytes < cap;
            return new HttpTrial(partial ? Outcome.Closed : Outcome.Ok, status, ver, bytes, cl, partial, h3, sw.Elapsed.TotalMilliseconds, partial ? "body shorter than Content-Length" : null);
        }
        catch (Exception ex)
        {
            // Başlık geldiyse ama gövde yarıda kaldıysa bu "yarım yükleme"dir.
            bool partial = status != 0;
            var o = ex is OperationCanceledException ? Outcome.Timeout : ClassifyStreamError(ex);
            return new HttpTrial(o, status, ver, bytes, cl, partial, h3, sw.Elapsed.TotalMilliseconds, DnsClients.Short(ex));
        }
    }

    /// <summary>QUIC (HTTP/3 ALPN) el sıkışması; IP'ye sabit, SNI verilen ad.</summary>
    public static async Task<QuicTrial> QuicAsync(IPAddress ip, string sni, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        if (!QuicConnection.IsSupported) return new QuicTrial(sni, Outcome.Unsupported, 0, "QuicConnection.IsSupported=false");
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await using var conn = await QuicConnection.ConnectAsync(new QuicClientConnectionOptions
            {
                RemoteEndPoint = new IPEndPoint(ip, 443),
                DefaultStreamErrorCode = 0x10c, // H3_REQUEST_CANCELLED
                DefaultCloseErrorCode = 0x100,  // H3_NO_ERROR
                HandshakeTimeout = timeout,
                ClientAuthenticationOptions = new SslClientAuthenticationOptions
                {
                    TargetHost = sni,
                    ApplicationProtocols = [SslApplicationProtocol.Http3],
                    RemoteCertificateValidationCallback = (_, _, _, _) => true,
                },
            }, cts.Token);
            return new QuicTrial(sni, Outcome.Ok, sw.Elapsed.TotalMilliseconds, conn.NegotiatedApplicationProtocol.ToString());
        }
        catch (Exception ex)
        {
            Outcome o = ex switch
            {
                OperationCanceledException => Outcome.Timeout,
                QuicException { QuicError: QuicError.ConnectionTimeout or QuicError.ConnectionIdle } => Outcome.Timeout,
                QuicException { QuicError: QuicError.ConnectionRefused } => Outcome.Alert,
                QuicException { QuicError: QuicError.TransportError or QuicError.ConnectionAborted } => Outcome.Alert,
                AuthenticationException => Outcome.Alert,
                _ => Outcome.Error,
            };
            return new QuicTrial(sni, o, sw.Elapsed.TotalMilliseconds, DnsClients.Short(ex));
        }
    }

    /// <summary>STUN Binding isteği: genel UDP erişimi (Discord ses / oyun trafiğinin ön koşulu) var mı.</summary>
    public static async Task<(bool ok, double ms, string detail)> StunAsync(string host, int port, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var ips = await System.Net.Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork);
            if (ips.Length == 0) return (false, 0, "no A");
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            var req = new byte[20];
            req[1] = 0x01; // Binding Request
            req[4] = 0x21; req[5] = 0x12; req[6] = 0xA4; req[7] = 0x42; // magic cookie
            Random.Shared.NextBytes(req.AsSpan(8, 12));
            using var cts = new CancellationTokenSource(timeout);
            await udp.SendAsync(req, new IPEndPoint(ips[0], port), cts.Token);
            var res = await udp.ReceiveAsync(cts.Token);
            bool ok = res.Buffer.Length >= 20 && res.Buffer[0] == 0x01 && res.Buffer[1] == 0x01;
            return (ok, sw.Elapsed.TotalMilliseconds, $"{ips[0]} -> {res.Buffer.Length}B");
        }
        catch (Exception ex)
        {
            return (false, sw.Elapsed.TotalMilliseconds, DnsClients.Short(ex));
        }
    }
}
