using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

public static class DeploymentStartupValidator
{
    public static void ValidateForStartup(
        IHostEnvironment environment,
        SystemIdentityOptions identity,
        LiveExecutionOptions live,
        MStockOptions broker,
        DhanOptions dhan,
        DatabaseOptions database,
        CorsOptions cors,
        InfrastructureOptions infrastructure,
        ProductionSafetyOptions productionSafety,
        ILogger logger)
    {
        LogCheck(logger, identity.RequireAuthentication, "RequireAuthentication", "Authentication required for APIs");
        LogCheck(logger, !identity.AllowAnonymousLocalUser, "AllowAnonymousLocalUser", "Anonymous local-user fallback disabled");

        var liveAllowed = live.ServerAllowed || live.Enabled;
        if (liveAllowed)
        {
            logger.LogWarning(
                "DEPLOYMENT CHECK WARNING: LiveTrading:Enabled=true. An admin can switch on real-money orders from the dashboard.");
        }
        else
        {
            logger.LogInformation("DEPLOYMENT CHECK PASS: LiveTrading:Enabled=false");
        }

        var adminOk = AdminPasswordValidator.IsConfiguredSecurely(identity.AdminPassword);
        if (!adminOk)
        {
            var message =
                "SystemIdentity:AdminPassword is missing or still the default. "
                + "Set a strong password via user secrets or environment before hosting.";
            if (environment.IsProduction())
            {
                throw new InvalidOperationException($"DEPLOYMENT CHECK FAIL: {message}");
            }

            logger.LogWarning("DEPLOYMENT CHECK WARNING: {Message}", message);
        }
        else
        {
            logger.LogInformation("DEPLOYMENT CHECK PASS: Admin password is configured (non-default)");
        }

        if (!identity.RequireAuthentication || identity.AllowAnonymousLocalUser)
        {
            if (environment.IsProduction())
            {
                throw new InvalidOperationException(
                    "DEPLOYMENT CHECK FAIL: Production requires RequireAuthentication=true and AllowAnonymousLocalUser=false.");
            }

            logger.LogWarning(
                "DEPLOYMENT CHECK WARNING: Auth settings are not in hosted friend-testing mode.");
        }
        else
        {
            logger.LogInformation("DEPLOYMENT CHECK PASS: Hosted authentication settings");
        }

        if (environment.IsProduction()
            && (cors.AllowedOrigins is null || cors.AllowedOrigins.Length == 0
                || cors.AllowedOrigins.All(string.IsNullOrWhiteSpace)))
        {
            logger.LogWarning(
                "DEPLOYMENT CHECK WARNING: Cors:AllowedOrigins is empty in Production. "
                + "Set Cors__AllowedOrigins to your frontend URL(s) for stricter browser security.");
        }

        if (environment.IsProduction() && DatabaseConnectionResolver.UsesSqliteProvider(database))
        {
            logger.LogWarning(
                "DEPLOYMENT CHECK WARNING: Database provider is SQLite in Production. "
                + "Plan PostgreSQL (ConnectionStrings__DefaultConnection + Database__Provider=PostgreSQL) for multi-instance scale.");
        }

        if (liveAllowed && dhan.Enabled && dhan.ReplaceMStockBroker)
        {
            var dhanOk = !string.IsNullOrWhiteSpace(dhan.ClientId)
                && !string.IsNullOrWhiteSpace(dhan.AccessToken);
            if (environment.IsProduction() && !dhanOk)
            {
                throw new InvalidOperationException(
                    "DEPLOYMENT CHECK FAIL: LiveTrading with Dhan-only broker requires Dhan__ClientId and Dhan__AccessToken.");
            }

            if (!dhanOk)
            {
                logger.LogWarning(
                    "DEPLOYMENT CHECK WARNING: Dhan-only mode but Dhan credentials are missing — board will stay on demo prices.");
            }
            else
            {
                logger.LogInformation("DEPLOYMENT CHECK PASS: Dhan trading credentials configured");
            }
        }
        else if (liveAllowed && environment.IsProduction())
        {
            if (!AppConfigurationBinder.BrokerCredentialsConfigured(broker))
            {
                throw new InvalidOperationException(
                    "DEPLOYMENT CHECK FAIL: LiveTrading is enabled but broker credentials are missing. "
                    + "Set Broker__ApiKey and Broker__ClientCode (or MStock section) before enabling live trading.");
            }

            logger.LogInformation("DEPLOYMENT CHECK PASS: Broker API key configured for live trading");
        }
        else if (liveAllowed)
        {
            if (!AppConfigurationBinder.BrokerCredentialsConfigured(broker))
            {
                logger.LogWarning(
                    "DEPLOYMENT CHECK WARNING: LiveTrading:Enabled=true but broker credentials are not in configuration. "
                    + "Use Broker panel OTP login or set Broker__ApiKey / Broker__ClientCode.");
            }
        }

        PersistentStorageValidator.ValidateForProduction(
            environment,
            infrastructure,
            database,
            productionSafety,
            logger);
    }

    public static void LogReadinessSummary(DeploymentReadinessReport report, ILogger logger)
    {
        logger.LogInformation("Deployment readiness overall: {Overall}", report.Overall);
        foreach (var check in report.Checks)
        {
            logger.LogInformation(
                "Deployment readiness [{Status}] {Label}: {Detail}",
                check.Status,
                check.Label,
                check.Detail);
        }
    }

    private static void LogCheck(ILogger logger, bool ok, string name, string description)
    {
        if (ok)
        {
            logger.LogInformation("DEPLOYMENT CHECK PASS: {Name} — {Description}", name, description);
        }
        else
        {
            logger.LogWarning("DEPLOYMENT CHECK FAIL: {Name} — {Description}", name, description);
        }
    }
}
