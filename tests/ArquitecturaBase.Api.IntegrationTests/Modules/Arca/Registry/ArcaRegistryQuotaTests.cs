using System.Collections;
using System.Reflection;
using ArquitecturaBase.Infrastructure.Modules.Arca.Registry;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Registry;

/// <summary>El cupo del padrón de un tercero, solo y con un reloj controlado: no necesita Docker.</summary>
public sealed class ArcaRegistryQuotaTests
{
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 11, 11, 18, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_person_looks_up_up_to_the_quota_of_new_cuits_and_repeating_one_does_not_count()
    {
        var quota = Quota(2);
        var person = Guid.NewGuid();

        Assert.True(quota.Admit(person, "20000000028"));
        Assert.True(quota.Admit(person, "20000000036"));
        Assert.True(quota.Admit(person, "20000000028"));
        Assert.False(quota.Admit(person, "20000000044"));
    }

    [Fact]
    public void A_cuit_stops_counting_a_minute_after_it_was_last_looked_up()
    {
        var quota = Quota(1);
        var person = Guid.NewGuid();
        Assert.True(quota.Admit(person, "20000000028"));

        clock.Advance(TimeSpan.FromSeconds(40));
        Assert.True(quota.Admit(person, "20000000028"));
        clock.Advance(TimeSpan.FromSeconds(40));
        Assert.False(quota.Admit(person, "20000000036"));

        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(quota.Admit(person, "20000000036"));
    }

    [Fact]
    public void Interactive_quotas_are_independent_and_skip_calls_without_an_operator()
    {
        var quota = Quota(1);
        var person = Guid.NewGuid();
        Assert.True(quota.Admit(person, "20000000028"));

        Assert.False(quota.Admit(person, "20000000036"));
        Assert.True(quota.Admit(Guid.NewGuid(), "20000000036"));
        Assert.True(quota.Admit(null, "20000000036"));
        Assert.True(quota.Admit(null, "20000000044"));
    }

    [Fact]
    public void Activity_prunes_operators_that_have_no_remaining_lookups_in_the_window()
    {
        var quota = Quota(1);
        for (var index = 0; index < 1_000; index++)
            Assert.True(quota.Admit(Guid.NewGuid(), "20000000028"));

        var recent = typeof(ArcaRegistryQuota).GetField("recent", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(recent);
        var operators = Assert.IsAssignableFrom<ICollection>(recent.GetValue(quota));
        Assert.Equal(1_000, operators.Count);

        var current = Guid.NewGuid();
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(quota.Admit(current, "20000000036"));
        Assert.Single(operators);
        Assert.False(quota.Admit(current, "20000000044"));
    }

    private ArcaRegistryQuota Quota(int lookupsPerMinute) =>
        new(Options.Create(new ArcaRegistryOptions { LookupsPerMinute = lookupsPerMinute }), clock);
}
