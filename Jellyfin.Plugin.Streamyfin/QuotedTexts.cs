using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.EventEmitters;

namespace Jellyfin.Plugin.Streamyfin;

/// <summary>
/// Writes with quotes a text a Yaml reader would take for something else.
/// </summary>
/// <remarks>
/// The pages read the document with js-yaml and send it back whole: a title of 007 came out as the
/// number 7 and was stored so by the next save. YamlDotNet's own option for this lets 1e3 and the
/// dates through, which js-yaml reads as a number and a date, so anything that starts as a number
/// does is quoted here.
/// </remarks>
internal sealed partial class QuotedTexts(IEventEmitter next) : ChainedEventEmitter(next)
{
    /// <inheritdoc />
    public override void Emit(ScalarEventInfo eventInfo, IEmitter emitter)
    {
        if (eventInfo.Source.Value is string text && ReadAsSomethingElse().IsMatch(text))
        {
            eventInfo.Style = ScalarStyle.DoubleQuoted;
        }

        base.Emit(eventInfo, emitter);
    }

    [GeneratedRegex(@"^([-+]?\.?[0-9].*|[-+]?\.(inf|nan)|true|false|null|~)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ReadAsSomethingElse();
}
