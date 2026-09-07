using System.Text.Json.Serialization;
using KnowledgeNetwork.Orchestration;
using KnowledgeNetwork.Orchestration.Settings;

var builder = WebApplication.CreateBuilder(args);

// The user's own settings, layered over the ones that ship with the tool. Added last so it wins:
// appsettings.json holds defaults that are right for whoever built this and wrong for everybody
// else, and the settings page is how anybody else fixes that without editing a file in the repo.
// Optional, because a fresh install has none, and watched, so saving one takes effect immediately.
builder.Configuration.AddJsonFile(
    SettingsFile.Resolve(builder.Configuration[SettingsFile.PathKey]),
    optional: true,
    reloadOnChange: true);

builder.Services.AddControllers().AddJsonOptions(options =>
    // A run's steps and their states go over the wire as words rather than numbers. The browser
    // renders them directly, and "Succeeded" survives a change to the enum's order where 2 does not.
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Agent orchestration: reads the GitHub project board, and later runs agents against its cards.
builder.Services.AddOrchestration(builder.Configuration);

// The Vite dev server runs on its own origin, so the board page can only call this API in
// development if that origin is allowed explicitly.
var devOrigins = builder.Configuration.GetSection("Frontend:DevOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy(
    "frontend",
    policy => policy.WithOrigins(devOrigins).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("frontend");
app.UseHttpsRedirection();
app.MapControllers();

app.Run();
