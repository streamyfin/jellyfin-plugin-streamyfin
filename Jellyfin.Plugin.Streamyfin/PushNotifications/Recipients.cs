namespace Jellyfin.Plugin.Streamyfin.PushNotifications;

/// <summary>
/// Who one send of a new item message goes to, among the people the message goes to (#296).
/// </summary>
internal enum Recipients
{
    /// <summary>All of them.</summary>
    Everyone,

    /// <summary>All but the accounts with parental control, told once the title's metadata came.</summary>
    WithoutParentalControl,

    /// <summary>The accounts with parental control only.</summary>
    WithParentalControl
}
