using System;
using HaAodPanel.Droid;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;

namespace HaAodPanel
{
    // Settings page: HA address and token, dashboard, brightness, position, night mode, status and log.
    public class MainPage : ContentPage
    {
        readonly Label status = new Label { FontSize = 14 };
        readonly Entry url = new Entry { Keyboard = Keyboard.Url, TextColor = Colors.White, PlaceholderColor = Colors.Gray };
        readonly Entry token = new Entry { IsPassword = true, TextColor = Colors.White, PlaceholderColor = Colors.Gray };
        readonly Entry dashboard = new Entry { TextColor = Colors.White, PlaceholderColor = Colors.Gray };
        readonly Entry view = new Entry { TextColor = Colors.White, PlaceholderColor = Colors.Gray, WidthRequest = 140 };
        readonly Switch enabled = new Switch();
        readonly Slider brightness = new Slider(20, 100, 100);
        readonly Label brightnessLabel = new Label { FontSize = 14, TextColor = Colors.White };
        readonly Entry top = new Entry { Keyboard = Keyboard.Numeric, TextColor = Colors.White, WidthRequest = 70 };
        readonly Entry bottom = new Entry { Keyboard = Keyboard.Numeric, TextColor = Colors.White, WidthRequest = 70 };
        readonly Entry scale = new Entry { Keyboard = Keyboard.Numeric, TextColor = Colors.White, WidthRequest = 70 };
        readonly Switch night = new Switch();
        readonly Switch followClock = new Switch();
        readonly Entry nightFrom = new Entry { Keyboard = Keyboard.Numeric, WidthRequest = 70, TextColor = Colors.White };
        readonly Entry nightTo = new Entry { Keyboard = Keyboard.Numeric, WidthRequest = 70, TextColor = Colors.White };
        readonly Label log = new Label { FontSize = 12, TextColor = Colors.Gray };

        public MainPage()
        {
            Title = "HA AOD Panel";
            BackgroundColor = Colors.Black;

            var s = new VerticalStackLayout { Padding = 16, Spacing = 8 };
            s.Add(status);

            s.Add(Head(Strings.HaSection));
            s.Add(Note(Strings.Address));
            s.Add(url);
            s.Add(Note(Strings.TokenHint));
            s.Add(token);
            s.Add(Note(Strings.DashboardHint));
            s.Add(new HorizontalStackLayout { Spacing = 8, Children = { dashboard, view } });

            s.Add(Head(Strings.PanelSection));
            s.Add(Row(Strings.ShowOnAod, enabled));
            s.Add(brightnessLabel);
            s.Add(brightness);
            s.Add(Note(Strings.TopHint));
            s.Add(new HorizontalStackLayout { Spacing = 8, Children = { top, Note("%"), Note("–"), bottom, Note("%") } });
            s.Add(Note(Strings.ScaleHint));
            s.Add(scale);
            s.Add(Row(Strings.FollowClock, followClock));
            s.Add(Row(Strings.HideAtNight, night));
            s.Add(new HorizontalStackLayout
            {
                Spacing = 8,
                Children = { Note(Strings.From), nightFrom, Note(Strings.To), nightTo, Note(Strings.Hours) }
            });

            s.Add(Btn(Strings.Save, Save));
            s.Add(Btn(Strings.Preview, () => { Save(); PanelService.Instance?.Preview(); }));
            s.Add(Btn(Strings.OpenAccessibility, OpenAccessibility));

            s.Add(Head(Strings.Log));
            s.Add(log);

            Content = new ScrollView { Content = s };
            dashboard.WidthRequest = 220;
            brightness.ValueChanged += (sender, e) => brightnessLabel.Text = Strings.Brightness + ": " + (int)e.NewValue + " %";
            Load();

            Dispatcher.StartTimer(TimeSpan.FromSeconds(2), () => { Refresh(); return true; });
            Refresh();
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            Load();
            Refresh();
        }

        void Load()
        {
            url.Text = Config.HaUrl;
            token.Text = "";
            dashboard.Text = Config.Dashboard;
            view.Text = Config.View;
            enabled.IsToggled = Config.Enabled;
            brightness.Value = Config.Brightness;
            brightnessLabel.Text = Strings.Brightness + ": " + Config.Brightness + " %";
            top.Text = Config.PanelTopPct.ToString();
            bottom.Text = Config.PanelBottomPct.ToString();
            scale.Text = Config.Scale.ToString();
            night.IsToggled = Config.NightEnabled;
            followClock.IsToggled = Config.FollowClock;
            nightFrom.Text = Config.NightFrom.ToString();
            nightTo.Text = Config.NightTo.ToString();
        }

        void Save()
        {
            Config.HaUrl = url.Text;
            if (!string.IsNullOrWhiteSpace(token.Text)) Config.Token = token.Text;
            Config.Dashboard = dashboard.Text;
            Config.View = view.Text;
            Config.Enabled = enabled.IsToggled;
            Config.Brightness = (int)Math.Round(brightness.Value);
            if (int.TryParse(top.Text, out var t)) Config.PanelTopPct = t;
            if (int.TryParse(bottom.Text, out var b)) Config.PanelBottomPct = b;
            if (int.TryParse(scale.Text, out var sc)) Config.Scale = sc;
            Config.NightEnabled = night.IsToggled;
            Config.FollowClock = followClock.IsToggled;
            if (int.TryParse(nightFrom.Text, out var f)) Config.NightFrom = f;
            if (int.TryParse(nightTo.Text, out var n)) Config.NightTo = n;
            PanelLog.Write("Settings saved");
            Load();
            Refresh();
        }

        void Refresh()
        {
            var svc = PanelService.Instance;
            string text;
            if (svc == null)
            {
                text = Strings.ServiceOff;
                status.TextColor = Color.FromArgb("#E65F55");
            }
            else if (!svc.HaConnected)
            {
                text = Strings.ServiceOnNoHa + (string.IsNullOrEmpty(svc.HaLastError) ? "" : ": " + svc.HaLastError);
                status.TextColor = Color.FromArgb("#E6AA46");
            }
            else
            {
                text = Strings.ServiceOnHa +
                       (svc.HaLastData == default ? "" : ", " + Strings.Data + " " + svc.HaLastData.ToString("HH:mm:ss")) +
                       (svc.LayoutError != null ? ". " + svc.LayoutError : ", " + svc.LayoutBlocks + " " + Strings.Blocks);
                status.TextColor = svc.LayoutError != null ? Color.FromArgb("#E6AA46") : Color.FromArgb("#6EC88C");
            }
            status.Text = text;
            if (string.IsNullOrEmpty(token.Text))
                token.Placeholder = string.IsNullOrEmpty(Config.Token) ? Strings.TokenNotSet : Strings.TokenSet + " (" + Config.Token.Length + ")";
            log.Text = PanelLog.Text();
        }

        void OpenAccessibility()
        {
            var i = new global::Android.Content.Intent(global::Android.Provider.Settings.ActionAccessibilitySettings);
            i.AddFlags(global::Android.Content.ActivityFlags.NewTask);
            global::Android.App.Application.Context.StartActivity(i);
        }

        static Label Head(string text) => new Label
        {
            Text = text, FontAttributes = FontAttributes.Bold, FontSize = 18, TextColor = Colors.White, Margin = new Thickness(0, 14, 0, 0)
        };

        static Label Note(string text) => new Label { Text = text, FontSize = 13, TextColor = Colors.Gray, VerticalOptions = LayoutOptions.Center };

        static Grid Row(string text, View control)
        {
            var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            g.Add(new Label { Text = text, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center }, 0, 0);
            g.Add(control, 1, 0);
            return g;
        }

        static Button Btn(string text, Action action)
        {
            var b = new Button { Text = text };
            b.Clicked += (sender, e) =>
            {
                try { action(); }
                catch (Exception ex) { PanelLog.Write("Error: " + ex.Message); }
            };
            return b;
        }
    }
}
