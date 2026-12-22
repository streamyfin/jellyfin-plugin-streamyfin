using System;

namespace Jellyfin.Plugin.Streamyfin.Configuration.Settings;

/// <summary>
/// A setting the app reads only when it is locked, so the form does not offer to suggest it.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LockedOnlyAttribute : Attribute;
