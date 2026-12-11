using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Auth;

/// <summary>US15 — BR-I18N-02 sign-in language synchronisation bridge.</summary>
[TestFixture]
public class LanguageSessionBridgeTests
{
    private ILanguageService _language = null!;
    private IAppSession _appSession = null!;

    [SetUp]
    public void SetUp()
    {
        _language = Substitute.For<ILanguageService>();
        _appSession = Substitute.For<IAppSession>();
    }

    // B01: RoleChanged with Student role invokes SynchronizeAsync once
    [Test]
    public async Task RoleChanged_WhenStudentRoleActive_CallsSynchronizeOnce()
    {
        var syncStarted = new TaskCompletionSource();
        _language.SynchronizeAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            syncStarted.TrySetResult();
            return Task.CompletedTask;
        });

        var bridge = new LanguageSessionBridge(_language, _appSession);
        _appSession.CurrentRole.Returns("Student");

        _appSession.RoleChanged += Raise.Event();
        await syncStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await _language.Received(1).SynchronizeAsync(Arg.Any<CancellationToken>());
        GC.KeepAlive(bridge);
    }

    // B02: RoleChanged with null role (sign-out) does not call SynchronizeAsync
    [Test]
    public async Task RoleChanged_WhenSignedOut_DoesNotCallSynchronize()
    {
        var bridge = new LanguageSessionBridge(_language, _appSession);
        _appSession.CurrentRole.Returns((string?)null);

        _appSession.RoleChanged += Raise.Event();
        await Task.Delay(50);

        await _language.DidNotReceive().SynchronizeAsync(Arg.Any<CancellationToken>());
        GC.KeepAlive(bridge);
    }

    // B03: SynchronizeAsync throwing an exception is swallowed and never becomes unobserved
    [Test]
    public async Task RoleChanged_WhenSynchronizeThrows_SwallowsWithoutUnobservedException()
    {
        var syncFailure = new InvalidOperationException("unexpected sync failure");
        var unobserved = new List<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs args)
        {
            // Host-build failure tests in other fixtures leak unrelated faulted tasks that the GC
            // can finalize at any moment; only this scenario's own exception is our subject.
            if (args.Exception.Flatten().InnerExceptions.Contains(syncFailure))
            {
                unobserved.Add(args.Exception);
            }

            args.SetObserved();
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            var invoked = new TaskCompletionSource();
            _language.SynchronizeAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                invoked.TrySetResult();
                return Task.FromException(syncFailure);
            });

            var bridge = new LanguageSessionBridge(_language, _appSession);
            _appSession.CurrentRole.Returns("Student");

            Assert.DoesNotThrow(() => _appSession.RoleChanged += Raise.Event());
            await invoked.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await Task.Delay(50);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(unobserved, Is.Empty);
            GC.KeepAlive(bridge);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    // B04: Constructor does not eagerly call SynchronizeAsync
    [Test]
    public async Task Constructor_DoesNotCallSynchronizeAsync()
    {
        _appSession.CurrentRole.Returns("Student");

        var bridge = new LanguageSessionBridge(_language, _appSession);
        await Task.Delay(50);

        await _language.DidNotReceive().SynchronizeAsync(Arg.Any<CancellationToken>());
        GC.KeepAlive(bridge);
    }
}
