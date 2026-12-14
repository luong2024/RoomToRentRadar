using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar
{
    public partial class App : Application
    {
        private readonly IAuthenticationSessionService? _sessionService;
        private readonly IServiceProvider? _services;
        private Task<bool>? _startupRestoreTask;
        private bool _startupAdminRedirectCompleted;

        public App(IAuthenticationSessionService sessionService, IServiceProvider services)
        {
            InitializeComponent();
            _sessionService = sessionService;
            _services = services;
        }

        public App(IAuthenticationSessionService sessionService)
        {
            InitializeComponent();
            _sessionService = sessionService;
        }

        public App()
        {
            InitializeComponent();
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var appShell = _services != null
                ? _services.GetRequiredService<AppShell>()
                : new AppShell();
            _ = TriggerSessionRestoreSafeAsync();
#if WINDOWS
            return new MainWindow(appShell);
#else
            return new Window(appShell);
#endif
        }

        protected override async void OnStart()
        {
            base.OnStart();
            await TriggerSessionRestoreSafeAsync();
        }

        private async Task TriggerSessionRestoreSafeAsync()
        {
            if (_sessionService == null)
            {
                return;
            }

            try
            {
                _startupRestoreTask ??= _sessionService.TryRestoreSessionAsync();
                var restored = await _startupRestoreTask;
                if (restored)
                {
                    await RedirectRestoredAdminIfNeededAsync();
                }
            }
            catch
            {
                // Fail-safe suppression on startup restore
            }
        }

        private async Task RedirectRestoredAdminIfNeededAsync()
        {
            if (_startupAdminRedirectCompleted || _sessionService is null)
            {
                return;
            }

            if (!AppShell.ShouldRedirectRestoredAdminOnStartup(_sessionService.CurrentUser))
            {
                _startupAdminRedirectCompleted = true;
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (_startupAdminRedirectCompleted || Shell.Current is null)
                {
                    return;
                }

                _startupAdminRedirectCompleted = true;
                if (Shell.Current is AppShell appShell)
                {
                    await appShell.RedirectRestoredAdminFromDefaultRouteAsync(_sessionService.CurrentUser);
                }
            });
        }
    }
}
