using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Azure;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddAzureConnector();
await builder.Build().RunAsync();
