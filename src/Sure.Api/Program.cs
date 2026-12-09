using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Sure.Api.Contracts;
using Sure.Api.Development.Fixtures;
using Sure.Api.Features.Auth;
using Sure.Api.Features.Auth.Development;
using Sure.Api.Features.Fulfillment;
using Sure.Api.Features.Games;
using Sure.Api.Features.Members;
using Sure.Api.Features.Orders;
using Sure.Api.Features.Payments;
using Sure.Api.Features.Products;
using Sure.Api.Features.Resolution;
using Sure.Api.Features.Settlement;
using Sure.Api.Middleware;
using Sure.Api.Persistence;

namespace Sure.Api
{
    public sealed class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.UnmappedMemberHandling =
                    JsonUnmappedMemberHandling.Disallow;
            });

            builder.Services.Configure<ApiBehaviorOptions>(options =>
            {
                options.SuppressMapClientErrors = true;
                options.InvalidModelStateResponseFactory = context =>
                {
                    return new ObjectResult(
                        new ApiFailureResponse(ApiErrorCode.RequestValidationFailed))
                    {
                        StatusCode = StatusCodes.Status400BadRequest
                    };
                };
            });

            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.Cookie.Name = "__Host-Sure";
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    options.Cookie.SameSite = SameSiteMode.Lax;
                    options.EventsType = typeof(CookieSessionValidationEvents);
                });

            builder.Services.AddAuthorization();
            builder.Services.AddScoped<IAuthFlowService, UnavailableAuthFlowService>();
            builder.Services.AddScoped<IMemberSessionService, UnavailableMemberSessionService>();
            builder.Services.AddDevelopmentAuth(builder.Configuration, builder.Environment);
            if (builder.Environment.IsDevelopment())
            {
                builder.Services.AddDevelopmentFixtures(builder.Configuration, builder.Environment);
            }
            builder.Services.AddScoped<CookieSessionValidationEvents>();
            builder.Services.AddScoped<IMemberAccountStatusReader, EfMemberAccountStatusReader>();
            builder.Services.AddScoped<ICurrentMemberService, CurrentMemberService>();
            builder.Services.AddProductDealFeatures(
                builder.Configuration.GetValue<bool>("Sure:RunPhotoCleanup"));
            builder.Services.AddOrderFeature();
            builder.Services.AddScoped<IDigitalDeliveryService, DigitalDeliveryService>();
            builder.Services.AddScoped<DigitalReadyProjection>();
            builder.Services.AddGameCatalog();
            builder.Services.AddSurePayments(builder.Configuration);
            builder.Services.AddFulfillmentFeature(
                builder.Configuration.GetValue<bool>("Sure:RunInspectionWorker"));
            builder.Services.AddIssueResolutionFeature();
            builder.Services.AddSureSettlement();
            builder.Services.AddScoped<DashboardSnapshotReader>();
            builder.Services.AddScoped<IMemberReadService, MemberReadService>();
            builder.Services.AddAntiforgery(options =>
            {
                options.HeaderName = "X-CSRF-Token";
                options.Cookie.Name = "Sure.Antiforgery";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
            });
            builder.Services.AddExceptionHandler<ApiExceptionHandler>();
            builder.Services.AddExceptionHandler(options =>
            {
                options.ExceptionHandler = context =>
                {
                    return Task.CompletedTask;
                };
            });

            builder.Services.AddDbContext<SureDbContext>(options =>
            {
                string connectionString = builder.Configuration.GetConnectionString("Sure")
                    ?? throw new InvalidOperationException("ConnectionStrings:Sure is required.");

                options.UseNpgsql(connectionString,
                    database => database.MigrationsHistoryTable(
                        "__EFMigrationsHistory", "public"));
            });

            var app = builder.Build();

            if (!app.Environment.IsDevelopment())
            {
                ValidateProductionPolicies(app.Configuration);
            }

            app.UseMiddleware<CorrelationIdMiddleware>();
            app.UseExceptionHandler();

            app.UseStatusCodePages(ApiStatusCodeWriter.WriteAsync);

            if (app.Environment.IsDevelopment())
            {
                app.UseStaticFiles(new StaticFileOptions
                {
                    FileProvider = new PhysicalFileProvider(
                        Path.Combine(app.Environment.ContentRootPath, "wwwroot", "dev-policies")),
                    RequestPath = "/dev-policies"
                });
            }

            app.UseRouting();
            app.Use(async (context, next) =>
            {
                if (context.GetEndpoint()?.Metadata.GetMetadata<GameCatalogEndpointAttribute>() != null)
                {
                    context.Response.OnStarting(() =>
                    {
                        context.Response.Headers.CacheControl = "no-store";
                        return Task.CompletedTask;
                    });
                }

                await next(context);
            });
            app.UseAuthentication();
            app.UseRateLimiter();
            app.UseMiddleware<BrowserAntiforgeryMiddleware>();
            app.UseAuthorization();

            app.MapControllers();

            app.Run();
        }

        private static void ValidateProductionPolicies(IConfiguration configuration)
        {
            foreach (string policy in new[] { "Terms", "Privacy", "DealTerms" })
            {
                string? version = configuration[$"Sure:Policies:{policy}:Version"];
                string? url = configuration[$"Sure:Policies:{policy}:Url"];

                if (string.Equals(version, "dev-v1", StringComparison.OrdinalIgnoreCase) ||
                    (Uri.TryCreate(url, UriKind.Absolute, out Uri? address) &&
                     (address.IsLoopback ||
                      address.AbsolutePath.StartsWith(
                          "/dev-policies/", StringComparison.OrdinalIgnoreCase))))
                {
                    throw new InvalidOperationException(
                        "Development policies are not permitted outside Development.");
                }
            }
        }
    }
}
