using Microsoft.EntityFrameworkCore;

namespace Kronikol.Extensions.EfCore.Relational;

/// <summary>
/// Provides extension methods for configuring Entity Framework Core client options to enable test tracking.
/// </summary>
public static class DbContextOptionsBuilderExtensions
{
    /// <summary>
    /// Adds a new <see cref="SqlTrackingInterceptor"/> to the DbContext pipeline.
    /// </summary>
    public static DbContextOptionsBuilder WithSqlTestTracking(
        this DbContextOptionsBuilder builder,
        SqlTrackingInterceptorOptions options) =>
        Add(builder, new SqlTrackingInterceptor(options));

    /// <summary>
    /// Resolves the <see cref="SqlTrackingInterceptor"/> registered by
    /// <see cref="ServiceCollectionExtensions.AddSqlTestTracking"/> and adds it to the DbContext pipeline.
    /// </summary>
    public static DbContextOptionsBuilder WithSqlTestTracking(
        this DbContextOptionsBuilder builder,
        IServiceProvider serviceProvider) =>
        Add(builder, serviceProvider.GetRequiredService<SqlTrackingInterceptor>());

    private static DbContextOptionsBuilder Add(DbContextOptionsBuilder builder, SqlTrackingInterceptor interceptor)
    {
        builder.AddInterceptors(interceptor);
        interceptor.WasAddedTo(builder.Options.ContextType);
        return builder;
    }

    private static T GetRequiredService<T>(this IServiceProvider provider) where T : class
    {
        return (T)(provider.GetService(typeof(T))
            ?? throw new InvalidOperationException(
                $"No service for type '{typeof(T)}' has been registered. " +
                $"Call services.AddSqlTestTracking(options) first."));
    }
}