using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Hubs;
using ProductivityAPI.Models;
using ProductivityAPI.Services;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.WebHost.UseUrls("http://127.0.0.1:7001");
}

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
else if (builder.Configuration.GetValue<bool>("UseHttpsRedirection"))
{
    app.UseHttpsRedirection();
}

app.UseCors("AllowAll");

var wwwrootPath = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var serveSpa = Directory.Exists(wwwrootPath) &&
               File.Exists(Path.Combine(wwwrootPath, "index.html"));

if (serveSpa)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseAuthorization();

app.MapControllers();
app.MapHub<ProductivityHub>("/productivityHub");

if (serveSpa)
{
    app.MapFallbackToFile("index.html");
}

using (var scope = app.Services.CreateScope())
{
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<ProductivityDbContext>();
        var revisionService = scope.ServiceProvider.GetRequiredService<ShiftRevisionService>();
        await revisionService.EnsureInitialRevisionsAsync();

        if (!await db.Shifts.AnyAsync(s => s.IsDefault))
        {
            var firstActive = await db.Shifts
                .Where(s => s.IsActive)
                .OrderBy(s => s.StartTime)
                .ThenBy(s => s.Id)
                .FirstOrDefaultAsync();
            if (firstActive != null)
            {
                firstActive.IsDefault = true;
                await db.SaveChangesAsync();
            }
        }

        var bootstrapUser = builder.Configuration["AdminBootstrap:Username"];
        var bootstrapPassword = builder.Configuration["AdminBootstrap:Password"];
        if (!await db.AdminUsers.AnyAsync()
            && !string.IsNullOrWhiteSpace(bootstrapUser)
            && !string.IsNullOrWhiteSpace(bootstrapPassword))
        {
            db.AdminUsers.Add(new AdminUser
            {
                Username = bootstrapUser.Trim(),
                Password = bootstrapPassword,
                IsActive = true,
                CreatedAt = DateTime.Now
            });
            await db.SaveChangesAsync();
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[Startup] Veritabani baslangic islemleri basarisiz: {ex.Message}");
    }
}

app.Run();
