using KnowledgeNetwork.Orchestration;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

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
