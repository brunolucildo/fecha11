using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Reviews.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Reviews;

/// <summary>Host de integração da spec 0021: Development, Hangfire sem servidor, relógio e limite de envio opcionais.</summary>
public sealed class ReviewsTestFactory(TimeProvider? timeProvider = null, string? reviewPermitLimit = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        if (reviewPermitLimit is not null)
        {
            builder.UseSetting("RateLimiting:ReviewMutations:PermitLimit", reviewPermitLimit);
        }

        builder.ConfigureTestServices(services =>
        {
            if (timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(timeProvider);
            }
        });
    }
}

internal static class ReviewsTestSupport
{
    public static async Task<Review> InsertReviewAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid authorId,
        Guid organizerId,
        short rating = 5,
        string? comment = null,
        DateTimeOffset? createdAt = null)
    {
        var at = createdAt ?? DateTimeOffset.UtcNow;
        var review = new Review
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            AuthorId = authorId,
            OrganizerId = organizerId,
            Rating = rating,
            Comment = comment,
            CreatedAt = at,
            UpdatedAt = at,
        };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Review>().Add(review);
        await db.SaveChangesAsync();
        return review;
    }

    public static async Task<List<Review>> ReadReviewsAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Review>().AsNoTracking().Where(r => r.OccurrenceId == occurrenceId).ToListAsync();
    }
}
