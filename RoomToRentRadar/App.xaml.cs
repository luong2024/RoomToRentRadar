using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Chat.Core;

namespace RoomToRentRadar
{
    public partial class App : Microsoft.Maui.Controls.Application
    {
        private readonly ISessionStore? _sessionStore;

        public App(ISessionStore? sessionStore = null, IThemeService? themeService = null)
        {
            InitializeComponent();
            // Applied here because Application.Current is not constructed yet during MauiProgram.CreateMauiApp.
            themeService?.ApplyStartupTheme();
            _sessionStore = sessionStore;
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var window = new Window(new AppShell(_sessionStore));

            // Realtime chat runs only while the app is in the foreground (ADR-009); push covers the rest.
            var chat = IPlatformApplication.Current?.Services.GetService<IChatRealtimeCoordinator>();
            if (chat is not null)
            {
                window.Resumed += (_, _) => chat.SetForeground(true);
                window.Stopped += (_, _) => chat.SetForeground(false);
            }

            return window;
        }
    }
}
