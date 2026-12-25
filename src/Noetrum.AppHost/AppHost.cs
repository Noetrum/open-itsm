using Noetrum.AppHost;

var builder = DistributedApplication.CreateBuilder(args);
builder.AddNoetrumDevelopmentEnvironment();
await builder.Build().RunAsync();
