using System.Net;

namespace Tasky.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class HealthEndpointTests(TaskyApiFactory factory)
{
    [Fact]
    public async Task Live_endpoint_responds_ok_without_database()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live", CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
