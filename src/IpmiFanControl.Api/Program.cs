using System.Runtime.Versioning;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Infrastructure;
using IpmiFanControl.Infrastructure.Data;
using IpmiFanControl.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

[assembly: SupportedOSPlatform("windows")]

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddIpmiFanControl(builder.Configuration);

var appOptions = builder.Configuration.GetSection(AppOptions.SectionName).Get<AppOptions>() ?? new AppOptions();
builder.WebHost.UseUrls($"http://{appOptions.BindAddress}:{appOptions.Port}");

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    var inventory = scope.ServiceProvider.GetRequiredService<ServerInventoryService>();
    await inventory.SeedSimulatorAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
