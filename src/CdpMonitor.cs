using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using static GptDegradeCheck.Lang;

namespace GptDegradeCheck
{
    /// <summary>
    /// Connects to the Chrome DevTools Protocol endpoint exposed by the ChatGPT Electron app
    /// (--remote-debugging-port) and watches every page for /sentinel/chat-requirements responses.
    /// </summary>
    public sealed class CdpMonitor : IDisposable
    {
        public event Action<string> Log;
        public event Action<PowResult> Result;
        public event Action<int> SessionCountChanged;

        readonly int _port;
        // UseProxy=false: never send 127.0.0.1 traffic through Clash / system proxy
        readonly HttpClient _http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
        readonly ConcurrentDictionary<string, CdpSession> _sessions = new ConcurrentDictionary<string, CdpSession>();
        readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public CdpMonitor(int port) { _port = port; }

        public int SessionCount => _sessions.Count;

        public async Task<bool> IsEndpointAliveAsync()
        {
            try
            {
                var s = await _http.GetStringAsync($"http://127.0.0.1:{_port}/json/version").ConfigureAwait(false);
                return s.Contains("webSocketDebuggerUrl") || s.Contains("Browser");
            }
            catch { return false; }
        }

        public void Start() => Task.Run(() => DiscoveryLoop(_cts.Token));

        async Task DiscoveryLoop(CancellationToken ct)
        {
            bool reportedDown = false;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    string json = await _http.GetStringAsync($"http://127.0.0.1:{_port}/json/list").ConfigureAwait(false);
                    reportedDown = false;
                    var targets = Json.Parse(json) as object[] ?? new object[0];
                    foreach (var t in targets.OfType<IDictionary<string, object>>())
                    {
                        string id = Json.Str(t, "id");
                        string type = Json.Str(t, "type");
                        string ws = Json.Str(t, "webSocketDebuggerUrl");
                        string url = Json.Str(t, "url");
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(ws) || type == "browser") continue;
                        if (_sessions.ContainsKey(id)) continue;
                        var s = new CdpSession(id, type, url, ws, this);
                        if (_sessions.TryAdd(id, s))
                        {
                            _ = s.RunAsync(ct).ContinueWith(_ =>
                            {
                                _sessions.TryRemove(id, out var _r);
                                SessionCountChanged?.Invoke(_sessions.Count);
                            });
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!reportedDown)
                    {
                        RaiseLog(T($"Cannot reach debug port {_port}: {ex.GetBaseException().Message} (waiting for ChatGPT to start…)", $"无法连接调试端口 {_port}：{ex.GetBaseException().Message}（等待 ChatGPT 启动…）"));
                        reportedDown = true;
                    }
                }
                try { await Task.Delay(2000, ct).ConfigureAwait(false); } catch { }
            }
        }

        internal void RaiseLog(string s) => Log?.Invoke(s);
        internal void RaiseResult(PowResult r) => Result?.Invoke(r);
        internal void RaiseSessionCount() => SessionCountChanged?.Invoke(_sessions.Count);

        /// <summary>Experimental: ask a chatgpt.com page to call chat-requirements itself.</summary>
        public async Task<int> ActiveProbeAsync()
        {
            // only a same-origin page may call the API; helper iframes (e.g. cdn.platform.openai.com) are blocked by CORS
            var pages = _sessions.Values.Where(s => IsChatOrigin(s.Url)).ToList();
            if (pages.Count == 0) pages = _sessions.Values.Where(s => s.Type == "page").ToList();
            if (pages.Count == 0) { RaiseLog(T("No page session available, cannot run an active check.", "没有可用的页面会话，无法主动检测。")); return 0; }
            var page = pages[0];
            RaiseLog(T($"Requesting chat-requirements from page {Short(page.Url)}…", $"在页面 {Short(page.Url)} 中主动请求 chat-requirements…"));
            const string js = @"(async () => {
  const base = location.origin.startsWith('http') ? '' : 'https://chatgpt.com';
  let token = null;
  // right after startup the session may not be ready yet, and the anonymous endpoint rejects us with 400
  for (let i = 0; i < 3 && !token; i++) {
    if (i) await new Promise(r => setTimeout(r, 1500));
    try { const s = await fetch(base + '/api/auth/session', {credentials:'include'}).then(r => r.json()); token = s && s.accessToken; } catch (e) {}
  }
  const h = {'Content-Type':'application/json'};
  if (token) h['Authorization'] = 'Bearer ' + token;
  const root = base + (token ? '/backend-api' : '/backend-anon') + '/sentinel/chat-requirements';
  const post = u => fetch(u, {method:'POST', headers:h, credentials:'include', body: JSON.stringify({p: null})});
  // current API: .../prepare returns proofofwork; older servers only know the un-suffixed endpoint
  let url = root + '/prepare';
  let r;
  try {
    r = await post(url);
    if (r.status === 404 || r.status === 405) { url = root; r = await post(url); }
  } catch (e) { return JSON.stringify({status: 0, url: url, loggedIn: !!token, body: '' + e}); }
  return JSON.stringify({status: r.status, url: url, loggedIn: !!token, body: await r.text()});
})()";
            try
            {
                var res = await page.SendAsync("Runtime.evaluate", new Dictionary<string, object>
                {
                    ["expression"] = js, ["awaitPromise"] = true, ["returnByValue"] = true,
                }).ConfigureAwait(false);
                var val = Json.Path(res, "result", "value") as string;
                if (val == null)
                {
                    RaiseLog(T("Active check failed: ", "主动检测失败：") + Short(Json.Serialize(Json.Path(res, "exceptionDetails") ?? res), 300));
                    return 0;
                }
                var obj = Json.Parse(val) as IDictionary<string, object>;
                var status = Json.Str(obj, "status");
                bool loggedIn = Json.Path(obj, "loggedIn") is bool b && b;
                string outcome = status == "0" ? T("request failed", "请求失败") : "HTTP " + status;
                RaiseLog(T("Active check returned ", "主动检测返回 ") + outcome + (loggedIn ? T(" (signed in)", "（已登录）") : T(" (signed out)", "（未登录）")));
                var body = Json.Str(obj, "body");
                PowResult pr = null;
                try { pr = Risk.Extract(Json.Parse(body), Json.Str(obj, "url")); } catch { }
                if (pr == null) RaiseLog(T("No proofofwork in the response: ", "返回内容中没有 proofofwork：") + Short(body, 300) + T("\r\n→ Make sure ChatGPT is signed in and try again in a few seconds, or just send a message in ChatGPT and it will be captured automatically.", "\r\n→ 请确认 ChatGPT 已登录，稍等几秒再试；或者直接在 ChatGPT 里发一条消息，程序会自动抓取。"));
                // A successful response is also captured by the Network listener, so no RaiseResult here.
                return pr != null ? 1 : 0;
            }
            catch (Exception ex)
            {
                RaiseLog(T("Active check error: ", "主动检测异常：") + ex.GetBaseException().Message);
                return 0;
            }
        }

        static bool IsChatOrigin(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
            && (u.Host.Equals("chatgpt.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("chat.openai.com", StringComparison.OrdinalIgnoreCase));

        internal static string Short(string s, int n = 80) =>
            s == null ? "" : (s.Length <= n ? s : s.Substring(0, n) + "…");

        public void Dispose()
        {
            _cts.Cancel();
            foreach (var s in _sessions.Values) s.Dispose();
            _http.Dispose();
        }
    }

    sealed class CdpSession : IDisposable
    {
        public readonly string Id, Type, WsUrl;
        public string Url;
        readonly CdpMonitor _owner;
        readonly ClientWebSocket _ws = new ClientWebSocket();
        readonly ConcurrentDictionary<int, TaskCompletionSource<IDictionary<string, object>>> _pending =
            new ConcurrentDictionary<int, TaskCompletionSource<IDictionary<string, object>>>();
        readonly ConcurrentDictionary<string, string> _tracked = new ConcurrentDictionary<string, string>();
        readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        int _nextId;

        public CdpSession(string id, string type, string url, string wsUrl, CdpMonitor owner)
        { Id = id; Type = type; Url = url ?? ""; WsUrl = wsUrl; _owner = owner; }

        public async Task RunAsync(CancellationToken ct)
        {
            try
            {
                _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                _ws.Options.Proxy = null; // bypass Clash / system proxy for the local DevTools socket
                await _ws.ConnectAsync(new Uri(WsUrl), ct).ConfigureAwait(false);
                var recv = ReceiveLoop(ct);
                _owner.RaiseLog(T($"Attached [{Type}] {CdpMonitor.Short(Url)}", $"已附加 [{Type}] {CdpMonitor.Short(Url)}"));
                _owner.RaiseSessionCount();
                await EnableOn(null).ConfigureAwait(false);
                await recv.ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _owner.RaiseLog(T($"Session [{Type}] {CdpMonitor.Short(Url)} disconnected: {ex.GetBaseException().Message}", $"会话 [{Type}] {CdpMonitor.Short(Url)} 断开：{ex.GetBaseException().Message}"));
            }
            catch { }
        }

        // Enable network capture on a (child) session and auto-attach to its iframes / workers,
        // so requests made from out-of-process iframes or web workers are captured too.
        async Task EnableOn(string sessionId)
        {
            await SendAsync("Network.enable", new Dictionary<string, object>
            {
                ["maxTotalBufferSize"] = 20_000_000, ["maxResourceBufferSize"] = 5_000_000,
            }, sessionId).ConfigureAwait(false);
            try
            {
                await SendAsync("Target.setAutoAttach", new Dictionary<string, object>
                {
                    ["autoAttach"] = true, ["waitForDebuggerOnStart"] = false, ["flatten"] = true,
                }, sessionId).ConfigureAwait(false);
            }
            catch { /* some targets (workers) don't support it */ }
        }

        public async Task<IDictionary<string, object>> SendAsync(string method, Dictionary<string, object> prms, string sessionId = null)
        {
            int id = Interlocked.Increment(ref _nextId);
            var tcs = new TaskCompletionSource<IDictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            var m = new Dictionary<string, object> { ["id"] = id, ["method"] = method, ["params"] = prms ?? new Dictionary<string, object>() };
            if (sessionId != null) m["sessionId"] = sessionId;
            var msg = Json.Serialize(m);
            var bytes = Encoding.UTF8.GetBytes(msg);
            await _sendLock.WaitAsync().ConfigureAwait(false);
            try { await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None).ConfigureAwait(false); }
            finally { _sendLock.Release(); }
            var done = await Task.WhenAny(tcs.Task, Task.Delay(30000)).ConfigureAwait(false);
            _pending.TryRemove(id, out _);
            if (done != tcs.Task) throw new TimeoutException(method + T(" timed out", " 超时"));
            return await tcs.Task.ConfigureAwait(false);
        }

        async Task ReceiveLoop(CancellationToken ct)
        {
            var buf = new byte[1 << 16];
            var ms = new System.IO.MemoryStream();
            while (_ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var r = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buf, 0, r.Count);
                if (!r.EndOfMessage) continue;
                string text = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                ms.SetLength(0);
                IDictionary<string, object> msg;
                try { msg = Json.Parse(text) as IDictionary<string, object>; } catch { continue; }
                if (msg == null) continue;

                if (msg.TryGetValue("id", out var idObj) && idObj is int id)
                {
                    if (_pending.TryRemove(id, out var tcs))
                    {
                        if (msg.TryGetValue("error", out var err)) tcs.TrySetException(new Exception(Json.Serialize(err)));
                        else tcs.TrySetResult(msg.TryGetValue("result", out var res) ? res as IDictionary<string, object> ?? new Dictionary<string, object>() : new Dictionary<string, object>());
                    }
                    continue;
                }
                string sid = Json.Str(msg, "sessionId");
                _ = Task.Run(() => HandleEvent(Json.Str(msg, "method"), msg.TryGetValue("params", out var p) ? p as IDictionary<string, object> : null, sid));
            }
        }

        static bool IsTarget(string url) =>
            url != null && url.IndexOf("chat-requirements", StringComparison.OrdinalIgnoreCase) >= 0;

        async Task HandleEvent(string method, IDictionary<string, object> p, string sid)
        {
            if (p == null) return;
            string K(string rid) => (sid ?? "") + "|" + rid;
            try
            {
                switch (method)
                {
                    case "Target.attachedToTarget":
                    {
                        string child = Json.Str(p, "sessionId");
                        var info = Json.Path(p, "targetInfo") as IDictionary<string, object>;
                        _owner.RaiseLog(T($"  └ Attached child target [{Json.Str(info, "type")}] {CdpMonitor.Short(Json.Str(info, "url"))}", $"  └ 附加子目标 [{Json.Str(info, "type")}] {CdpMonitor.Short(Json.Str(info, "url"))}"));
                        if (child != null) await EnableOn(child).ConfigureAwait(false);
                        break;
                    }
                    case "Network.requestWillBeSent":
                    {
                        string url = Json.Path(p, "request", "url") as string;
                        string verb = Json.Path(p, "request", "method") as string;
                        if (IsTarget(url) && verb != "OPTIONS")
                        {
                            _tracked[K(Json.Str(p, "requestId"))] = url;
                            _owner.RaiseLog(T("Captured request ", "捕获请求 ") + verb + " " + url);
                        }
                        if (Json.Str(p, "type") == "Document" && url != null) Url = url;
                        break;
                    }
                    case "Network.responseReceived":
                    {
                        string url = Json.Path(p, "response", "url") as string;
                        string rid = K(Json.Str(p, "requestId"));
                        if (IsTarget(url) && !_tracked.ContainsKey(rid)) _tracked[rid] = url;
                        if (_tracked.ContainsKey(rid))
                            _owner.RaiseLog(T("Response HTTP ", "响应 HTTP ") + Json.Str((IDictionary<string, object>)Json.Path(p, "response"), "status"));
                        break;
                    }
                    case "Network.loadingFinished":
                    {
                        string rawId = Json.Str(p, "requestId");
                        if (!_tracked.TryRemove(K(rawId), out var url)) break;
                        var body = await SendAsync("Network.getResponseBody", new Dictionary<string, object> { ["requestId"] = rawId }, sid).ConfigureAwait(false);
                        string text = Json.Str(body, "body");
                        if (Json.Path(body, "base64Encoded") is bool b64 && b64)
                            text = Encoding.UTF8.GetString(Convert.FromBase64String(text));
                        object parsed;
                        try { parsed = Json.Parse(text); }
                        catch { _owner.RaiseLog(T("Response is not JSON: ", "响应不是 JSON：") + CdpMonitor.Short(text, 200)); break; }
                        var pr = Risk.Extract(parsed, url);
                        if (pr == null) { _owner.RaiseLog(T("No proofofwork field in the response: ", "响应中未找到 proofofwork 字段：") + CdpMonitor.Short(text, 300)); break; }
                        pr.Source = T("Debug port", "调试端口");
                        _owner.RaiseResult(pr);
                        break;
                    }
                    case "Network.loadingFailed":
                    {
                        if (_tracked.TryRemove(K(Json.Str(p, "requestId")), out var url))
                            _owner.RaiseLog(T("Request failed ", "请求失败 ") + url + T(": ", "：") + Json.Str(p, "errorText"));
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _owner.RaiseLog(T("Error while handling event: ", "处理事件出错：") + ex.GetBaseException().Message);
            }
        }

        public void Dispose() { try { _ws.Abort(); _ws.Dispose(); } catch { } }
    }

    static class Json
    {
        static JavaScriptSerializer Ser() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        public static object Parse(string s) => Ser().DeserializeObject(s);
        public static string Serialize(object o) => Ser().Serialize(o);
        public static string Str(IDictionary<string, object> d, string k) =>
            d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
        public static object Path(object o, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (!(o is IDictionary<string, object> d) || !d.TryGetValue(k, out o)) return null;
            }
            return o;
        }
    }
}
