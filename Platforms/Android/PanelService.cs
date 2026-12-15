using System;
using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Hardware.Display;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Views.Accessibility;

namespace HaAodPanel.Droid
{
    // The panel on top of the system AOD.
    // A TYPE_ACCESSIBILITY_OVERLAY window with a SurfaceView stays up all the time, transparent and
    // not touchable. Frames are drawn by hand (lockCanvas): ordinary windows are not redrawn while
    // the display dozes, a SurfaceView is. The AOD shows the newest frame when it refreshes its clock
    // (once a minute on One UI). Screen on → empty canvas. Screen off (AOD) → the panel.
    [Service(Name = "io.github.sashko2000.haaodpanel.PanelService", Label = "@string/service_label",
        Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE", Exported = true)]
    [IntentFilter(new[] { "android.accessibilityservice.AccessibilityService" })]
    [MetaData("android.accessibilityservice", Resource = "@xml/accessibility_config")]
    public class PanelService : AccessibilityService
    {
        public static PanelService Instance { get; private set; }

        const int StateOff = 1, StateOn = 2, StateDoze = 3, StateDozeSuspend = 4;

        IWindowManager wm;
        DisplayManager dm;
        DisplayListener listener;
        Handler handler;
        SurfaceView surface;
        bool surfaceReady;
        readonly PanelRenderer renderer = new PanelRenderer();
        readonly Random rnd = new Random();
        HaClient ha;

        int displayState;
        int screenW = 1080, screenH = 2640;
        float dx, dy;
        int clockBottom = -1;    // last measured bottom edge of the AOD clock (px), -1 = unknown
        bool shotBusy;
        DateTime shotStarted;
        int shotSkips;
        bool clockLost;
        bool windowShotFailed;
        DateTime windowShotBlockedUntil;
        string scanKind = "";
        int minuteGen;
        DateTime lastDraw;
        bool drawQueued;
        DateTime previewUntil;

        public bool HaConnected => ha?.Connected == true;
        public DateTime HaLastData => ha?.LastData ?? default;
        public string HaLastError => ha?.LastError ?? "";
        public int LayoutBlocks => ha?.Layout?.Blocks.Count ?? 0;
        public string LayoutError => ha?.Layout?.ErrorText;

        protected override void OnServiceConnected()
        {
            base.OnServiceConnected();
            Instance = this;
            handler = new Handler(Looper.MainLooper);
            wm = GetSystemService(WindowService).JavaCast<IWindowManager>();
            dm = GetSystemService(DisplayService).JavaCast<DisplayManager>();
            var metrics = Resources.DisplayMetrics;
            screenW = Math.Min(metrics.WidthPixels, metrics.HeightPixels);
            screenH = Math.Max(metrics.WidthPixels, metrics.HeightPixels);
            displayState = MainState();
            listener = new DisplayListener(OnDisplayChanged);
            dm.RegisterDisplayListener(listener, handler);

            AddWindow();

            ha = new HaClient();
            ha.Updated += () => handler.Post(OnData);
            ha.Start();

            Config.Changed += OnConfigChanged;
            ScheduleMinute();
            PanelLog.Write("Service connected, screen " + screenW + "x" + screenH);
        }

        public override void OnAccessibilityEvent(AccessibilityEvent e) { }
        public override void OnInterrupt() { }

        public override bool OnUnbind(Intent intent)
        {
            Config.Changed -= OnConfigChanged;
            minuteGen++;
            ha?.Stop();
            if (listener != null) dm?.UnregisterDisplayListener(listener);
            RemoveWindow();
            Instance = null;
            PanelLog.Write("Service disconnected");
            return base.OnUnbind(intent);
        }

        // ---------- window ----------

        // Top of the panel: right below the AOD clock when it has been found, else the setting
        int WindowTop => Config.FollowClock && clockBottom >= 0
            ? Math.Clamp(clockBottom + ClockMargin, 0, screenH - 200)
            : screenH * Config.PanelTopPct / 100;
        int WindowHeight => Math.Max(200, screenH * Config.PanelBottomPct / 100 - WindowTop);
        int ClockMargin => (int)(60 * screenW / 1080f * Config.Scale / 100f);

        void AddWindow()
        {
            RemoveWindow();
            surface = new SurfaceView(this);
            surface.SetZOrderOnTop(true);
            surface.Holder.SetFormat(Format.Translucent);
            surface.Holder.AddCallback(new HolderCallback(
                () => { surfaceReady = true; Redraw("surface"); },
                () => { surfaceReady = false; }));

            var lp = new WindowManagerLayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                WindowHeight,
                WindowManagerTypes.AccessibilityOverlay,
                WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchable |
                WindowManagerFlags.LayoutInScreen | WindowManagerFlags.ShowWhenLocked,
                Format.Translucent);
            lp.Gravity = GravityFlags.Top | GravityFlags.CenterHorizontal;
            lp.Y = WindowTop;
            wm.AddView(surface, lp);
        }

        // The window is moved, not redrawn with an offset: nothing gets clipped at its bottom edge
        void MoveWindow()
        {
            if (surface == null) return;
            try
            {
                var lp = (WindowManagerLayoutParams)surface.LayoutParameters;
                lp.Y = WindowTop;
                lp.Height = WindowHeight;
                wm.UpdateViewLayout(surface, lp);
            }
            catch (Exception ex) { PanelLog.Write("MoveWindow: " + ex.Message); }
        }

        void RemoveWindow()
        {
            if (surface == null) return;
            try { wm.RemoveView(surface); } catch (Exception ex) { PanelLog.Write("RemoveView: " + ex.Message); }
            surface = null;
            surfaceReady = false;
        }

        // ---------- when to draw ----------

        static int MainState()
        {
            try
            {
                var dm = global::Android.App.Application.Context.GetSystemService(DisplayService).JavaCast<DisplayManager>();
                return (int)dm.GetDisplay(0).State;
            }
            catch { return 0; }
        }

        bool PreviewActive => DateTime.Now < previewUntil;

        bool ShouldShow()
        {
            if (PreviewActive) return true;
            if (!Config.Enabled) return false;
            var s = MainState();
            if (s == StateOn || s == 0) return false;
            return !Config.IsNight(DateTime.Now);
        }

        void OnDisplayChanged(int displayId)
        {
            if (displayId != 0) return;
            var s = MainState();
            if (s == displayState) return;
            var was = displayState;
            displayState = s;
            if (s == StateOn || was == StateOn || was == StateOff) Redraw(s == StateOn ? "screen on" : "screen off");
            // The AOD has just woken up to redraw its clock (once a minute, ~0.5 s): if the clock jumped,
            // move the panel within the same refresh. Only with a screenshot of the AOD window alone.
            else if (s == StateDoze && was == StateDozeSuspend && Config.FollowClock)
                handler.PostDelayed(() => MeasureClockThen(() => Redraw("refresh"), atRefresh: true), 60);
        }

        void OnData()
        {
            if (displayState == StateOn && !PreviewActive) return;
            var since = (DateTime.Now - lastDraw).TotalSeconds;
            if (since >= 5) { Redraw("data"); return; }
            if (drawQueued) return;
            drawQueued = true;
            handler.PostDelayed(() => { drawQueued = false; Redraw("data"); }, (long)((5 - since) * 1000) + 50);
        }

        // Once a minute, 2 s before :00 (the AOD refreshes at :00): burn-in shift and a fresh frame.
        void ScheduleMinute()
        {
            var g = ++minuteGen;
            var now = DateTime.Now;
            var next = now.AddSeconds(60 - now.Second).AddMilliseconds(-now.Millisecond).AddSeconds(-2);
            if (next <= now.AddMilliseconds(500)) next = next.AddMinutes(1);
            handler.PostDelayed(() =>
            {
                if (g != minuteGen) return;
                dx = rnd.Next(-16, 17);
                dy = rnd.Next(-16, 17);
                MeasureClockThen(() => Redraw("minute"));
                ScheduleMinute();
            }, (long)(next - now).TotalMilliseconds);
        }

        // ---------- AOD clock tracking ----------
        // The One UI AOD clock slowly wanders to protect the OLED and is not exposed as a view, so
        // the only way to know where it is: clear our frame, take a screenshot (accessibility API),
        // find the lowest bright band in the upper part of the screen, keep the panel below it.
        // Id of the system AOD window (SystemUI, full screen); -1 if not visible
        int AodWindowId()
        {
            try
            {
                var ws = Windows;
                if (ws == null) return -1;
                foreach (var w in ws)
                {
                    var r = new Rect(); w.GetBoundsInScreen(r);
                    if (r.Height() < screenH * 9 / 10) continue;
                    var root = w.Root;
                    var pkg = root?.PackageName?.ToString();
                    root?.Recycle();
                    if (pkg == "com.android.systemui") return w.Id;
                }
            }
            catch (Exception e) { PanelLog.Write("clock: windows: " + e.Message); }
            return -1;
        }

        void MeasureClockThen(System.Action then, bool atRefresh = false)
        {
            // A screenshot callback that never comes must not stop the tracking for good
            if (shotBusy && (DateTime.Now - shotStarted).TotalSeconds > 20)
            {
                PanelLog.Write("clock: screenshot did not answer, retrying");
                shotBusy = false;
            }
            if (!Config.FollowClock || shotBusy || Build.VERSION.SdkInt < BuildVersionCodes.R || !ShouldShow() || PreviewActive)
            {
                if (Config.FollowClock && displayState != StateOn && ++shotSkips % 10 == 1)
                    PanelLog.Write($"clock: skipped (busy={shotBusy} show={ShouldShow()} display={displayState})");
                then(); return;
            }
            shotSkips = 0;

            // Android 14+: the AOD window alone, without our panel: no need to clear our frame,
            // so this also works at the moment of the AOD refresh.
            if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake && DateTime.Now >= windowShotBlockedUntil)
            {
                var wid = AodWindowId();
                if (wid >= 0)
                {
                    shotBusy = true;
                    shotStarted = DateTime.Now;
                    scanKind = atRefresh ? "refresh" : "minute";
                    try
                    {
                        TakeScreenshotOfWindow(wid, MainExecutor,
                            new ShotCallback(r => { var moved = OnShot(r); shotBusy = false; if (moved || !atRefresh) then(); },
                                             code =>
                                {
                                    if (!windowShotFailed) PanelLog.Write("clock: window screenshot failed " + code);
                                    windowShotFailed = true;
                                    windowShotBlockedUntil = DateTime.Now.AddMinutes(10);   // use the whole screen meanwhile
                                    shotBusy = false;
                                    if (!atRefresh) MeasureClockThen(then);
                                }));
                        return;
                    }
                    catch (Exception e) { PanelLog.Write("clock: window shot: " + e.Message); shotBusy = false; }
                }
            }
            if (atRefresh) return;   // the whole-screen fallback needs a cleared frame: not during the refresh

            shotBusy = true;
            shotStarted = DateTime.Now;
            scanKind = "screen";
            try
            {
                ClearFrame();
                handler.PostDelayed(() =>
                {
                    try
                    {
                        TakeScreenshot(global::Android.Views.Display.DefaultDisplay, MainExecutor,
                            new ShotCallback(r => { OnShot(r); shotBusy = false; then(); },
                                             code => { PanelLog.Write("clock: screenshot failed " + code); shotBusy = false; then(); }));
                    }
                    catch (Exception e) { PanelLog.Write("clock: " + e.Message); shotBusy = false; then(); }
                }, 120);
            }
            catch (Exception e) { PanelLog.Write("clock: " + e.Message); shotBusy = false; then(); }
        }

        void ClearFrame()
        {
            if (surface == null || !surfaceReady) return;
            var c = surface.Holder.LockCanvas();
            if (c == null) return;
            renderer.Clear(c);
            surface.Holder.UnlockCanvasAndPost(c);
        }

        // Returns true when the panel was moved
        bool OnShot(AccessibilityService.ScreenshotResult r)
        {
            try
            {
                using var hb = r.HardwareBuffer;
                using var hw = Bitmap.WrapHardwareBuffer(hb, r.ColorSpace);
                if (hw == null) { PanelLog.Write("clock: no bitmap"); return false; }
                const int W = 135;
                int H = Math.Max(1, hw.Height * W / hw.Width);
                using var small = Bitmap.CreateScaledBitmap(hw, W, H, false);
                using var sw = small.Copy(Bitmap.Config.Argb8888, false);
                var px = new int[W * H];
                sw.GetPixels(px, 0, W, 0, 0, W, H);
                float k = (float)screenH / H;
                int limit = (int)(H * 0.62f);           // the clock never goes below ~60 % of the screen
                int minTop = (int)(190 / k);           // skip the status icons at the very top
                // Row brightness = brightest pixel of the row. The AOD dims in the dark, so the
                // threshold is relative to the brightest row in the search area.
                var rowLum = new int[limit];
                int maxLum = 0;
                for (int y = 0; y < limit; y++)
                {
                    int m = 0;
                    for (int x = 0; x < W; x++)
                    {
                        int p = px[y * W + x];
                        int lum = (((p >> 16) & 255) * 3 + ((p >> 8) & 255) * 6 + (p & 255)) / 10;
                        if (lum > m) m = lum;
                    }
                    rowLum[y] = m;
                    if (y >= minTop && m > maxLum) maxLum = m;
                }
                int thr = Math.Max(25, maxLum / 2);
                int bottom = -1, bandTop = -1, bandBottom = -1;
                var bands = new System.Text.StringBuilder();
                void CloseBand()
                {
                    if (bandBottom - bandTop >= 4 && bandTop >= minTop)
                    {
                        bottom = bandBottom;
                        bands.Append($" {(int)(bandTop * k)}-{(int)((bandBottom + 1) * k)}");
                    }
                    bandTop = -1;
                }
                for (int y = 0; y < limit; y++)
                {
                    if (rowLum[y] >= thr) { if (bandTop < 0) bandTop = y; bandBottom = y; }
                    else if (bandTop >= 0 && y - bandBottom > 3) CloseBand();
                }
                if (bandTop >= 0) CloseBand();
                // Diagnostics to logcat only (aod-shot.bat pulls it), not to the in-app log
                global::Android.Util.Log.Info("HaAodPanel", $"clock scan {scanKind}: max={maxLum} thr={thr} bands:{bands}");
                int newBottom = bottom < 0 ? -1 : (int)((bottom + 1) * k);
                if (newBottom < 0)                         // clock not found: keep the last position
                {
                    if (!clockLost) PanelLog.Write("clock: not found on the screenshot");
                    clockLost = true;
                    return false;
                }
                clockLost = false;
                if (clockBottom >= 0 && Math.Abs(newBottom - clockBottom) < 20) return false;   // One UI jitters the clock by a few px
                clockBottom = newBottom;
                PanelLog.Write($"clock: bottom={newBottom} panel top={WindowTop} height={WindowHeight}");
                MoveWindow();
                return true;
            }
            catch (Exception e) { PanelLog.Write("clock: " + e.GetType().Name + ": " + e.Message); return false; }
        }

        class ShotCallback : Java.Lang.Object, AccessibilityService.ITakeScreenshotCallback
        {
            readonly System.Action<AccessibilityService.ScreenshotResult> ok;
            readonly System.Action<int> fail;
            public ShotCallback(System.Action<AccessibilityService.ScreenshotResult> ok, System.Action<int> fail) { this.ok = ok; this.fail = fail; }
            public void OnSuccess(AccessibilityService.ScreenshotResult screenshot) => ok(screenshot);
            public void OnFailure(int errorCode) => fail(errorCode);
        }

        void OnConfigChanged(string key)
        {
            handler.Post(() =>
            {
                if (key == "ha_url" || key == "ha_token" || key == "dashboard" || key == "view") ha?.Start();
                if (key == "follow_clock") { clockBottom = -1; MoveWindow(); }
                if (key == "panel_top_pct" || key == "panel_bottom_pct") AddWindow();
                else Redraw("settings");
            });
        }

        // Show the panel for 10 s with the screen on (to check the look)
        public void Preview()
        {
            handler.Post(() =>
            {
                previewUntil = DateTime.Now.AddSeconds(10);
                Redraw("preview");
                handler.PostDelayed(() => Redraw("preview end"), 10300);
            });
        }

        string Footer()
        {
            if (ha == null) return null;
            if (string.IsNullOrEmpty(Config.Token)) return Strings.NoToken;
            if (!ha.Connected)
                return ha.LastData == default ? Strings.NoConnection : Strings.NoConnectionSince + " " + ha.LastData.ToString("HH:mm");
            if (ha.LastData != default && (DateTime.Now - ha.LastData).TotalMinutes > 15)
                return Strings.DataFrom + " " + ha.LastData.ToString("HH:mm");
            return null;
        }

        void Redraw(string why)
        {
            if (surface == null || !surfaceReady) return;
            Canvas c = null;
            try
            {
                c = surface.Holder.LockCanvas();
                if (c == null) return;
                if (ShouldShow())
                {
                    var scale = screenW / 1080f * Config.Scale / 100f;
                    renderer.Draw(c, ha?.Layout, ha?.Snapshot(), Config.Brightness / 100f, scale, dx, dy,
                                  c.Height - 40, Footer(), PreviewActive);
                }
                else renderer.Clear(c);
                surface.Holder.UnlockCanvasAndPost(c);
                c = null;
                lastDraw = DateTime.Now;
            }
            catch (Exception ex)
            {
                PanelLog.Write("Draw (" + why + "): " + ex.GetType().Name + ": " + ex.Message);
                if (c != null) { try { surface.Holder.UnlockCanvasAndPost(c); } catch { } }
            }
        }

        class DisplayListener : Java.Lang.Object, DisplayManager.IDisplayListener
        {
            readonly System.Action<int> changed;
            public DisplayListener(Action<int> changed) { this.changed = changed; }
            public void OnDisplayAdded(int displayId) { }
            public void OnDisplayRemoved(int displayId) { }
            public void OnDisplayChanged(int displayId) => changed(displayId);
        }

        class HolderCallback : Java.Lang.Object, ISurfaceHolderCallback
        {
            readonly System.Action created, destroyed;
            public HolderCallback(System.Action created, System.Action destroyed) { this.created = created; this.destroyed = destroyed; }
            public void SurfaceCreated(ISurfaceHolder holder) => created();
            public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height) { }
            public void SurfaceDestroyed(ISurfaceHolder holder) => destroyed();
        }
    }

    // UI strings: Russian when the system language is Russian, English otherwise.
    public static class Strings
    {
        static bool Ru => Java.Util.Locale.Default.Language == "ru";
        public static string NoToken => Ru ? "не задан токен HA" : "HA token not set";
        public static string NoConnection => Ru ? "нет связи с HA" : "no connection to HA";
        public static string NoConnectionSince => Ru ? "нет связи с HA с" : "no connection to HA since";
        public static string DataFrom => Ru ? "данные от" : "data from";

        public static string ServiceOff => Ru ? "Служба выключена: включите «HA AOD Panel» в спец. возможностях" : "Service is off: enable \"HA AOD Panel\" in Accessibility settings";
        public static string ServiceOnNoHa => Ru ? "Служба работает. Нет связи с HA" : "Service running. No connection to HA";
        public static string ServiceOnHa => Ru ? "Служба работает, HA подключён" : "Service running, HA connected";
        public static string Data => Ru ? "данные" : "data";
        public static string Blocks => Ru ? "блоков" : "blocks";
        public static string HaSection => "Home Assistant";
        public static string Address => Ru ? "Адрес (http://192.168.1.10:8123)" : "Address (http://192.168.1.10:8123)";
        public static string TokenHint => Ru ? "Долгосрочный токен (профиль → Безопасность). Пусто = не менять." : "Long-lived access token (profile → Security). Empty = keep.";
        public static string TokenNotSet => Ru ? "не задан" : "not set";
        public static string TokenSet => Ru ? "задан" : "set";
        public static string DashboardHint => Ru ? "Дашборд (url_path) и вид (path, пусто = первый)" : "Dashboard (url_path) and view (path, empty = first)";
        public static string PanelSection => Ru ? "Панель" : "Panel";
        public static string ShowOnAod => Ru ? "Показывать на AOD" : "Show on AOD";
        public static string Brightness => Ru ? "Яркость панели" : "Panel brightness";
        public static string TopHint => Ru ? "Верх и низ панели, % высоты экрана (часы AOD кончаются около 36 %)" : "Panel top and bottom, % of screen height (the AOD clock ends near 36 %)";
        public static string ScaleHint => Ru ? "Масштаб, %" : "Scale, %";
        public static string HideAtNight => Ru ? "Скрывать ночью" : "Hide at night";
        public static string FollowClock => Ru ? "Держаться под часами AOD" : "Stay below the AOD clock";
        public static string From => Ru ? "с" : "from";
        public static string To => Ru ? "до" : "to";
        public static string Hours => Ru ? "ч" : "h";
        public static string Save => Ru ? "Сохранить" : "Save";
        public static string Preview => Ru ? "Предпросмотр на 10 с" : "Preview for 10 s";
        public static string OpenAccessibility => Ru ? "Спец. возможности → «HA AOD Panel»" : "Accessibility → \"HA AOD Panel\"";
        public static string Log => Ru ? "Журнал" : "Log";
    }
}
