namespace ArquitecturaBase.ArchitectureTests;

public sealed class RedisDeploymentScriptTests
{
    private static readonly string[] DisabledCommands = ["FLUSHALL", "FLUSHDB", "CONFIG", "DEBUG", "REPLICAOF", "SLAVEOF", "MODULE"];

    [Fact]
    public void Redis_updates_the_template_when_its_arguments_drift_at_the_same_image()
    {
        var redis = RedisSection();
        Assert.Contains("properties.template.containers[0].args[1]", redis, StringComparison.Ordinal);
        Assert.DoesNotContain("== \"$redis_image\" ]]", redis, StringComparison.Ordinal);
        Assert.DoesNotContain("!= \"$redis_image\" ]]", redis, StringComparison.Ordinal);
    }

    [Fact]
    public void Redis_waits_until_Azure_provisions_its_patched_template()
    {
        var redis = RedisSection();
        var patch = redis.IndexOf("az rest --method PATCH", StringComparison.Ordinal);
        Assert.True(patch >= 0);
        Assert.Contains("wait_for_app \"$REDIS_APP\"", redis[patch..], StringComparison.Ordinal);

        var source = Read("docs/deploy/provision-azure.sh");
        Assert.Contains("properties.provisioningState", source, StringComparison.Ordinal);
        Assert.Contains("[[ \"$state\" == Succeeded ]] && return 0", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Internal_Redis_has_the_memory_policy_and_command_restrictions()
    {
        var redis = RedisSection();
        Assert.Contains("\"external\": false, \"transport\": \"tcp\"", redis, StringComparison.Ordinal);
        Assert.Contains("$(random_hex 32)", redis, StringComparison.Ordinal);
        Assert.All(DisabledCommands, command => Assert.Contains($"--rename-command {command} ''", redis, StringComparison.Ordinal));
        Assert.Contains("--maxmemory 256mb --maxmemory-policy allkeys-lru", redis, StringComparison.Ordinal);
        Assert.Contains("allkeys-lru", Read("docs/guides/despliegue.md"), StringComparison.Ordinal);
    }

    private static string RedisSection()
    {
        var source = Read("docs/deploy/provision-azure.sh");
        var start = source.IndexOf("log \"Redis interno", StringComparison.Ordinal);
        var end = source.IndexOf("log \"Container App $APP", start, StringComparison.Ordinal);
        return source[start..end];
    }

    private static string Read(string path) => File.ReadAllText(Path.Combine(SolutionRoot.FullPath, path));
}
