using Noetrum.Host;

var builder = WebApplication.CreateBuilder(args);
builder.AddNoetrum();

var app = builder.Build();
app.UseNoetrum();

await app.RunAsync();
