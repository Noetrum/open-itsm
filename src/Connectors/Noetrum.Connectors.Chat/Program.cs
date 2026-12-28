using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Noetrum.Connectors.Chat;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddChatConnector();
await builder.Build().RunAsync();
