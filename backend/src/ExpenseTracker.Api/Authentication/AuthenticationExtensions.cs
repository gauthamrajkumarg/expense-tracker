using ExpenseTracker.Application.Abstractions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ExpenseTracker.Api.Authentication;

public static class AuthenticationExtensions
{
    public static IServiceCollection AddApiAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var development = environment.IsDevelopment();
        services.AddOptions<AuthenticationSettings>()
            .Bind(configuration.GetSection("Authentication"))
            .Validate(settings => IsAllowedUrl(settings.Issuer, development),
                "Authentication:Issuer must be an absolute HTTPS URL (HTTP is allowed only in Development), without credentials, query, or fragment.")
            .Validate(settings => IsAllowedUrl(settings.MetadataAddress, development),
                "Authentication:MetadataAddress must be an absolute HTTPS URL (HTTP is allowed only in Development), without credentials, query, or fragment.")
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.Audience),
                "Authentication:Audience is required.")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthenticationSettings>>((options, settingsAccessor) =>
            {
                var settings = settingsAccessor.Value;
                options.Authority = settings.Issuer;
                options.MetadataAddress = settings.MetadataAddress;
                options.Audience = settings.Audience;
                options.RequireHttpsMetadata = !development;
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = settings.Issuer,
                    // Discovery may use an internal address. It must never expand the trusted public issuer.
                    IssuerValidator = (issuer, _, _) => string.Equals(issuer, settings.Issuer, StringComparison.Ordinal)
                        ? issuer
                        : throw new SecurityTokenInvalidIssuerException("The token issuer is not trusted."),
                    ValidateAudience = true,
                    ValidAudience = settings.Audience,
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.Zero
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        AuthenticationTelemetry.Start(context.HttpContext);
                        return Task.CompletedTask;
                    },
                    OnAuthenticationFailed = context =>
                    {
                        AuthenticationTelemetry.Complete(context.HttpContext, "invalid_credentials");
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = context =>
                    {
                        if (HttpCurrentUser.GetIdentity(context.Principal) is null)
                        {
                            context.Fail("An authenticated issuer and subject are required.");
                            AuthenticationTelemetry.Complete(context.HttpContext, "invalid_credentials");
                        }
                        else AuthenticationTelemetry.Complete(context.HttpContext, "success");
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy("AuthenticatedUser", policy => policy.RequireAuthenticatedUser());
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpCurrentUser>();
        return services;
    }

    private static bool IsAllowedUrl(string value, bool development) =>
        !string.IsNullOrWhiteSpace(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (development && uri.Scheme == Uri.UriSchemeHttp))
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment);
}

internal sealed class AuthenticationSettings
{
    public string Issuer { get; set; } = string.Empty;
    public string MetadataAddress { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
}
