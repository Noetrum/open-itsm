using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Collector;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCollector();
await builder.Build().RunAsync();
