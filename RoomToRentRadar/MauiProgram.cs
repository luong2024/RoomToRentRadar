using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using Syncfusion.Maui.Toolkit.Hosting;

namespace RoomToRentRadar
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
#if WINDOWS
                .UseMauiCommunityToolkit(options => options.SetShouldEnableSnackbarOnWindows(true))
#elif ANDROID || IOS || MACCATALYST
                .UseMauiCommunityToolkit()
#endif
                .UseMauiMaps()
                .ConfigureSyncfusionToolkit()
                .ConfigureMauiHandlers(handlers =>
                {
#if ANDROID
                    handlers.AddHandler<Views.MapSearch.MapSearchMap, Views.MapSearch.MapSearchMapHandler>();
                    handlers.AddHandler<Views.MapSearch.RoomPricePin, Views.MapSearch.RoomPricePinHandler>();
                    handlers.AddHandler<Views.RoomListings.DraggableListingMap, Views.RoomListings.DraggableListingMapHandler>();
                    handlers.AddHandler<Views.RoomListings.DraggableListingPin, Views.RoomListings.DraggableListingPinHandler>();
#endif
#if IOS || MACCATALYST
                    handlers.AddHandler<Views.RoomListings.DraggableListingMap, Views.RoomListings.DraggableListingMapHandler>();
#endif
#if WINDOWS
                    Platforms.Windows.WindowsMauiHandlerConfigurator.Configure();
#endif
                })
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                    fonts.AddFont("SegoeUI-Semibold.ttf", "SegoeSemibold");
                    fonts.AddFont("FluentSystemIcons-Regular.ttf", FluentUI.FontFamily);
                });

#if DEBUG
            builder.Logging.AddDebug();
            builder.Services.AddLogging(configure => configure.AddDebug());
#endif

            builder.Services
                .AddMobileInfrastructure()
                .AddMobileFeatures()
                .AddAdminModerationFeature();

            return builder.Build();
        }
    }
}
