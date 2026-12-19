using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using static GptDegradeCheck.Lang;

namespace GptDegradeCheck
{
    /// <summary>
    /// Minimal local HTTP(S) proxy. ChatGPT is started with --proxy-server pointing here.
    /// Connections to ChatGPT / OpenAI hosts are decrypted (self-signed cert + --ignore-certificate-errors)
    /// so that chat-requirements responses can be read; everything else is tunnelled untouched.
    /// All outgoing connections can be chained to an upstream proxy (e.g. Clash at 127.0.0.1:7890).
    /// </summary>
    public sealed class ProxyCapture : IDisposable
    {
        public event Action<string> Log;
        public event Action<PowResult> Result;

        readonly TcpListener _listener;
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        readonly ConcurrentDictionary<string, X509Certificate2> _certs = new ConcurrentDictionary<string, X509Certificate2>();
        public string UpstreamHost { get; }
        public int UpstreamPort { get; }
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        int _mitmCount, _errCount;
        internal static bool ValidateUpstream = true; // tests only
        internal static Func<string, X509Certificate2> CertOverride; // tests only (runtimes without CertificateRequest)

        public ProxyCapture(int port, string upstream)
        {
            if (!string.IsNullOrWhiteSpace(upstream) && TryParseHostPort(upstream, out var h, out var p))
            { UpstreamHost = h; UpstreamPort = p; }
            _listener = new TcpListener(IPAddress.Loopback, port);
        }

        public void Start()
        {
            _listener.Start();
            Task.Run(AcceptLoop);
            Log?.Invoke(T($"Local proxy started on 127.0.0.1:{Port}, upstream: {(UpstreamHost == null ? "direct" : UpstreamHost + ":" + UpstreamPort)}", $"本地代理已启动 127.0.0.1:{Port}，上游：{(UpstreamHost == null ? "直连" : UpstreamHost + ":" + UpstreamPort)}"));
        }

        public static bool IsInterceptHost(string host)
        {
            host = host.ToLowerInvariant();
            return host == "chatgpt.com" || host.EndsWith(".chatgpt.com")
                || host == "chat.openai.com" || host == "openai.com" || host.EndsWith(".openai.com");
        }

        static bool TryParseHostPort(string s, out string host, out int port)
        {
            host = null; port = 0;
            s = s.Trim();
            int i = s.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0) s = s.Substring(i + 3);
            s = s.TrimEnd('/');
            int c = s.LastIndexOf(':');
            if (c <= 0 || !int.TryParse(s.Substring(c + 1), out port)) return false;
            host = s.Substring(0, c);
            return true;
        }

        /// <summary>Read the Windows system proxy (what Clash / v2rayN set in "system proxy" mode).</summary>
        public static string DetectSystemProxy()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    if (k == null) return null;
                    if (!(k.GetValue("ProxyEnable") is int en) || en == 0) return null;
                    var server = k.GetValue("ProxyServer") as string;
                    if (string.IsNullOrWhiteSpace(server)) return null;
                    if (server.Contains("="))
                    {
                        // "http=127.0.0.1:7890;https=127.0.0.1:7890;socks=..."
                        string http = null;
                        foreach (var part in server.Split(';'))
                        {
                            var kv = part.Split(new[] { '=' }, 2);
                            if (kv.Length != 2) continue;
                            if (kv[0].Trim().Equals("https", StringComparison.OrdinalIgnoreCase)) return kv[1].Trim();
                            if (kv[0].Trim().Equals("http", StringComparison.OrdinalIgnoreCase)) http = kv[1].Trim();
                        }
                        return http;
                    }
                    return server.Trim();
                }
            }
            catch { return null; }
        }

        async Task AcceptLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await _listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch { break; }
                _ = Task.Run(() => HandleClient(c));
            }
        }

        async Task HandleClient(TcpClient client)
        {
            using (client)
            {
                client.NoDelay = true;
                var cs = client.GetStream();
                try
                {
                    var head = await ReadHead(cs).ConfigureAwait(false);
                    if (head == null) return;
                    string first = head.Text.Substring(0, head.Text.IndexOf("\r\n", StringComparison.Ordinal));
                    var parts = first.Split(' ');
                    if (parts.Length < 3) return;

                    if (parts[0].Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                    {
                        TryParseHostPort(parts[1], out var host, out var port);
                        if (host == null) return;
                        var okBytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                        if (IsInterceptHost(host) && port == 443)
                        {
                            await cs.WriteAsync(okBytes, 0, okBytes.Length).ConfigureAwait(false);
                            await Mitm(cs, head.Extra, host).ConfigureAwait(false);
                        }
                        else
                        {
                            using (var up = await OpenUpstream(host, port).ConfigureAwait(false))
                            {
                                await cs.WriteAsync(okBytes, 0, okBytes.Length).ConfigureAwait(false);
                                var us = up.GetStream();
                                if (head.Extra.Length > 0) await us.WriteAsync(head.Extra, 0, head.Extra.Length).ConfigureAwait(false);
                                await Pump(cs, us).ConfigureAwait(false);
                            }
                        }
                    }
                    else
                    {
                        // plain http:// request through the proxy
                        var uri = new Uri(parts[1]);
                        using (var up = UpstreamHost != null ? await Connect(UpstreamHost, UpstreamPort) : await Connect(uri.Host, uri.Port))
                        {
                            var us = up.GetStream();
                            string text = head.Text;
                            if (UpstreamHost == null) text = parts[0] + " " + uri.PathAndQuery + " " + parts[2] + text.Substring(first.Length);
                            text = ForceClose(text, false);
                            var b = Encoding.ASCII.GetBytes(text);
                            await us.WriteAsync(b, 0, b.Length).ConfigureAwait(false);
                            if (head.Extra.Length > 0) await us.WriteAsync(head.Extra, 0, head.Extra.Length).ConfigureAwait(false);
                            await Pump(cs, us).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex)
                {
                    // client or server went away; report the first few problems for diagnosis
                    if (Interlocked.Increment(ref _errCount) <= 15)
                        Log?.Invoke(T("[proxy] Connection error: ", "[代理] 连接出错：") + ex.GetBaseException().GetType().Name + " " + ex.GetBaseException().Message);
                }
            }
        }

        async Task Mitm(NetworkStream raw, byte[] early, string host)
        {
            Stream inner = raw;
            if (early.Length > 0) inner = new PrefixStream(early, raw);
            using (var ssl = new SslStream(inner, false))
            {
                await ssl.AuthenticateAsServerAsync(CertFor(host), false, SslProtocols.None, false).ConfigureAwait(false);
                if (Interlocked.Increment(ref _mitmCount) == 1)
                    Log?.Invoke(T($"Local proxy decrypted a connection to {host} (certificate handshake OK)", $"本地代理已成功解密 {host} 的连接（证书握手正常）"));

                // one request per decrypted connection; we force "Connection: close" upstream
                var head = await ReadHead(ssl).ConfigureAwait(false);
                if (head == null) return;
                string first = head.Text.Substring(0, head.Text.IndexOf("\r\n", StringComparison.Ordinal));
                var parts = first.Split(' ');
                string path = parts.Length > 1 ? parts[1] : "";
                bool isUpgrade = HasHeader(head.Text, "upgrade");
                bool isTarget = path.IndexOf("chat-requirements", StringComparison.OrdinalIgnoreCase) >= 0
                                && !parts[0].Equals("OPTIONS", StringComparison.OrdinalIgnoreCase);

                string text = isUpgrade ? head.Text : ForceClose(head.Text, isTarget);
                if (isTarget) Log?.Invoke(T($"[proxy] Captured request {parts[0]} https://{host}{path}", $"[代理] 捕获请求 {parts[0]} https://{host}{path}"));

                using (var up = await OpenUpstream(host, 443).ConfigureAwait(false))
                using (var us = new SslStream(up.GetStream(), false, (a, b, c, e) => !ValidateUpstream || e == SslPolicyErrors.None))
                {
                    await us.AuthenticateAsClientAsync(host, null, SslProtocols.None, true).ConfigureAwait(false);
                    var hb = Encoding.ASCII.GetBytes(text);
                    await us.WriteAsync(hb, 0, hb.Length).ConfigureAwait(false);
                    if (head.Extra.Length > 0) await us.WriteAsync(head.Extra, 0, head.Extra.Length).ConfigureAwait(false);
                    await us.FlushAsync().ConfigureAwait(false);

                    MemoryStream tee = isTarget ? new MemoryStream() : null;
                    await Pump(ssl, us, tee).ConfigureAwait(false);
                    if (tee != null) ParseCaptured(tee.ToArray(), "https://" + host + path);
                }
            }
        }

        void ParseCaptured(byte[] data, string url)
        {
            try
            {
                int sep = IndexOf(data, new byte[] { 13, 10, 13, 10 });
                if (sep < 0) { Log?.Invoke(T("[proxy] Incomplete response", "[代理] 响应不完整")); return; }
                string headText = Encoding.ASCII.GetString(data, 0, sep);
                byte[] body = new byte[data.Length - sep - 4];
                Buffer.BlockCopy(data, sep + 4, body, 0, body.Length);
                string status = headText.Split(new[] { "\r\n" }, StringSplitOptions.None)[0];
                Log?.Invoke(T("[proxy] Response ", "[代理] 响应 ") + status);
                if (HeaderValue(headText, "transfer-encoding")?.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
                    body = Dechunk(body);
                string enc = HeaderValue(headText, "content-encoding")?.Trim().ToLowerInvariant();
                if (enc == "gzip") body = Inflate(new GZipStream(new MemoryStream(body), CompressionMode.Decompress));
                else if (enc == "deflate") body = Inflate(new DeflateStream(new MemoryStream(body), CompressionMode.Decompress));
                else if (!string.IsNullOrEmpty(enc) && enc != "identity") { Log?.Invoke(T("[proxy] Unsupported compression: ", "[代理] 无法解码的压缩格式：") + enc); return; }
                string json = Encoding.UTF8.GetString(body);
                var pr = Risk.Extract(Json.Parse(json), url);
                if (pr == null) { Log?.Invoke(T("[proxy] No proofofwork in the response: ", "[代理] 响应中未找到 proofofwork：") + CdpMonitor.Short(json, 300)); return; }
                pr.Source = T("Local proxy", "本地代理");
                Result?.Invoke(pr);
            }
            catch (Exception ex) { Log?.Invoke(T("[proxy] Failed to parse the response: ", "[代理] 解析响应失败：") + ex.Message); }
        }

        // ---------- helpers ----------

        async Task<TcpClient> OpenUpstream(string host, int port)
        {
            if (UpstreamHost == null) return await Connect(host, port).ConfigureAwait(false);
            var c = await Connect(UpstreamHost, UpstreamPort).ConfigureAwait(false);
            var s = c.GetStream();
            var req = Encoding.ASCII.GetBytes($"CONNECT {host}:{port} HTTP/1.1\r\nHost: {host}:{port}\r\nProxy-Connection: keep-alive\r\n\r\n");
            await s.WriteAsync(req, 0, req.Length).ConfigureAwait(false);
            var resp = await ReadHead(s).ConfigureAwait(false);
            if (resp == null || !(resp.Text.StartsWith("HTTP/1.1 200") || resp.Text.StartsWith("HTTP/1.0 200")))
            {
                c.Dispose();
                throw new IOException(T("Upstream proxy refused CONNECT ", "上游代理拒绝 CONNECT ") + host + T(": ", "：") + (resp?.Text.Split('\r')[0] ?? T("no response", "无响应")));
            }
            return c;
        }

        static async Task<TcpClient> Connect(string host, int port)
        {
            var c = new TcpClient { NoDelay = true };
            await c.ConnectAsync(host, port).ConfigureAwait(false);
            return c;
        }

        static string ForceClose(string headText, bool identity)
        {
            var lines = headText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var sb = new StringBuilder();
            sb.Append(lines[0]).Append("\r\n");
            for (int i = 1; i < lines.Length; i++)
            {
                var l = lines[i];
                if (l.Length == 0) continue;
                string name = l.Split(':')[0].Trim().ToLowerInvariant();
                if (name == "connection" || name == "proxy-connection" || name == "keep-alive") continue;
                if (identity && name == "accept-encoding") continue;
                sb.Append(l).Append("\r\n");
            }
            sb.Append("Connection: close\r\n");
            if (identity) sb.Append("Accept-Encoding: identity\r\n");
            sb.Append("\r\n");
            return sb.ToString();
        }

        static bool HasHeader(string head, string name) => HeaderValue(head, name) != null;

        static string HeaderValue(string head, string name)
        {
            foreach (var l in head.Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                int c = l.IndexOf(':');
                if (c > 0 && l.Substring(0, c).Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                    return l.Substring(c + 1).Trim();
            }
            return null;
        }

        sealed class Head { public string Text; public byte[] Extra; }

        /// <summary>Read until CRLFCRLF. Text includes the terminating blank line; Extra = bytes read past it.</summary>
        static async Task<Head> ReadHead(Stream s)
        {
            var buf = new byte[8192];
            var ms = new MemoryStream();
            while (ms.Length < 256 * 1024)
            {
                int n = await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false);
                if (n <= 0) return null;
                ms.Write(buf, 0, n);
                var all = ms.GetBuffer();
                int idx = IndexOf(all, new byte[] { 13, 10, 13, 10 }, (int)ms.Length);
                if (idx >= 0)
                {
                    int end = idx + 4;
                    var extra = new byte[ms.Length - end];
                    Buffer.BlockCopy(all, end, extra, 0, extra.Length);
                    return new Head { Text = Encoding.ASCII.GetString(all, 0, end), Extra = extra };
                }
            }
            return null;
        }

        static int IndexOf(byte[] a, byte[] pat, int len = -1)
        {
            if (len < 0) len = a.Length;
            for (int i = 0; i + pat.Length <= len; i++)
            {
                int j = 0;
                while (j < pat.Length && a[i + j] == pat[j]) j++;
                if (j == pat.Length) return i;
            }
            return -1;
        }

        /// <summary>Copy both directions until the server side closes.</summary>
        static async Task Pump(Stream client, Stream server, MemoryStream tee = null)
        {
            var up = CopyAsync(client, server, null);
            var down = CopyAsync(server, client, tee);
            await Task.WhenAny(up, down).ConfigureAwait(false);
            if (tee != null && !down.IsCompleted) await Task.WhenAny(down, Task.Delay(3000)).ConfigureAwait(false);
        }

        static async Task CopyAsync(Stream from, Stream to, MemoryStream tee)
        {
            var buf = new byte[32768];
            try
            {
                while (true)
                {
                    int n = await from.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false);
                    if (n <= 0) break;
                    tee?.Write(buf, 0, n);
                    await to.WriteAsync(buf, 0, n).ConfigureAwait(false);
                    await to.FlushAsync().ConfigureAwait(false);
                }
            }
            catch { }
        }

        static byte[] Dechunk(byte[] b)
        {
            var o = new MemoryStream();
            int i = 0;
            while (i < b.Length)
            {
                int eol = IndexOf(Slice(b, i), new byte[] { 13, 10 });
                if (eol < 0) break;
                string sz = Encoding.ASCII.GetString(b, i, eol).Split(';')[0].Trim();
                int n = Convert.ToInt32(sz, 16);
                i += eol + 2;
                if (n == 0) break;
                o.Write(b, i, Math.Min(n, b.Length - i));
                i += n + 2;
            }
            return o.ToArray();
        }

        static byte[] Slice(byte[] b, int start) { var r = new byte[b.Length - start]; Buffer.BlockCopy(b, start, r, 0, r.Length); return r; }

        static byte[] Inflate(Stream s) { using (s) using (var o = new MemoryStream()) { s.CopyTo(o); return o.ToArray(); } }

        X509Certificate2 CertFor(string host) => CertOverride != null ? CertOverride(host) : _certs.GetOrAdd(host, h => MakeCert(h));

        static X509Certificate2 MakeCert(string h)
        {
            using (var rsa = RSA.Create())
            {
                rsa.KeySize = 2048;
                var req = new CertificateRequest("CN=" + h, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                try { AddSan(req, h); } catch { /* not available on some runtimes; optional with --ignore-certificate-errors */ }
                req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
                using (var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30)))
                {
                    // round-trip through PFX so SChannel can use the private key
                    return new X509Certificate2(cert.Export(X509ContentType.Pfx, ""), "", X509KeyStorageFlags.Exportable);
                }
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void AddSan(CertificateRequest req, string h)
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName(h);
            req.CertificateExtensions.Add(san.Build());
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            foreach (var c in _certs.Values) c.Dispose();
        }

        /// <summary>Stream that replays some already-read bytes before the underlying stream.</summary>
        sealed class PrefixStream : Stream
        {
            readonly byte[] _prefix; int _pos; readonly Stream _inner;
            public PrefixStream(byte[] prefix, Stream inner) { _prefix = prefix; _inner = inner; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_pos < _prefix.Length) { int n = Math.Min(count, _prefix.Length - _pos); Buffer.BlockCopy(_prefix, _pos, buffer, offset, n); _pos += n; return n; }
                return _inner.Read(buffer, offset, count);
            }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
            {
                if (_pos < _prefix.Length) return Task.FromResult(Read(buffer, offset, count));
                return _inner.ReadAsync(buffer, offset, count, ct);
            }
            public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => _inner.WriteAsync(buffer, offset, count, ct);
            public override void Flush() => _inner.Flush();
            public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
        }
    }
}
