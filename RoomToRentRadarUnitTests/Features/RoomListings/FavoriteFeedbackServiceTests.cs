using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavoriteFeedbackServiceTests
{
    [Test]
    public async Task ExecuteUndoSafelyAsync_WhenActionFails_ReportsException()
    {
        var errorHandler = new Mock<IErrorHandler>();
        var error = new InvalidOperationException("Undo failed");
        var service = new FavoriteFeedbackService(errorHandler.Object);

        await service.ExecuteUndoSafelyAsync(() => Task.FromException(error));

        errorHandler.Verify(handler => handler.HandleError(error), Times.Once);
    }

    [Test]
    public void ExecuteUndoSafelyAsync_WhenErrorHandlerFails_DoesNotLeakCallbackException()
    {
        var errorHandler = new Mock<IErrorHandler>();
        errorHandler.Setup(handler => handler.HandleError(It.IsAny<Exception>()))
            .Throws(new InvalidOperationException("Error UI unavailable"));
        var service = new FavoriteFeedbackService(errorHandler.Object);

        Assert.DoesNotThrowAsync(() => service.ExecuteUndoSafelyAsync(
            () => Task.FromException(new HttpRequestException("Undo failed"))));
    }
}
