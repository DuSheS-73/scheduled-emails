using Emails.Write.Api.Domain.Repositories;
using Emails.Write.Api.ExceptionHandling;
using Emails.Write.Api.Infrastructure.Persistence;
using Emails.Write.Api.Infrastructure.Persistence.Repositories;
using Emails.Write.Api.UseCases.ScheduleEmail;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("per-user", httpContext =>
    {
        var key = httpContext.User.Identity?.Name
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetTokenBucketLimiter(key, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 20,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 5,
            ReplenishmentPeriod = TimeSpan.FromSeconds(10),
            TokensPerPeriod = 10,
            AutoReplenishment = true
        });
    });
});

var cs = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings: Postgres is missing");

builder.Services.AddDbContext<EmailWriteDbContext>(opt => opt.UseNpgsql(cs, npgsql => npgsql.EnableRetryOnFailure(3)));

builder.Services.AddScoped<IEmailMessageRepository, EmailMessageRepository>();
builder.Services.AddScoped<ScheduleEmailHandler>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddOpenApi();


var app = builder.Build();

app.UseRateLimiter();

app.UseExceptionHandler();
app.MapOpenApi();

app.MapScheduleEmailEndpoint();
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

app.Run();
