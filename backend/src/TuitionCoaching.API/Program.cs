using Serilog;
using TuitionCoaching.API.Services;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Logging
builder.Host.UseSerilog((context, logger) => logger.WriteTo.Console());

// Services
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.MapControllers();

// Simple health check to confirm the API is running
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

app.Run();