using System.Data.Common;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Kronikol.Extensions.EfCore.Relational;
using Kronikol.Extensions.Sqlite;
using Kronikol.Reports;
using Kronikol.Sql;
using Kronikol.Tests.Reports;
using Kronikol.Tests.Tracking;
using Kronikol.Tracking;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Kronikol.Tests.EfCore.Relational;

/// <summary>
/// The commands EF Core ran that no interceptor saw (#198, plans/TRACKER_VERDICTS_PLAN.md §5.2): a count on the diagnostic page,
/// with the options the context was built with, and a warning only where an interceptor was added to options the context can never
/// read. Each fact has context types of its own, as what was seen is the process's.
/// </summary>
[Collection(LostCallCollection.Name)]
public class UntrackedCommandTests
{
    private const string Untracked = "EF Core Commands Without Kronikol's Interceptor";
    private const string Misplaced = "⚠ EF Core Interceptors on Options Their Context Does Not Read";

    private readonly string _service = $"Identity {Guid.NewGuid():N}";

    private string Interceptor => $"SqlTrackingInterceptor ({_service})";

    private SqlTrackingInterceptorOptions Options => new() { ServiceName = _service, HttpContextAccessor = new Microsoft.AspNetCore.Http.HttpContextAccessor() };

    // ─── options the context does not read ─────────────────────

    public class PitfallBase : DbContext { public PitfallBase(DbContextOptions<PitfallBase> options) : base(options) { } }
    public class Pitfall(DbContextOptions<PitfallBase> options) : PitfallBase(options);

    /// <summary>
    /// The wiki's most common pitfall as it is written there: the framework registers the base's options, and the suite adds
    /// tracking to the derived type's, which nothing ever builds. So there is no interceptor to call quiet, and the page has to
    /// say which options the context took.
    /// </summary>
    [Fact]
    public async Task A_derived_context_that_takes_its_bases_options_is_shown_with_them()
    {
        var scenario = await Serve(services =>
        {
            services.AddDbContext<PitfallBase>(o => o.UseSqlite(Memory));
            services.AddSqlTestTracking(Options);
            services.AddDbContext<Pitfall>((sp, o) => o.UseSqlite(Memory).WithSqlTestTracking(sp));
        }, sp => Run<Pitfall>(sp));

        var line = Assert.Single(DiagnosticPage.LinesAbout("Pitfall ("));
        Assert.Equal((Untracked, false), (line.Heading, line.Warns));
        Assert.Equal($"Pitfall (built with DbContextOptions<PitfallBase>): 1 command(s), in 1 scenario(s): {scenario}", line.Text);
        Assert.Contains("add WithSqlTestTracking where those are built", DiagnosticPage.Under(Untracked), StringComparison.Ordinal);
        Assert.DoesNotContain(Lines(), l => l.Contains("Pitfall", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(nameof(A_derived_context_that_takes_its_bases_options_is_shown_with_them))]    // registered, and nothing ever builds it
    [InlineData(nameof(A_command_made_in_a_scenarios_scope_is_the_scenarios))]                  // made by hand, and never registered
    public async Task The_watch_starts_where_an_interceptor_is_registered_and_where_one_is_made(string fact)
    {
        // Each in a process of its own: in this one, another fact may have started the watch.
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])[typeof(UntrackedCommandTests).Assembly.Location, "-noColor", "-method",
                     $"{typeof(UntrackedCommandTests).FullName}.{fact}"])
            start.ArgumentList.Add(argument);
        using var alone = Process.Start(start)!;
        var errors = alone.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var said = await alone.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken) + await errors;
        await alone.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.True(alone.ExitCode == 0 && said.Contains("Total: 1, Errors: 0, Failed: 0", StringComparison.Ordinal), said);
    }

    public class MisplacedBase : DbContext { public MisplacedBase(DbContextOptions<MisplacedBase> options) : base(options) { } }
    public class MisplacedDb(DbContextOptions<MisplacedBase> options) : MisplacedBase(options);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_interceptor_added_to_options_the_context_does_not_read_is_warned_of(bool registered)
    {
        var scenario = await Serve(services =>
        {
            services.AddDbContext<MisplacedBase>(o => o.UseSqlite(Memory));
            if (registered) services.AddSqlTestTracking(Options);
            services.AddDbContext<MisplacedDb>((sp, o) => _ = registered ? o.UseSqlite(Memory).WithSqlTestTracking(sp) : o.UseSqlite(Memory).WithSqlTestTracking(Options));
        }, sp => { sp.GetRequiredService<DbContextOptions<MisplacedDb>>(); return Run<MisplacedDb>(sp); });

        var warning = Assert.Single(Lines());
        Assert.Matches($@"^Warning: EF Core's MisplacedDb ran \d+ command\(s\) without Kronikol's interceptor, in \d scenario\(s\) \(.*{scenario}.*\): " +
            $@"it is built with DbContextOptions<MisplacedBase>, and {Regex.Escape(Interceptor)} was added to DbContextOptions<MisplacedDb>, which none of its constructors takes\.$", warning);
        Assert.Contains(DiagnosticPage.LinesAbout(Interceptor), l => l is { Heading: Misplaced, Warns: true } && l.Text.StartsWith("MisplacedDb (built with DbContextOptions<MisplacedBase>): ", StringComparison.Ordinal));
        var entry = Assert.Single(TrackerReview.Of(Mine, [], []).Losses(), l => l.Said.Contains("MisplacedDb", StringComparison.Ordinal));
        Assert.Equal((warning, "Call WithSqlTestTracking where the options it is built with are made."), ("Warning: " + entry.Said, entry.Remedy));
        Assert.DoesNotContain(DiagnosticPage.LinesAbout("MisplacedDb"), l => l.Heading == Untracked);
        Assert.DoesNotContain(DiagnosticPage.LinesAbout(Interceptor), l => l.Heading == "Trackers That Saw No Call");    // it is said above what is wrong with it
    }

    public class SharedBase : DbContext { public SharedBase(DbContextOptions<SharedBase> options) : base(options) { } }
    public class SharedDb(DbContextOptions<SharedBase> options) : SharedBase(options);
    public class OtherDb(DbContextOptions<OtherDb> options) : DbContext(options);

    [Fact]
    public async Task It_is_warned_of_whatever_else_the_interceptor_saw()
    {
        // AddSqlTestTracking makes one for every context of the host.
        await Serve(services =>
        {
            services.AddDbContext<SharedBase>(o => o.UseSqlite(Memory));
            services.AddSqlTestTracking(Options);
            services.AddDbContext<SharedDb>((sp, o) => o.UseSqlite(Memory).WithSqlTestTracking(sp));
            services.AddDbContext<OtherDb>((sp, o) => o.UseSqlite(Memory).WithSqlTestTracking(sp));
        }, async sp => { sp.GetRequiredService<DbContextOptions<SharedDb>>(); await Run<OtherDb>(sp); await Run<SharedDb>(sp); });

        Assert.StartsWith("Warning: EF Core's SharedDb ran 1 command(s)", Assert.Single(Lines()), StringComparison.Ordinal);
    }

    public class NotHeldBase : DbContext { public NotHeldBase(DbContextOptions<NotHeldBase> options) : base(options) { } }
    public class NotHeldDb(DbContextOptions<NotHeldBase> options) : NotHeldBase(options);

    [Fact]
    public async Task What_a_test_the_report_does_not_hold_ran_is_a_count_and_no_scenarios()
    {
        await Serve(services => services.AddDbContext<NotHeldBase>(o => o.UseSqlite(Memory)).AddScoped<NotHeldDb>(),
            sp => { _ = new DbContextOptionsBuilder<NotHeldDb>().UseSqlite(Memory).WithSqlTestTracking(Options).Options; return Run<NotHeldDb>(sp); });

        Assert.StartsWith("Warning: EF Core's NotHeldDb ran 1 command(s)", Assert.Single(Lines()), StringComparison.Ordinal);
        var held = DiagnosticPage.Holding("another test's");
        Assert.StartsWith("Info:", Assert.Single(Lines(held)), StringComparison.Ordinal);
        Assert.Equal((Untracked, false, "NotHeldDb (built with DbContextOptions<NotHeldBase>): 1 command(s), none in a scenario"),
            Assert.Single(DiagnosticPage.LinesAbout("NotHeldDb", features: held).Select(l => (l.Heading, l.Warns, l.Text))));
    }

    public class ByHandDb(DbContextOptions<ByHandDb> options) : DbContext(options);

    [Fact]
    public async Task One_added_by_hand_names_no_context_so_both_halves_are_facts()
    {
        var interceptor = new SqlTrackingInterceptor(Options);
        await Serve(services => services.AddDbContext<ByHandDb>(o => o.UseSqlite(Memory)),
            sp => { _ = new DbContextOptionsBuilder<ByHandDb>().UseSqlite(Memory).AddInterceptors(interceptor).Options; return Run<ByHandDb>(sp); });

        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
        Assert.Equal((Untracked, false), Assert.Single(DiagnosticPage.LinesAbout("ByHandDb").Select(l => (l.Heading, l.Warns))));
        Assert.Contains(DiagnosticPage.LinesAbout(Interceptor), l => l.Heading == "Trackers That Saw No Call");
    }

    public class UntypedDb(DbContextOptions<UntypedDb> options) : DbContext(options);

    [Fact]
    public async Task One_added_to_options_of_no_type_names_no_context_either()
    {
        _ = new DbContextOptionsBuilder().UseSqlite(Memory).WithSqlTestTracking(Options).Options;
        await Serve(services => services.AddDbContext<UntypedDb>(o => o.UseSqlite(Memory)), sp => Run<UntypedDb>(sp));

        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
        Assert.Equal((Untracked, false), Assert.Single(DiagnosticPage.LinesAbout("UntypedDb").Select(l => (l.Heading, l.Warns))));
    }

    public class LoginBase : DbContext
    {
        public LoginBase(DbContextOptions<LoginBase> options) : base(options) { }
        protected LoginBase(DbContextOptions options) : base(options) { }
    }
    public class LoginDb : LoginBase
    {
        public LoginDb(DbContextOptions<LoginBase> options) : base(options) { }
        protected LoginDb(DbContextOptions options) : base(options) { }
    }

    /// <summary>EF Core asks for the protected one of a context that others derive from. Nobody builds the context itself by it.</summary>
    [Fact]
    public async Task A_constructor_only_a_derived_context_can_call_takes_no_options_of_this_one()
    {
        _ = new DbContextOptionsBuilder<LoginDb>().UseSqlite(Memory).WithSqlTestTracking(Options).Options;
        await Serve(services => services.AddDbContext<LoginBase>(o => o.UseSqlite(Memory)).AddScoped<LoginDb>(sp => new LoginDb(sp.GetRequiredService<DbContextOptions<LoginBase>>())), sp => Run<LoginDb>(sp));

        Assert.StartsWith("Warning: EF Core's LoginDb ran 1 command(s) without Kronikol's interceptor", Assert.Single(Lines()), StringComparison.Ordinal);
    }

    public class CountedBase : DbContext { public CountedBase(DbContextOptions<CountedBase> options) : base(options) { } }
    public class CountedDb(DbContextOptions<CountedBase> options) : CountedBase(options);

    [Fact]
    public async Task The_warning_counts_the_scenarios_commands_and_not_the_seeding()
    {
        _ = new DbContextOptionsBuilder<CountedDb>().UseSqlite(Memory).WithSqlTestTracking(Options).Options;
        await using (var seeding = new CountedDb(new DbContextOptionsBuilder<CountedBase>().UseSqlite(Memory).Options))
            for (var i = 0; i < 3; i++)
                await seeding.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);
        var scenario = await Serve(services => services.AddDbContext<CountedBase>(o => o.UseSqlite(Memory)).AddScoped<CountedDb>(), sp => Run<CountedDb>(sp));

        Assert.StartsWith($"Warning: EF Core's CountedDb ran 1 command(s) without Kronikol's interceptor, in 1 scenario(s) ({scenario})", Assert.Single(Lines()), StringComparison.Ordinal);
        Assert.StartsWith($"CountedDb (built with DbContextOptions<CountedBase>): 4 command(s), 1 of them in 1 scenario(s): {scenario}.", Assert.Single(DiagnosticPage.LinesAbout("CountedDb")).Text, StringComparison.Ordinal);
    }

    // ─── healthy suites ────────────────────────────────────────

    public class AnyOptionsDb(DbContextOptions options) : DbContext(options);
    public class EitherBase : DbContext
    {
        public EitherBase(DbContextOptions<EitherBase> options) : base(options) { }
        protected EitherBase(DbContextOptions options) : base(options) { }
    }
    public class EitherDb : EitherBase
    {
        public EitherDb(DbContextOptions<EitherDb> options) : base(options) { }
        public EitherDb(DbContextOptions<EitherBase> options) : base(options) { }
    }

    /// <summary>
    /// A constructor that takes the tracked options reads them where the application uses it. Built from others, by a test that looks at the
    /// rows or in a host the suite leaves out, the context is untracked because the suite says so.
    /// </summary>
    [Fact]
    public Task A_context_that_takes_options_of_any_type_is_a_count_where_it_was_built_from_others() =>
        BuiltFromOthers<AnyOptionsDb>(() => new AnyOptionsDb(new DbContextOptionsBuilder().UseSqlite(Memory).Options));

    [Fact]
    public Task A_context_that_takes_its_own_options_or_its_bases_is_a_count_where_it_was_built_from_its_bases() =>
        BuiltFromOthers<EitherDb>(() => new EitherDb(new DbContextOptionsBuilder<EitherBase>().UseSqlite(Memory).Options));

    public class SelfMadeDb() : DbContext(new DbContextOptionsBuilder<SelfMadeDb>().UseSqlite(Memory).Options);

    /// <summary>Its options are of its own type, so to say that it is built with another's would be untrue.</summary>
    [Fact]
    public Task A_context_that_makes_its_options_itself_is_a_count() => BuiltFromOthers<SelfMadeDb>(() => new SelfMadeDb());

    private async Task BuiltFromOthers<TContext>(Func<TContext> build) where TContext : DbContext
    {
        await Serve(_ => { }, async _ =>
        {
            Assert.NotNull(new DbContextOptionsBuilder<TContext>().UseSqlite(Memory).WithSqlTestTracking(Options).Options);
            await using var context = build();
            await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);
        });

        Assert.StartsWith("Info: 1 tracker(s) saw no call", Assert.Single(Lines()), StringComparison.Ordinal);
        Assert.Equal((Untracked, false), Assert.Single(DiagnosticPage.LinesAbout(typeof(TContext).Name).Select(l => (l.Heading, l.Warns))));
    }

    public class TakenBase : DbContext { public TakenBase(DbContextOptions<TakenBase> options) : base(options) { } }
    public class TakingDb(DbContextOptions<TakenBase> options) : TakenBase(options);

    /// <summary>Two hosts, or a primary and its read replica: the context could have been built with the tracked options, and the suite may leave these out.</summary>
    [Fact]
    public async Task One_on_other_options_the_context_could_be_built_with_proves_nothing()
    {
        await Serve(services => services.AddDbContext<TakenBase>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options)), async sp =>
        {
            sp.GetRequiredService<DbContextOptions<TakenBase>>();
            foreach (var context in (DbContext[])[new TakingDb(new DbContextOptionsBuilder<TakenBase>().UseSqlite(Memory).Options), new TakenBase(new DbContextOptionsBuilder<TakenBase>().UseSqlite(Memory).Options)])
                await using (context)
                    await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);
        });

        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
        Assert.Equal([(Untracked, false), (Untracked, false)], DiagnosticPage.LinesAbout("TakenBase").Select(l => (l.Heading, l.Warns)));
    }

    public class ConnectedBase : DbContext { public ConnectedBase(DbContextOptions<ConnectedBase> options) : base(options) { } }
    public class ConnectedDb(DbContextOptions<ConnectedBase> options) : ConnectedBase(options);

    [Fact]
    public async Task A_command_on_a_connection_Kronikol_wraps_is_that_connections()
    {
        await Serve(services => services.AddDbContext<ConnectedBase>(o => o.UseSqlite(new TrackingSqliteConnection(new SqliteConnection(Memory), new SqliteTrackingOptions { ServiceName = _service, HttpContextAccessor = Options.HttpContextAccessor })))
            .AddDbContext<ConnectedDb>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options)), sp => { sp.GetRequiredService<DbContextOptions<ConnectedDb>>(); return Run<ConnectedDb>(sp); });

        Assert.Contains(RequestResponseLogger.RequestAndResponseLogs, l => l.ServiceName == _service);
        Assert.Empty(DiagnosticPage.LinesAbout("ConnectedDb"));
        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
    }

    public class DrivenBase : DbContext { public DrivenBase(DbContextOptions<DrivenBase> options) : base(options) { } }
    public class DrivenDb(DbContextOptions<DrivenBase> options) : DrivenBase(options);

    [Fact]
    public async Task Where_a_driver_is_tracked_too_the_command_may_be_in_its_record_so_it_is_a_count()
    {
        await Serve(services => services.AddDbContext<DrivenBase>(o => o.UseSqlite(Memory)).AddDbContext<DrivenDb>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options)),
            sp => { sp.GetRequiredService<DbContextOptions<DrivenDb>>(); return Run<DrivenDb>(sp); });
        Assert.StartsWith("Warning:", Assert.Single(Lines()), StringComparison.Ordinal);

        var driver = new Driver(new() { ServiceName = _service });
        try
        {
            Assert.StartsWith("Warning:", Lines()[0], StringComparison.Ordinal);    // it saw no call, so it recorded none
            driver.Ran();
            Assert.All(Lines(), l => Assert.StartsWith("Info:", l, StringComparison.Ordinal));
            Assert.Equal((Untracked, false), Assert.Single(DiagnosticPage.LinesAbout("DrivenDb").Select(l => (l.Heading, l.Warns))));
        }
        finally
        {
            TrackingComponentRegistry.Clear();
        }
    }

    public class RefusedDb(DbContextOptions<RefusedDb> options) : DbContext(options);

    /// <summary>Its options do hold Kronikol's: the suite's own interceptor makes the database fail ahead of it, and no command ran.</summary>
    [Fact]
    public async Task A_command_the_suites_own_interceptor_failed_first_is_not_one_without_Kronikols()
    {
        await Serve(services => services.AddDbContext<RefusedDb>(o => o.UseSqlite(Memory).AddInterceptors(new Refusing()).WithSqlTestTracking(Options)),
            sp => Assert.ThrowsAsync<TimeoutException>(() => Run<RefusedDb>(sp)));

        Assert.Empty(DiagnosticPage.LinesAbout("RefusedDb"));
        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
    }

    public class SeededDb(DbContextOptions<SeededDb> options) : DbContext(options);

    [Fact]
    public async Task A_fixture_that_seeds_through_a_context_of_its_own_is_no_fault_where_no_scenario_touches_the_tracked_one()
    {
        _ = new SqlTrackingInterceptor(Options);    // from the first one on, EF Core's own events are watched
        await using (var seeding = new SeededDb(new DbContextOptionsBuilder<SeededDb>().UseSqlite(Memory).Options))
            await seeding.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);

        await Serve(services => services.AddDbContext<SeededDb>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options)),
            sp => { Assert.NotNull(sp.GetRequiredService<SeededDb>().Model); return Task.CompletedTask; });

        Assert.Equal("SeededDb: 1 command(s), none in a scenario", Assert.Single(DiagnosticPage.LinesAbout("SeededDb"), l => !l.Warns).Text);
        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
    }

    public class LeftOutDb(DbContextOptions<LeftOutDb> options) : DbContext(options);
    public class QuietDb(DbContextOptions<QuietDb> options) : DbContext(options);

    [Fact]
    public async Task A_context_left_out_on_purpose_is_a_count_beside_a_tracked_one_no_scenario_used()
    {
        var scenario = await Serve(services =>
        {
            services.AddDbContext<LeftOutDb>(o => o.UseSqlite(Memory));
            services.AddDbContext<QuietDb>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options));
        }, sp => { Assert.NotNull(sp.GetRequiredService<QuietDb>().Model); return Run<LeftOutDb>(sp); });

        var line = Assert.Single(DiagnosticPage.LinesAbout("LeftOutDb"));
        Assert.Equal((Untracked, false, $"LeftOutDb: 1 command(s), in 1 scenario(s): {scenario}"), (line.Heading, line.Warns, line.Text));
        Assert.DoesNotContain(Lines(), l => l.Contains("LeftOutDb", StringComparison.Ordinal) || l.StartsWith("Warning:", StringComparison.Ordinal) && l.Contains(_service, StringComparison.Ordinal));
    }

    public class PlainDb(DbContextOptions<PlainDb> options) : DbContext(options);

    [Fact]
    public async Task What_a_derived_context_reads_is_said_only_where_one_is_listed()
    {
        TrackingComponentRegistry.Clear();
        _ = new SqlTrackingInterceptor(Options);
        await Serve(services => services.AddDbContext<PlainDb>(o => o.UseSqlite(Memory)), sp => Run<PlainDb>(sp));

        Assert.Contains("PlainDb: 1 command(s)", DiagnosticPage.Under(Untracked), StringComparison.Ordinal);
        Assert.DoesNotContain("another type's options", DiagnosticPage.Under(Untracked), StringComparison.Ordinal);
    }

    /// <typeparam name="TCase">Gives each fact context types of its own.</typeparam>
    public class RelatedDb<TCase> : DbContext
    {
        public RelatedDb(DbContextOptions<RelatedDb<TCase>> options) : base(options) { }
        protected RelatedDb(DbContextOptions options) : base(options) { }
    }
    public class DerivedDb<TCase>(DbContextOptions<DerivedDb<TCase>> options) : RelatedDb<TCase>(options);
    public class TheBaseIsTracked;
    public class TheDerivedIsTracked;

    [Fact]
    public Task A_context_left_out_beside_the_tracked_one_it_derives_from_is_a_count_too() => LeftOutBesideARelative<TheBaseIsTracked, DerivedDb<TheBaseIsTracked>>(tracksTheBase: true);

    [Fact]
    public Task A_context_left_out_beside_a_tracked_one_that_derives_from_it_is_a_count_too() => LeftOutBesideARelative<TheDerivedIsTracked, RelatedDb<TheDerivedIsTracked>>(tracksTheBase: false);

    // Each has options of its own, so tracking one says nothing of what the suite wants of the other.
    private async Task LeftOutBesideARelative<TCase, TLeftOut>(bool tracksTheBase) where TLeftOut : DbContext
    {
        await Serve(services =>
        {
            services.AddDbContext<RelatedDb<TCase>>(o => _ = tracksTheBase ? o.UseSqlite(Memory).WithSqlTestTracking(Options) : o.UseSqlite(Memory));
            services.AddDbContext<DerivedDb<TCase>>(o => _ = tracksTheBase ? o.UseSqlite(Memory) : o.UseSqlite(Memory).WithSqlTestTracking(Options));
        }, sp =>
        {
            Assert.NotNull(sp.GetRequiredService<RelatedDb<TCase>>().Model);
            Assert.NotNull(sp.GetRequiredService<DerivedDb<TCase>>().Model);
            return Run<TLeftOut>(sp);
        });

        Assert.StartsWith("Info:", Assert.Single(Lines()), StringComparison.Ordinal);
        Assert.Equal((Untracked, false), Assert.Single(DiagnosticPage.LinesAbout($"<{typeof(TCase).Name}>").Select(l => (l.Heading, l.Warns))));
    }

    public class TwoHostsDb(DbContextOptions<TwoHostsDb> options) : DbContext(options);

    [Fact]
    public async Task A_host_that_leaves_the_context_out_is_no_fault_where_another_tracks_it()
    {
        await Serve(services => services.AddDbContext<TwoHostsDb>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options)), sp => Run<TwoHostsDb>(sp));
        await Serve(services => services.AddDbContext<TwoHostsDb>(o => o.UseSqlite(Memory)), sp => Run<TwoHostsDb>(sp));

        Assert.Equal((Untracked, false), Assert.Single(DiagnosticPage.LinesAbout("TwoHostsDb").Select(l => (l.Heading, l.Warns))));
        Assert.DoesNotContain(Lines(), l => l.Contains(_service, StringComparison.Ordinal));
    }

    // ─── what counts as seen ───────────────────────────────────

    public class TrackedDb(DbContextOptions<TrackedDb> options) : DbContext(options);
    public class TrackedByServicesDb(DbContextOptions<TrackedByServicesDb> options) : DbContext(options);
    public class TrackedInsideDb(DbContextOptions<TrackedInsideDb> options) : DbContext(options);

    [Fact]
    public async Task A_command_an_interceptor_saw_is_not_untracked_however_it_was_added()
    {
        await Serve(services => services.AddDbContext<TrackedDb>(o => o.UseSqlite(Memory).WithSqlTestTracking(Options)), sp => Run<TrackedDb>(sp));

        var efServices = new ServiceCollection().AddEntityFrameworkSqlite().AddSingleton<IInterceptor>(new SqlTrackingInterceptor(Options)).BuildServiceProvider();
        await using (var context = new TrackedByServicesDb(new DbContextOptionsBuilder<TrackedByServicesDb>().UseSqlite(Memory).UseInternalServiceProvider(efServices).Options))
            await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);

        await using (var context = new TrackedInsideDb(new DbContextOptionsBuilder<TrackedInsideDb>().UseSqlite(Memory).AddInterceptors(new Around(new SqlTrackingInterceptor(Options))).Options))
            await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);

        Assert.Empty(DiagnosticPage.LinesAbout("TrackedDb"));
        Assert.Empty(DiagnosticPage.LinesAbout("TrackedByServicesDb"));
        Assert.Empty(DiagnosticPage.LinesAbout("TrackedInsideDb"));
    }

    public class EndingDb(DbContextOptions<EndingDb> options) : DbContext(options);

    [Fact]
    public async Task Every_command_is_counted_once_however_it_ends()
    {
        await using var context = new EndingDb(new DbContextOptionsBuilder<EndingDb>().UseSqlite(Memory).Options);
        _ = new SqlTrackingInterceptor(Options);    // from the first one on, EF Core's own events are watched

        await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);                       // a non-query
        await context.Database.SqlQueryRaw<int>("select 1 as Value").ToListAsync(TestContext.Current.CancellationToken);    // a reader
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlRawAsync("select * from nowhere", TestContext.Current.CancellationToken));
        await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);                       // right after one that failed
        using var cancelled = new CancellationTokenSource();
        var cancelling = new EndingDb(new DbContextOptionsBuilder<EndingDb>().UseSqlite(Memory).AddInterceptors(new Cancelling(cancelled)).Options);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelling.Database.ExecuteSqlRawAsync("select 1", cancelled.Token));

        Assert.Equal("EndingDb: 5 command(s), none in a scenario", Assert.Single(DiagnosticPage.LinesAbout("EndingDb")).Text);
    }

    public class ScopedDb(DbContextOptions<ScopedDb> options) : DbContext(options);

    [Fact]
    public async Task A_command_made_in_a_scenarios_scope_is_the_scenarios()
    {
        await using var context = new ScopedDb(new DbContextOptionsBuilder<ScopedDb>().UseSqlite(Memory).Options);
        _ = new SqlTrackingInterceptor(Options);

        using (TestIdentityScope.Begin("An order is placed", "scoped-1"))
            await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);
        using (TestIdentityScope.Begin(TestIdentityScope.UnknownTestName, TestIdentityScope.UnknownTestId))
            await context.Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);

        Assert.Equal("ScopedDb: 2 command(s), 1 of them in 1 scenario(s): An order is placed", Assert.Single(DiagnosticPage.LinesAbout("ScopedDb")).Text);
    }

    public class PolledDb(DbContextOptions<PolledDb> options) : DbContext(options);

    /// <summary>A second host's poller, started in the middle of a request, still sees that request and is nobody's.</summary>
    [Fact]
    public async Task A_command_in_a_flow_the_suite_detached_is_no_scenarios()
    {
        _ = new SqlTrackingInterceptor(Options);
        await Serve(services => services.AddDbContext<PolledDb>(o => o.UseSqlite(Memory)), async sp => { using (TestIdentityScope.Detach()) await Run<PolledDb>(sp); });

        Assert.Equal("PolledDb: 1 command(s), none in a scenario", Assert.Single(DiagnosticPage.LinesAbout("PolledDb")).Text);
    }

    public class GenericDb<TUser>(DbContextOptions<GenericDb<TUser>> options) : DbContext(options);
    public class Member;

    [Fact]
    public async Task A_generic_context_is_named_as_its_code_writes_it()
    {
        _ = new SqlTrackingInterceptor(Options);
        await Serve(services => services.AddDbContext<GenericDb<Member>>(o => o.UseSqlite(Memory)), sp => Run<GenericDb<Member>>(sp));

        Assert.StartsWith("GenericDb<Member>: 1 command(s)", Assert.Single(DiagnosticPage.LinesAbout("GenericDb")).Text, StringComparison.Ordinal);
    }

    // ─── the lost call ─────────────────────────────────────────

    [Fact]
    [Trait(LostCallContract.Trait, LostCallContract.Value)]
    public Task A_call_left_out_of_the_scenario_being_served_is_said_and_one_it_is_told_to_skip_is_not() =>
        LostCallContract.AssertKept(Interceptor, tracksSetup =>
        {
            new SqlTrackingInterceptor(new SqlTrackingInterceptorOptions { ServiceName = _service, TrackDuringSetup = tracksSetup }).LogCommandExecuting(new StubDbCommand("SELECT * FROM Users"));
            return Task.CompletedTask;
        });

    // ─── the run ───────────────────────────────────────────────

    private const string Memory = "Data Source=:memory:";

    private static Task Run<TContext>(IServiceProvider services) where TContext : DbContext =>
        services.GetRequiredService<TContext>().Database.ExecuteSqlRawAsync("select 1", TestContext.Current.CancellationToken);

    /// <summary>Makes <paramref name="call"/> in a scope of a container of its own, as a host does while it serves a scenario's request, and returns the scenario's name.</summary>
    private static Task<string> Serve(Action<IServiceCollection> register, Func<IServiceProvider, Task> call)
    {
        var services = new ServiceCollection();
        register(services);
        return LostCallContract.Serve(async () =>
        {
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            await call(scope.ServiceProvider);
        });
    }

    private ITrackingComponent[] Mine => TrackingComponentRegistry.GetRegisteredComponents().Where(c => c.ComponentName.Contains(_service, StringComparison.Ordinal)).ToArray();

    /// <summary>The console's lines about this fact's own trackers, but for the first, which every run has.</summary>
    private string[] Lines(Feature[]? features = null) =>
        ReportDiagnostics.Analyse([], features ?? [new Feature { DisplayName = "Invites" }], includeSourceDiscovery: false, internalFlowTracking: false, suppliedSpans: null, Mine)
            .Where(l => l.Contains(_service, StringComparison.Ordinal)).ToArray();

    /// <summary>A suite's own interceptor, which hands each command on to Kronikol's.</summary>
    private sealed class Around(SqlTrackingInterceptor inner) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            inner.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    /// <summary>Makes the database fail before any command reaches it, as a suite does to test that.</summary>
    private sealed class Refusing : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new TimeoutException("The database is down.");
    }

    private sealed record DriverOptions : SqlTrackingOptionsBase;

    /// <summary>A tracker of a driver's own events, as SqlClient's and Npgsql's are.</summary>
    private sealed class Driver(DriverOptions options) : SqlDiagnosticTracker(options)
    {
        public override string ComponentName => $"DriverTracker ({Options.ServiceName})";
        public void Ran() => LogRequest("select 1", "localhost", "identity");
    }

    /// <summary>Cancels the command as it starts, which EF Core reports as cancelled and not as failed.</summary>
    private sealed class Cancelling(CancellationTokenSource source) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            source.Cancel();
            return ValueTask.FromResult(result);
        }
    }
}
