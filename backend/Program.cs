using backend.Data;
using backend.Application.Errors;
using backend.Application.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Registers PostgreSQL-backed persistence from ASP.NET Core's environment configuration.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Set the ConnectionStrings__DefaultConnection environment variable.");

builder.Services.AddDbContext<FeeLedgerDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<DemoDataSeeder>();
builder.Services.AddScoped<CatalogService>();
if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Redis")))
{
    builder.Services.AddScoped<ICatalogService>(services => services.GetRequiredService<CatalogService>());
}
else
{
    builder.Services.AddSingleton<RedisCatalogCache>();
    builder.Services.AddScoped<ICatalogService, CachedCatalogService>();
}
builder.Services.AddScoped<IStudentEnrollmentService, StudentEnrollmentService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<IDailyCollectionService, DailyCollectionService>();
builder.Services.AddScoped<IBranchDueReportService, BranchDueReportService>();
builder.Services.AddExceptionHandler<LedgerExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddControllers();
builder.Services.AddOpenApi();

var seedDemoData = string.Equals(
    builder.Configuration["DEMO_DATA_SEED"],
    "true",
    StringComparison.OrdinalIgnoreCase);
var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseAuthorization();

app.MapControllers();

// Seed only when the opt-in Compose job explicitly sets this environment flag.
if (seedDemoData)
{
    await using var scope = app.Services.CreateAsyncScope();
    var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();
    var inserted = await seeder.SeedAsync();
    Console.WriteLine(inserted
        ? "Demo data was inserted."
        : "Demo data already exists; no records were changed.");
    return;
}

app.Run();

// Expose the top-level entry point so HTTP tests can boot the real API pipeline in-process.
public partial class Program { }
