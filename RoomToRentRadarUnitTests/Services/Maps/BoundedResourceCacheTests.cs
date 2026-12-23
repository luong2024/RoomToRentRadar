using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

public class BoundedResourceCacheTests
{
    private readonly List<string> _created = [];

    [SetUp]
    public void SetUp() => _created.Clear();

    private Resource Create(string key)
    {
        _created.Add(key);
        return new Resource();
    }

    [Test]
    public void Use_SameKeyTwice_CreatesOneValue()
    {
        var cache = new BoundedResourceCache<string, Resource>(2);
        Resource? first = null;
        Resource? second = null;

        cache.Use("a", Create, value => first = value);
        cache.Use("a", Create, value => second = value);

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.SameAs(first));
            Assert.That(_created, Is.EqualTo(new[] { "a" }));
        });
    }

    [Test]
    public void Use_BeyondCapacity_DisposesTheLeastRecentlyUsedValue()
    {
        var cache = new BoundedResourceCache<string, Resource>(2);
        var values = new Dictionary<string, Resource>();
        foreach (var key in new[] { "a", "b", "a", "c" })
        {
            cache.Use(key, Create, value => values[key] = value);
        }

        Assert.Multiple(() =>
        {
            Assert.That(values["b"].Disposed, Is.True);
            Assert.That(values["a"].Disposed, Is.False);
            Assert.That(values["c"].Disposed, Is.False);
            Assert.That(cache.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void Use_AfterEviction_CreatesTheValueAgain()
    {
        var cache = new BoundedResourceCache<string, Resource>(1);

        cache.Use("a", Create, _ => { });
        cache.Use("b", Create, _ => { });
        cache.Use("a", Create, value => Assert.That(value.Disposed, Is.False));

        Assert.That(_created, Is.EqualTo(new[] { "a", "b", "a" }));
    }

    // Two maps draw on their own threads with one renderer: an eviction must wait for the drawing to end.
    [Test]
    public async Task Use_WhileAnotherThreadEvicts_KeepsTheValueUntilItWasUsed()
    {
        var cache = new BoundedResourceCache<string, Resource>(1);
        Resource? held = null;
        Task? other = null;

        cache.Use("a", Create, value =>
        {
            held = value;
            other = Task.Run(() => cache.Use("b", Create, _ => { }));
            Assert.That(other.Wait(TimeSpan.FromMilliseconds(200)), Is.False);
            Assert.That(value.Disposed, Is.False);
        });
        await other!;

        Assert.That(held!.Disposed, Is.True);
    }

    [Test]
    public void Constructor_CapacityBelowOne_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new BoundedResourceCache<string, Resource>(0));

    private sealed class Resource : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
