using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HaAodPanel.Droid
{
    public class EntityState
    {
        public string State;
        public Dictionary<string, JsonElement> Attr = new Dictionary<string, JsonElement>();
    }

    // Home Assistant WebSocket client.
    //  - auth, then lovelace/config for the dashboard → Layout (what to draw)
    //  - subscribe_entities for the entities the layout uses
    //  - subscribe_events lovelace_updated → re-read the dashboard when it is edited in the UI
    //  - render_template for markdown cards (HA renders Jinja and pushes the result)
    //  - ping every 30 s, reconnect 5 → 60 s
    public class HaClient
    {
        readonly Dictionary<string, EntityState> states = new Dictionary<string, EntityState>();
        readonly Dictionary<int, int> templateIds = new Dictionary<int, int>();   // subscription id → markdown index
        readonly object gate = new object();
        CancellationTokenSource cts;
        ClientWebSocket ws;
        int nextId;

        public Layout Layout { get; private set; }
        public event Action Updated;          // called from a background thread
        public bool Connected { get; private set; }
        public DateTime LastData { get; private set; }
        public string LastError { get; private set; } = "";
        DateTime lastMessage;

        public void Start()
        {
            Stop();
            cts = new CancellationTokenSource();
            var ct = cts.Token;
            Task.Run(() => Loop(ct));
        }

        public void Stop()
        {
            try { cts?.Cancel(); } catch { }
            cts = null;
            Connected = false;
        }

        public Dictionary<string, EntityState> Snapshot()
        {
            lock (gate) return new Dictionary<string, EntityState>(states);
        }

        async Task Loop(CancellationToken ct)
        {
            var delay = 5;
            while (!ct.IsCancellationRequested)
            {
                try { await RunOnce(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    PanelLog.Write("HA: " + ex.GetType().Name + ": " + ex.Message);
                }
                if (Connected) delay = 5;
                Connected = false;
                Updated?.Invoke();
                try { await Task.Delay(TimeSpan.FromSeconds(delay), ct); } catch { break; }
                delay = Math.Min(delay * 2, 60);
            }
        }

        static string WsUrl(string url)
        {
            url = url.Trim().TrimEnd('/');
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) url = "wss://" + url.Substring(8);
            else if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) url = "ws://" + url.Substring(7);
            else if (!url.StartsWith("ws", StringComparison.OrdinalIgnoreCase)) url = "ws://" + url;
            return url + "/api/websocket";
        }

        async Task RunOnce(CancellationToken ct)
        {
            var url = Config.HaUrl;
            var token = Config.Token;
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("HA url or token not set");

            using var sock = new ClientWebSocket();
            ws = sock;
            sock.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connectCts.CancelAfter(TimeSpan.FromSeconds(15));
                await sock.ConnectAsync(new Uri(WsUrl(url)), connectCts.Token);
            }

            await Receive(ct); // auth_required
            await Send("{\"type\":\"auth\",\"access_token\":\"" + JsonEncodedText.Encode(token) + "\"}", ct);
            var auth = await Receive(ct);
            using (var d = JsonDocument.Parse(auth))
            {
                var type = d.RootElement.TryGetProperty("type", out var t) ? t.GetString() : "";
                if (type != "auth_ok") throw new InvalidOperationException("HA auth: " + type);
            }

            nextId = 1;
            entitiesSubId = 0;          // subscription ids belong to the previous connection
            lock (gate) { states.Clear(); templateIds.Clear(); unsubscribeIds.Clear(); }
            Connected = true;
            LastError = "";
            PanelLog.Write("HA: connected");
            lastMessage = DateTime.UtcNow;

            await LoadDashboard(ct);
            await Send("{\"id\":" + (nextId++) + ",\"type\":\"subscribe_events\",\"event_type\":\"lovelace_updated\"}", ct);

            var receive = Receive(ct);
            while (true)
            {
                var done = await Task.WhenAny(receive, Task.Delay(30000, ct));
                ct.ThrowIfCancellationRequested();
                if (done == receive)
                {
                    var msg = await receive;
                    lastMessage = DateTime.UtcNow;
                    await Handle(msg, ct);
                    receive = Receive(ct);
                }
                else
                {
                    if ((DateTime.UtcNow - lastMessage).TotalSeconds > 90)
                        throw new TimeoutException("no answer from HA for 90 s");
                    await Send("{\"id\":" + (nextId++) + ",\"type\":\"ping\"}", ct);
                }
            }
        }

        int dashboardRequestId, entitiesSubId;
        readonly HashSet<int> unsubscribeIds = new HashSet<int>();

        // An unsubscribe that HA does not know about is not an error worth showing
        Task Unsubscribe(int subscription, CancellationToken ct)
        {
            var id = nextId++;
            lock (gate) unsubscribeIds.Add(id);
            return Send("{\"id\":" + id + ",\"type\":\"unsubscribe_events\",\"subscription\":" + subscription + "}", ct);
        }

        async Task LoadDashboard(CancellationToken ct)
        {
            dashboardRequestId = nextId++;
            var path = Config.Dashboard;
            var urlPart = string.IsNullOrEmpty(path) || path == "lovelace" || path == "default"
                ? "" : ",\"url_path\":\"" + JsonEncodedText.Encode(path) + "\"";
            await Send("{\"id\":" + dashboardRequestId + ",\"type\":\"lovelace/config\"" + urlPart + "}", ct);
        }

        async Task ApplyDashboard(JsonElement config, CancellationToken ct)
        {
            var layout = Layout.Parse(config, Config.View);
            Layout = layout;
            PanelLog.Write("Dashboard: " + layout.Blocks.Count + " blocks, " + layout.Entities.Count + " entities");

            // (re)subscribe to the entities of this layout
            if (entitiesSubId != 0)
                await Unsubscribe(entitiesSubId, ct);
            entitiesSubId = nextId++;
            var ids = new StringBuilder();
            foreach (var e in layout.Entities)
            {
                if (ids.Length > 0) ids.Append(',');
                ids.Append('"').Append(JsonEncodedText.Encode(e)).Append('"');
            }
            await Send("{\"id\":" + entitiesSubId + ",\"type\":\"subscribe_entities\",\"entity_ids\":[" + ids + "]}", ct);

            // markdown cards: HA renders the template and pushes results
            List<int> old;
            lock (gate) { old = new List<int>(templateIds.Keys); templateIds.Clear(); }
            foreach (var id in old)
                await Unsubscribe(id, ct);
            for (var i = 0; i < layout.Blocks.Count; i++)
            {
                if (layout.Blocks[i] is TextBlock tb && tb.Template != null)
                {
                    var id = nextId++;
                    lock (gate) templateIds[id] = i;
                    await Send("{\"id\":" + id + ",\"type\":\"render_template\",\"template\":\"" +
                               JsonEncodedText.Encode(tb.Template) + "\",\"report_errors\":true}", ct);
                }
            }
            Updated?.Invoke();
        }

        async Task<string> Receive(CancellationToken ct)
        {
            var buf = new byte[16384];
            using var ms = new MemoryStream();
            while (true)
            {
                var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                if (r.MessageType == WebSocketMessageType.Close) throw new IOException("HA closed the connection");
                ms.Write(buf, 0, r.Count);
                if (r.EndOfMessage) return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        Task Send(string text, CancellationToken ct)
            => ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, ct);

        async Task Handle(string msg, CancellationToken ct)
        {
            using var d = JsonDocument.Parse(msg);
            var root = d.RootElement;
            if (!root.TryGetProperty("type", out var t)) return;
            var type = t.GetString();
            var id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt32() : 0;

            if (type == "result")
            {
                bool isUnsub;
                lock (gate) isUnsub = unsubscribeIds.Remove(id);
                if (isUnsub) return;
                if (root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.False)
                {
                    var err = root.TryGetProperty("error", out var e) ? e.ToString() : "error";
                    LastError = err;
                    PanelLog.Write("HA: request " + id + " failed: " + err);
                    if (id == dashboardRequestId) { Layout = Layout.Error(err); Updated?.Invoke(); }
                    return;
                }
                if (id == dashboardRequestId && root.TryGetProperty("result", out var cfg))
                    await ApplyDashboard(cfg.Clone(), ct);
                return;
            }
            if (type != "event" || !root.TryGetProperty("event", out var ev)) return;

            int tplIndex = -1;
            lock (gate) { if (templateIds.TryGetValue(id, out var ix)) tplIndex = ix; }
            if (tplIndex >= 0)
            {
                if (ev.TryGetProperty("result", out var res) && Layout != null && tplIndex < Layout.Blocks.Count &&
                    Layout.Blocks[tplIndex] is TextBlock tb)
                {
                    tb.Rendered = res.ValueKind == JsonValueKind.String ? res.GetString() : res.ToString();
                    LastData = DateTime.Now;
                    Updated?.Invoke();
                }
                else if (ev.TryGetProperty("error", out var terr))
                    PanelLog.Write("Template: " + terr);
                return;
            }

            if (ev.TryGetProperty("event_type", out var et) && et.GetString() == "lovelace_updated")
            {
                var path = ev.TryGetProperty("data", out var data) && data.TryGetProperty("url_path", out var up)
                    ? (up.ValueKind == JsonValueKind.String ? up.GetString() : null) : null;
                var mine = Config.Dashboard;
                if (path == mine || (path == null && (mine == "" || mine == "lovelace" || mine == "default")))
                {
                    PanelLog.Write("Dashboard edited, reloading");
                    await LoadDashboard(ct);
                }
                return;
            }

            // entity state stream
            var changed = false;
            lock (gate)
            {
                if (ev.TryGetProperty("a", out var add) && add.ValueKind == JsonValueKind.Object)
                    foreach (var p in add.EnumerateObject())
                    {
                        var es = new EntityState();
                        if (p.Value.TryGetProperty("s", out var sv)) es.State = Str(sv);
                        if (p.Value.TryGetProperty("a", out var av) && av.ValueKind == JsonValueKind.Object)
                            foreach (var ap in av.EnumerateObject()) es.Attr[ap.Name] = ap.Value.Clone();
                        states[p.Name] = es;
                        changed = true;
                    }
                if (ev.TryGetProperty("c", out var chg) && chg.ValueKind == JsonValueKind.Object)
                    foreach (var p in chg.EnumerateObject())
                    {
                        states.TryGetValue(p.Name, out var old);
                        var es = new EntityState { State = old?.State };
                        if (old != null) foreach (var kv in old.Attr) es.Attr[kv.Key] = kv.Value;
                        if (p.Value.TryGetProperty("+", out var plus))
                        {
                            if (plus.TryGetProperty("s", out var sv)) es.State = Str(sv);
                            if (plus.TryGetProperty("a", out var av) && av.ValueKind == JsonValueKind.Object)
                                foreach (var ap in av.EnumerateObject()) es.Attr[ap.Name] = ap.Value.Clone();
                        }
                        if (p.Value.TryGetProperty("-", out var minus) &&
                            minus.TryGetProperty("a", out var ra) && ra.ValueKind == JsonValueKind.Array)
                            foreach (var k in ra.EnumerateArray()) es.Attr.Remove(k.GetString() ?? "");
                        states[p.Name] = es;
                        changed = true;
                    }
                if (ev.TryGetProperty("r", out var rem) && rem.ValueKind == JsonValueKind.Array)
                    foreach (var k in rem.EnumerateArray()) { states.Remove(k.GetString() ?? ""); changed = true; }
            }
            if (changed)
            {
                LastData = DateTime.Now;
                Updated?.Invoke();
            }
        }

        static string Str(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString();
    }
}
