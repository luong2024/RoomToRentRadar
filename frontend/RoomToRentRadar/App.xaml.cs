using RoomToRentRadar.Features.Auth;

namespace RoomToRentRadar
{
    public partial class App : Application
    {
        public App()
        {
            InitializeComponent();
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var shell = new AppShell();
            WelcomePage.ShowOnFirstLaunch(shell);
            return new Window(shell);
        }
    }
}