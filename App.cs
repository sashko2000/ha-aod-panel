using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace HaAodPanel
{
    public class App : Application
    {
        protected override Window CreateWindow(IActivationState activationState)
            => new Window(new NavigationPage(new MainPage())) { Title = "HA AOD Panel" };
    }
}
