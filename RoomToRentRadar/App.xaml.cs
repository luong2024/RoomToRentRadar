using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.ViewModels.Deposits;

namespace RoomToRentRadar
{
    public partial class App : Application
    {
        private readonly IAuthenticationSessionService? _sessionService;
        private readonly IServiceProvider? _services;
        private IDepositPaymentCallbackCoordinator? _depositCallbackCoordinator;
        private Task<bool>? _startupRestoreTask;
        private bool _startupAdminRedirectCompleted;
        private bool _isNavigatingToDepositResult;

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
            AttachDepositCallbackCoordinator();
            _ = TriggerSessionRestoreSafeAsync();
#if WINDOWS
            Window window = new MainWindow(appShell);
#else
            Window window = new Window(appShell);
#endif
            window.Resumed += OnWindowForegrounded;
            window.Activated += OnWindowForegrounded;
            window.Destroying += OnWindowDestroying;
            return window;
        }

        protected override void OnAppLinkRequestReceived(Uri uri)
        {
            base.OnAppLinkRequestReceived(uri);
            AttachDepositCallbackCoordinator();
            _depositCallbackCoordinator?.TryHandleCallbackUri(uri);
        }

        private void AttachDepositCallbackCoordinator()
        {
            if (_depositCallbackCoordinator is not null || _services is null)
            {
                return;
            }

            var coordinator = _services.GetService<IDepositPaymentCallbackCoordinator>();
            if (coordinator is null)
            {
                return;
            }

            _depositCallbackCoordinator = coordinator;
            _depositCallbackCoordinator.ReturnSignalReceived += OnDepositReturnSignalReceived;
        }

        private void OnWindowForegrounded(object? sender, EventArgs e)
        {
            AttachDepositCallbackCoordinator();
            _depositCallbackCoordinator?.NotifyAppResumed();
        }

        private void OnWindowDestroying(object? sender, EventArgs e)
        {
            if (sender is Window window)
            {
                window.Resumed -= OnWindowForegrounded;
                window.Activated -= OnWindowForegrounded;
                window.Destroying -= OnWindowDestroying;
            }
        }

        private void OnDepositReturnSignalReceived(object? sender, DepositReturnSignal signal)
        {
            if (_depositCallbackCoordinator is null ||
                _depositCallbackCoordinator.IsResultScreenActive(signal.TransactionId) ||
                _isNavigatingToDepositResult)
            {
                return;
            }

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                if (_isNavigatingToDepositResult ||
                    _depositCallbackCoordinator is null ||
                    _depositCallbackCoordinator.IsResultScreenActive(signal.TransactionId) ||
                    Shell.Current is null)
                {
                    return;
                }

                if (_sessionService is not { IsAuthenticated: true } ||
                    _sessionService.CurrentUser?.Id != signal.UserId ||
                    _sessionService.SessionEpoch != signal.SessionEpoch)
                {
                    return;
                }

                try
                {
                    _isNavigatingToDepositResult = true;
                    var route = $"{AppRoutes.DepositPaymentResult}?{DepositNavigationKeys.TransactionIdQueryKey}={signal.TransactionId:D}&{DepositNavigationKeys.TriggerReconcileParameter}=true";
                    await Shell.Current.GoToAsync(route);
                }
                catch
                {
                    // Suppress transition races; active screens still reconcile on appearing/manual refresh.
                }
                finally
                {
                    _isNavigatingToDepositResult = false;
                }
            });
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
