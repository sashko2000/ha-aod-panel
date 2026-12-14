using System;
using System.Collections.Generic;
using Android.Content;

namespace HaAodPanel.Droid
{
    // App settings in private SharedPreferences. Everything about *what* to show lives in the
    // Home Assistant dashboard; only device-specific things are here.
    public static class Config
    {
        const string FileName = "ha_aod_panel";

        public static event Action<string> Changed;

        static ISharedPreferences P =>
            global::Android.App.Application.Context.GetSharedPreferences(FileName, FileCreationMode.Private);

        public static string HaUrl { get => P.GetString("ha_url", ""); set => PutString("ha_url", (value ?? "").Trim()); }
        public static string Token { get => P.GetString("ha_token", ""); set => PutString("ha_token", (value ?? "").Trim()); }

        // Lovelace url_path of the dashboard and the view path inside it ("" = first view)
        public static string Dashboard { get => P.GetString("dashboard", "dashboard-aod"); set => PutString("dashboard", (value ?? "").Trim()); }
        public static string View { get => P.GetString("view", ""); set => PutString("view", (value ?? "").Trim()); }

        public static bool Enabled { get => P.GetBoolean("enabled", true); set => PutBool("enabled", value); }

        // Panel brightness, % (alpha over the black AOD background)
        public static int Brightness { get => P.GetInt("brightness", 100); set => PutInt("brightness", Math.Clamp(value, 20, 100)); }

        // Top of the panel, % of screen height. The AOD clock on a Flip 4 ends at about 36 %.
        public static int PanelTopPct { get => P.GetInt("panel_top_pct", 37); set => PutInt("panel_top_pct", Math.Clamp(value, 0, 90)); }

        // Bottom limit, % of screen height: the system's charging text sits below it.
        public static int PanelBottomPct { get => P.GetInt("panel_bottom_pct", 82); set => PutInt("panel_bottom_pct", Math.Clamp(value, 10, 100)); }

        // Scale of the panel, % (100 = design size for a 1080 px wide screen)
        public static int Scale { get => P.GetInt("scale", 100); set => PutInt("scale", Math.Clamp(value, 50, 150)); }

        // Night: panel hidden, only the system AOD clock stays
        // Follow the system AOD clock: screenshot once a minute, keep the panel below the clock
        public static bool FollowClock { get => P.GetBoolean("follow_clock", true); set => PutBool("follow_clock", value); }
        public static bool NightEnabled { get => P.GetBoolean("night", false); set => PutBool("night", value); }
        public static int NightFrom { get => P.GetInt("night_from", 23); set => PutInt("night_from", Math.Clamp(value, 0, 23)); }
        public static int NightTo { get => P.GetInt("night_to", 7); set => PutInt("night_to", Math.Clamp(value, 0, 23)); }

        public static bool IsNight(DateTime now)
        {
            if (!NightEnabled || NightFrom == NightTo) return false;
            var h = now.Hour;
            return NightFrom > NightTo ? (h >= NightFrom || h < NightTo) : (h >= NightFrom && h < NightTo);
        }

        static void PutString(string key, string value)
        {
            if (P.GetString(key, null) == value) return;
            var e = P.Edit();
            e.PutString(key, value);
            e.Apply();
            Changed?.Invoke(key);
        }

        static void PutInt(string key, int value)
        {
            if (P.Contains(key) && P.GetInt(key, 0) == value) return;
            var e = P.Edit();
            e.PutInt(key, value);
            e.Apply();
            Changed?.Invoke(key);
        }

        static void PutBool(string key, bool value)
        {
            if (P.Contains(key) && P.GetBoolean(key, false) == value) return;
            var e = P.Edit();
            e.PutBoolean(key, value);
            e.Apply();
            Changed?.Invoke(key);
        }
    }

    // Log: logcat (tag HaAodPanel) and the last lines in memory for the settings page.
    public static class PanelLog
    {
        static readonly LinkedList<string> Lines = new LinkedList<string>();
        static readonly object Gate = new object();

        public static void Write(string msg)
        {
            global::Android.Util.Log.Info("HaAodPanel", msg);
            lock (Gate)
            {
                Lines.AddFirst(DateTime.Now.ToString("HH:mm:ss") + " " + msg);
                while (Lines.Count > 60) Lines.RemoveLast();
            }
        }

        public static string Text()
        {
            lock (Gate) return string.Join("\n", Lines);
        }
    }

    // Settings pushed over adb (see MainActivity).
    public static class Setup
    {
        public static void FromIntent(Intent intent)
        {
            if (intent == null) return;
            if (intent.HasExtra("ha_url"))
            {
                Config.HaUrl = intent.GetStringExtra("ha_url");
                intent.RemoveExtra("ha_url");
                PanelLog.Write("HA url set over adb: " + Config.HaUrl);
            }
            if (intent.HasExtra("ha_token"))
            {
                Config.Token = intent.GetStringExtra("ha_token");
                intent.RemoveExtra("ha_token");
                PanelLog.Write("HA token set over adb (" + Config.Token.Length + " chars)");
            }
            if (intent.HasExtra("dashboard"))
            {
                Config.Dashboard = intent.GetStringExtra("dashboard");
                intent.RemoveExtra("dashboard");
                PanelLog.Write("Dashboard set over adb: " + Config.Dashboard);
            }
            if (intent.GetBooleanExtra("preview", false))
            {
                intent.RemoveExtra("preview");
                PanelService.Instance?.Preview();
            }
        }
    }
}
