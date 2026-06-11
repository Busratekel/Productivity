using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Hubs;
using ProductivityAPI.Services;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Revert the port back to 7001
builder.WebHost.UseUrls("http://127.0.0.1:7001");

// Add services to the container.
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Entity Framework
builder.Services.AddDbContext<ProductivityDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// SignalR
builder.Services.AddSignalR();

// PLC Services
builder.Services.AddScoped<IPLCService, PLCService>();
builder.Services.AddScoped<PLCService>(); // Concrete type for background service
builder.Services.AddHostedService<PLCMonitoringService>(); // YENİ: PLC polling background service
builder.Services.AddScoped<ShiftRevisionService>();

// CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

app.UseCors(builder =>
    builder.AllowAnyOrigin()
           .AllowAnyMethod()
           .AllowAnyHeader());

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    // HTTPS yönlendirmesini dev ortamda kapalı tut
}
else
{
    app.UseHttpsRedirection();
}

app.UseCors("AllowAll");

app.UseAuthorization();

app.MapControllers();

// PLC Controller aktif
app.MapHub<ProductivityHub>("/productivityHub");

using (var scope = app.Services.CreateScope())
{
    var revisionService = scope.ServiceProvider.GetRequiredService<ShiftRevisionService>();
    await revisionService.EnsureInitialRevisionsAsync();
}

app.Run();
