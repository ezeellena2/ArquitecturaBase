namespace ArquitecturaBase.Domain.Settings;

public sealed record ScheduledJobPolicy(ScheduledJobMode Mode, ScheduledJobFrequency Frequency)
{
    public static ScheduledJobPolicy Default { get; } = new(ScheduledJobMode.Automatic, ScheduledJobFrequency.Original);

    public bool IsValid => Enum.IsDefined(Mode) && Enum.IsDefined(Frequency);

    public bool AllowsExecution(bool manual) => Mode switch
    {
        ScheduledJobMode.Automatic => true,
        ScheduledJobMode.Manual => manual,
        _ => false,
    };
}
