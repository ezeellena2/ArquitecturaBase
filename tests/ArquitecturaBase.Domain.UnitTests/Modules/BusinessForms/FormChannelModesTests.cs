using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Domain.UnitTests.Modules.BusinessForms;

// CC-D1 (AB-338): a version seals how a channel completes it, the channel's form, the conversation or both.
public sealed class FormChannelModesTests
{
    [Fact]
    public void A_version_sealed_before_the_modes_reads_as_the_form_of_the_channel_only()
    {
        var version = NewVersion();

        Assert.Null(version.SealedChannelModes);
        Assert.Equal(FormChannelModes.ChannelForm, version.ChannelModes);
    }

    [Fact]
    public void A_version_completed_only_in_the_app_has_no_channel_mode()
    {
        var version = NewVersion();

        version.MarkAppOnly();

        Assert.Equal(FormChannelModes.None, version.ChannelModes);
    }

    [Theory]
    [InlineData(FormChannelModes.ChannelForm)]
    [InlineData(FormChannelModes.Conversation)]
    [InlineData(FormChannelModes.ChannelForm | FormChannelModes.Conversation)]
    public void A_version_keeps_the_modes_it_seals_once(FormChannelModes modes)
    {
        var version = NewVersion();

        version.SealChannelModes(modes);

        Assert.Equal(modes, version.SealedChannelModes);
        Assert.Equal(modes, version.ChannelModes);
        Assert.False(version.AppOnly);
        Assert.Throws<InvalidOperationException>(() => version.SealChannelModes(FormChannelModes.ChannelForm));
    }

    [Theory]
    [InlineData(FormChannelModes.None)]
    [InlineData((FormChannelModes)4)]
    public void A_version_seals_at_least_one_known_mode(FormChannelModes modes) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => NewVersion().SealChannelModes(modes));

    [Fact]
    public void A_version_completed_only_in_the_app_seals_no_channel_mode()
    {
        var version = NewVersion();
        version.MarkAppOnly();

        Assert.Throws<InvalidOperationException>(() => version.SealChannelModes(FormChannelModes.Conversation));
    }

    [Fact]
    public void A_version_with_channel_modes_is_not_completed_only_in_the_app()
    {
        var version = NewVersion();
        version.SealChannelModes(FormChannelModes.Conversation);

        Assert.Throws<InvalidOperationException>(version.MarkAppOnly);
        Assert.False(version.AppOnly);
    }

    private static BusinessFormVersion NewVersion() => BusinessFormVersion.Create(Guid.CreateVersion7(), 1, "hash");
}
