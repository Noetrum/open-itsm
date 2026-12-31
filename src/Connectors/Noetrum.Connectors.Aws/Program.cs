using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Aws;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddAwsConnector();
await builder.Build().RunAsync();
