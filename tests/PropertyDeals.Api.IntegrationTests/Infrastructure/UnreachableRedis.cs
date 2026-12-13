using StackExchange.Redis;

namespace PropertyDeals.Api.IntegrationTests.Infrastructure;

public static class UnreachableRedis
{
    public static ConnectionMultiplexer Connect() => ConnectionMultiplexer.Connect(new ConfigurationOptions
    {
        EndPoints = { "127.0.0.1:1" },
        AbortOnConnectFail = false,
        ConnectTimeout = 500,
        SyncTimeout = 500,
        AsyncTimeout = 500,
        BacklogPolicy = BacklogPolicy.FailFast
    });
}
