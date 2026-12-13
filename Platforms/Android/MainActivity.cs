using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Microsoft.Maui;

namespace HaAodPanel
{
    // Explicit name so that settings can be pushed over adb:
    // adb shell am start -n io.github.sashko2000.haaodpanel/io.github.sashko2000.haaodpanel.MainActivity
    //   --es ha_url http://ha.local:8123 --es ha_token ... [--es dashboard dashboard-aod] [--ez preview true]
    [Activity(Name = "io.github.sashko2000.haaodpanel.MainActivity", Theme = "@style/Maui.MainTheme.NoActionBar",
        MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop,
        ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                               ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        protected override void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            Droid.Setup.FromIntent(Intent);
        }

        protected override void OnNewIntent(Intent intent)
        {
            base.OnNewIntent(intent);
            Droid.Setup.FromIntent(intent);
        }
    }
}
