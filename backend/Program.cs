using backend.Data;
using backend.Application.Errors;
using backend.Application.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Registers PostgreSQL-backed persistence from ASP.NET Core's environment configuration.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Set the ConnectionStrings__DefaultConnection environment variable.");

builder.Services.AddDbContext<FeeLedgerDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<IStudentEnrollmentService, StudentEnrollmentService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<IDailyCollectionService, DailyCollectionService>();
builder.Services.AddScoped<IBranchDueReportService, BranchDueReportService>();
builder.Services.AddExceptionHandler<LedgerExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddControllers();
builder.Services.AddOpenApi();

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

app.Run();

// Expose the top-level entry point so HTTP tests can boot the real API pipeline in-process.
public partial class Program { }
