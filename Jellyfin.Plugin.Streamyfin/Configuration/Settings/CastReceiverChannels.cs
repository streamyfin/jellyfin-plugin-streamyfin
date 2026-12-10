using System.Collections.Generic;

namespace Jellyfin.Plugin.Streamyfin.Configuration.Settings;

/// <summary>
/// The Streamyfin receivers a cast can launch, as the app's setting names them.
/// </summary>
/// <remarks>
/// <c>CHANNEL_LABEL_KEYS</c> in the app's <c>CastReceiverSettings.tsx</c>, under the English of
/// each label. <c>SettingsParityTests</c> holds this to the list the manifest records.
/// </remarks>
public static class CastReceiverChannels
{
    /// <summary>
    /// Gets the channels, in the order the app's setting lists them.
    /// </summary>
    public static IReadOnlyList<SettingsChoice> Choices { get; } =
    [
        new("stable", "Stable"),
        new("beta", "Beta"),
    ];
}
