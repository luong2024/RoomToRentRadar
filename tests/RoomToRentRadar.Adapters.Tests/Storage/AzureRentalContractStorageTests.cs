using System.Net;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;

namespace RoomToRentRadar.Adapters.Tests.Storage;

[TestFixture]
public sealed class AzureRentalContractStorageTests
{
    [TestCase("Production", "UseDevelopmentStorage=true")]
    [TestCase("Development", "BlobEndpoint=http://nonlocal.example;SharedAccessSignature=sv=2023-11-03&sig=test")]
    public void GetContainer_RejectsHttpOutsideLocalDevelopment(string environment, string connectionString)
    {
        var storage = CreateStorage(connectionString, "rental-contracts", environment);
        var exception = Assert.Throws<RentalConfirmationException>(() => storage.GetContainer());
        Assert.That(exception!.Code, Is.EqualTo("storage_unavailable"));
    }

    [TestCase("Testing", "UseDevelopmentStorage=true", "http")]
    [TestCase("Production", "BlobEndpoint=https://example.test;SharedAccessSignature=sv=2023-11-03&sig=test", "https")]
    public void GetContainer_AcceptsLocalTestHttpOrHttps(string environment, string connectionString, string scheme)
    {
        var client = CreateStorage(connectionString, "rental-contracts", environment).GetContainer();
        Assert.That(client.Uri.Scheme, Is.EqualTo(scheme));
    }

    [Test]
    public async Task Azurite_ContractIsPrivateAndCannotBeOverwritten()
    {
        if (Environment.GetEnvironmentVariable("RTR_TEST_RENTAL_AZURITE") != "1")
            Assert.Ignore("Requires Azurite Blob on the default local loopback port.");

        const string connectionString = "UseDevelopmentStorage=true";
        const string blobKey = "test-contract";
        var containerName = $"rtr-rental-test-{Guid.NewGuid():N}";
        var storage = CreateStorage(connectionString, containerName, "Testing");
        var container = new BlobContainerClient(connectionString, containerName);
        var contents = KycDocumentStorageService.CreateMinimalImage("image/png");

        try
        {
            await storage.StoreAsync(blobKey, "image/png", contents, CancellationToken.None);
            var access = await container.GetAccessPolicyAsync();
            Assert.That(access.Value.BlobPublicAccess, Is.EqualTo(PublicAccessType.None));

            using var anonymous = new HttpClient(new HttpClientHandler { UseProxy = false });
            using var denied = await anonymous.GetAsync(container.GetBlobClient(blobKey).Uri);
            Assert.That(denied.StatusCode, Is.AnyOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized));

            var conflict = Assert.ThrowsAsync<RentalConfirmationException>(() =>
                storage.StoreAsync(blobKey, "image/png", [1, 2, 3], CancellationToken.None));
            Assert.That(conflict!.Code, Is.EqualTo("storage_unavailable"));
            await using var opened = await storage.OpenAsync(blobKey, CancellationToken.None);
            using var copy = new MemoryStream();
            await opened.CopyToAsync(copy);
            Assert.That(copy.ToArray(), Is.EqualTo(contents));

            await storage.DeleteAsync(blobKey, CancellationToken.None);
            Assert.That((await container.GetBlobClient(blobKey).ExistsAsync()).Value, Is.False);
        }
        finally
        {
            await container.DeleteIfExistsAsync();
        }
    }

    private static AzureRentalContractStorage CreateStorage(string connectionString, string containerName, string environment)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RentalContractStorage:ConnectionString"] = connectionString,
            ["RentalContractStorage:ContainerName"] = containerName
        }).Build();
        return new AzureRentalContractStorage(configuration, new TestHostEnvironment(environment));
    }
}
