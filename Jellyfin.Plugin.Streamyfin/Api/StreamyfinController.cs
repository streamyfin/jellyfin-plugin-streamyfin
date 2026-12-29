using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Streamyfin.Compat;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Extensions;
using Jellyfin.Plugin.Streamyfin.Integrations;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Jellyfin.Plugin.Streamyfin.Db;
using Jellyfin.Plugin.Streamyfin.PushNotifications.models;
using Jellyfin.Plugin.Streamyfin.Recommendations;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Library;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

// The plugin has a SortOrder of its own, in the settings it serves to the app. This one is
// the server's, for the queries below.
using SortOrder = Jellyfin.Database.Implementations.Enums.SortOrder;

namespace Jellyfin.Plugin.Streamyfin.Api;

public class JsonStringResult : ContentResult
{
  public JsonStringResult(string json)
  {
    Content = json;
    ContentType = "application/json";
  }
}

public class ConfigYamlRes
{
  public string Value { get; set; } = default!;

  /// <summary>
  /// Gets or sets the version of the stored configuration this document shows or was made from:
  /// given to an administrator with it, and sent back to save over that version only.
  /// </summary>
  public string? Version { get; set; }
}

public class ConfigSaveResponse
{
  public bool Error { get; set; }
  public string Message { get; set; } = default!;

  /// <summary>
  /// Gets or sets what is stored now, once the document is, as <c>GET config/yaml</c> gives it to
  /// an administrator: not always the document as it was sent.
  /// </summary>
  public string? Value { get; set; }

  /// <summary>Gets or sets the version of what is stored now, once the document is.</summary>
  public string? Version { get; set; }
}

//public class ConfigYamlReq {
//  public string? Value { get; set; }
//}

/// <summary>
/// The plugin's HTTP surface.
/// </summary>
/// <remarks>
/// Every route exists twice: once under <c>v1/</c>, which is canonical, and once at
/// the path it has always had. The unversioned ones are shims and nothing new should
/// use them.
///
/// <para>
/// They are extra attributes on the same action rather than separate methods that
/// delegate. Two methods drift: one gets a fix, the other does not, and the shim
/// quietly stops behaving like the route it stands in for.
/// </para>
///
/// <para>
/// The prefix is what makes the next change to this surface a choice rather than a
/// breaking one. Every app in the field calls the unversioned paths, and until now
/// renaming any of them would have broken every installed copy at once. That is also
/// why <c>device</c> and <c>notification</c> keep working alongside the plural names
/// they should have had.
/// </para>
///
/// <para>
/// <c>ApiSurfaceTests</c> is what keeps this true, since a route dropped from a shim
/// is not a failure anything else would notice until an old client hits a 404.
/// </para>
/// </remarks>
[ApiController]
// Out of the OpenAPI document Jellyfin writes for its API and every plugin's. The document
// names each schema after the short name of its type, so one name this plugin shares with
// Jellyfin or another plugin answers 500 for the whole of it. ApiSurfaceTests says more.
[ApiExplorerSettings(IgnoreApi = true)]
[Route("streamyfin")]
public class StreamyfinController : ControllerBase
{
  private readonly ILogger<StreamyfinController> _logger;
  private readonly ILoggerFactory _loggerFactory;
  private readonly IServerConfigurationManager _config;
  private readonly IUserManager _userManager;
  private readonly ILibraryManager _libraryManager;
  private readonly IDtoService _dtoService;
  private readonly SerializationHelper _serializationHelperService;
  private readonly NotificationHelper _notificationHelper;
  private readonly IntegrationProbe _integrations;
  private readonly SeerrNotificationMapper _seerr;
  private readonly ForYouShelves _shelves;
  private readonly IUserViewManager _userViews;
  private readonly MovedViewsService _movedViews;
  private readonly TimeProvider _time;

  // What a "for you" row is built from, and how far it is allowed to reach. Every one of
  // them is a query parameter as well, since what suits a library of two hundred films is
  // not what suits one of twenty thousand.
  private const int Seeds = 12;
  private const int MostSeeds = 50;
  private const int MostPerSeed = 200;
  private const int ShelfPage = 25;
  private const int LongestShelfPage = 100;

  // The ceiling on what one shelf scores. Reached only by a library far larger than the
  // genres somebody watches, and there to keep one request from reading everything.
  private const int MostConsidered = 5000;

  public StreamyfinController(
    ILoggerFactory loggerFactory,
    IDtoService dtoService,
    IServerConfigurationManager config,
    IUserManager userManager,
    ILibraryManager libraryManager,
    SerializationHelper serializationHelper,
    NotificationHelper notificationHelper,
    IntegrationProbe integrations,
    SeerrNotificationMapper seerr,
    ForYouShelves shelves,
    IUserViewManager userViews,
    MovedViewsService movedViews,
    TimeProvider? time = null
  )
  {
    _loggerFactory = loggerFactory;
    _logger = loggerFactory.CreateLogger<StreamyfinController>();
    _dtoService = dtoService;
    _config = config;
    _userManager = userManager;
    _libraryManager = libraryManager;
    _serializationHelperService = serializationHelper;
    _notificationHelper = notificationHelper;
    _integrations = integrations;
    _seerr = seerr;
    _shelves = shelves;
    _userViews = userViews;
    _movedViews = movedViews;
    _time = time ?? TimeProvider.System;

    _logger.LogInformation("StreamyfinController Loaded");
  }

  [HttpPost("v1/config/yaml")]

  [HttpPost("config/yaml")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status409Conflict)]
  public ActionResult<ConfigSaveResponse> saveConfig(
    [FromBody, Required] ConfigYamlRes config
  )
  {
    var answer = SaveYaml(_serializationHelperService, config.Value, StreamyfinPlugin.Instance!.Settings, config.Version);
    return answer.Message == OlderYaml ? Conflict(answer) : answer;
  }

  /// <summary>
  /// What <see cref="saveConfig"/> does with a document: stores it, or answers why not and
  /// stores nothing.
  /// </summary>
  /// <param name="serialization">The plugin's serializers.</param>
  /// <param name="yaml">The document the editor sent.</param>
  /// <param name="store">Where the configuration is kept.</param>
  /// <param name="version">The version the document was made from, when the caller says.</param>
  /// <returns>The answer the editor shows.</returns>
  internal static ConfigSaveResponse SaveYaml(SerializationHelper serialization, string yaml, GlobalConfigurationStore store, string? version = null)
  {
    var (p, problem) = ToSave(serialization, yaml, store.Current.settings);

    // Before what the check found, which lets a number out of its bounds through while it is the
    // stored one: from an older configuration it would be refused for that, and the page would not
    // read again. SaveOver looks once more, as somebody may save in between.
    if (version is not null && version != store.Version)
    {
      return new ConfigSaveResponse { Error = true, Message = OlderYaml };
    }

    if (p is null)
    {
      return new ConfigSaveResponse { Error = true, Message = problem! };
    }

    if (store.SaveOver(p, version) is not { } stored)
    {
      return new ConfigSaveResponse { Error = true, Message = OlderYaml };
    }

    return new ConfigSaveResponse
    {
      Error = false,
      Value = serialization.SerializeToYaml(new SettingsResolutionService(serialization).ForCaller(p, null, null, isElevated: true)),
      Version = stored
    };
  }

  /// <summary>
  /// What <see cref="saveConfig"/> answers, with a 409, for a document made from a configuration
  /// that is no longer the stored one: storing it would undo what was saved since (#284).
  /// </summary>
  internal const string OlderYaml = "Nothing was saved: the configuration was changed since this page read it.";

  /// <summary>
  /// What <see cref="saveConfig"/> answers for a document with nothing in it.
  /// </summary>
  internal const string EmptyYaml = "Nothing was saved: the Yaml is empty.";

  /// <summary>
  /// The configuration a Yaml document holds, or the sentence the editor shows instead.
  /// </summary>
  /// <param name="serialization">The plugin's serializers.</param>
  /// <param name="yaml">The document the editor sent.</param>
  /// <returns>The configuration, or why there is none to save: exactly one of the two.</returns>
  internal static (Config? Config, string? Problem) ReadYaml(SerializationHelper serialization, string yaml)
  {
    try
    {
      // A document with nothing in it, blank or only comments, is read as null rather than
      // refused. Saving read the settings of that null and answered 500, and before 0.70
      // the same document replaced the whole configuration with nothing. So did a document
      // that writes no value anywhere, {} or a setting with nothing under it.
      if (!WritesAValue(yaml))
      {
        return (null, EmptyYaml);
      }

      Config? read = serialization.Deserialize<Config>(yaml);
      return read is null ? (null, EmptyYaml) : (read, null);
    }
    catch (Exception e)
    {
      // The message and what caused it, not the stack, with where in the document YamlDotNet
      // gave up, which is the useful half. This string is shown to an administrator in a
      // banner above the editor.
      return (null, Because(e, yaml));
    }
  }

  /// <summary>
  /// What saving a Yaml document stores, or why it stores nothing: read, then checked
  /// against the settings in use, in that order.
  /// </summary>
  /// <param name="serialization">The plugin's serializers.</param>
  /// <param name="yaml">The document the editor sent.</param>
  /// <param name="current">The settings in use.</param>
  /// <returns>The configuration to store, or the sentence the editor shows: exactly one.</returns>
  internal static (Config? Config, string? Problem) ToSave(SerializationHelper serialization, string yaml, Settings? current)
  {
    var (read, unreadable) = ReadYaml(serialization, yaml);
    if (read is null)
    {
      return (null, unreadable);
    }

    var refusal = Refusal(serialization, read, current);
    return refusal is null ? (read, null) : (null, refusal);
  }

  // Judged on the document as written, not on what it reads into: the settings fill in
  // what a document leaves out (locked is false, a number is 0), so a setting with nothing
  // under it reads as values nobody wrote. A scalar that is null or blank gives no value, a
  // list gives one, empty or not, and a mapping gives one when something under it does. A
  // document this reader cannot parse is left to the deserializer, as it always was.
  //
  // Read event by event, in one pass with no recursion, rather than loaded as a tree. In the
  // tree an alias is the very node its anchor names, so a node can hold itself: walking it
  // never ended, a key that held itself overflowed the stack as soon as the tree hashed it,
  // and either took the server's process down. Here an alias counts what its anchor was
  // judged to give, and an alias inside the node it names, not judged yet, counts as a
  // value, which leaves such a document to the deserializer.
  private static bool WritesAValue(string yaml)
  {
    var parser = new Parser(new StringReader(yaml));
    var judged = new Dictionary<AnchorName, bool>();
    var open = new Stack<OpenNode>();
    var writes = false;

    try
    {
      while (parser.MoveNext())
      {
        switch (parser.Current)
        {
          case MappingStart or SequenceStart when open.Count == DeepestToJudge:
            // Far deeper than any configuration, whose deepest point is 8 levels down. Each
            // level makes YamlDotNet's scanner slower on every token after it, and the
            // deserializer refuses such a document without reading that far.
            return true;
          case MappingStart mapping:
            Open(mapping.Anchor, isMapping: true);
            break;
          case SequenceStart sequence:
            Open(sequence.Anchor, isMapping: false);
            break;
          case MappingEnd or SequenceEnd:
            var done = open.Pop();
            Close(done.Anchor, !done.IsMapping || done.Writes);
            break;
          case Scalar scalar:
            Close(scalar.Anchor, !(scalar.Style == ScalarStyle.Plain && scalar.Value is "" or "~" or "null" or "Null" or "NULL")
              && !string.IsNullOrWhiteSpace(scalar.Value));
            break;
          case AnchorAlias alias:
            Close(AnchorName.Empty, !judged.TryGetValue(alias.Value, out var named) || named);
            break;
        }
      }
    }
    catch (YamlException)
    {
      return true;
    }

    return writes;

    void Open(AnchorName anchor, bool isMapping)
    {
      // An earlier node of the same name no longer answers for it.
      judged.Remove(anchor);
      open.Push(new OpenNode(anchor, isMapping));
    }

    void Close(AnchorName anchor, bool value)
    {
      if (!anchor.IsEmpty)
      {
        judged[anchor] = value;
      }

      if (!open.TryPeek(out var parent))
      {
        writes |= value;
      }
      else if (parent.IsMapping)
      {
        // Keys and values alternate; only a value can write one.
        parent.Writes |= parent.AtValue && value;
        parent.AtValue = !parent.AtValue;
      }
    }
  }

  private const int DeepestToJudge = 64;

  private sealed class OpenNode(AnchorName anchor, bool isMapping)
  {
    public AnchorName Anchor { get; } = anchor;

    public bool IsMapping { get; } = isMapping;

    public bool AtValue { get; set; }

    public bool Writes { get; set; }
  }

  /// <summary>
  /// Why a configuration read from the Yaml editor is not saved, or null to save it.
  /// </summary>
  /// <param name="serialization">The plugin's serializers.</param>
  /// <param name="config">What <see cref="ReadYaml"/> read. The checks tidy it in place.</param>
  /// <param name="current">The settings in use, which the checks compare against.</param>
  /// <returns>The sentence the editor shows, or null.</returns>
  internal static string? Refusal(SerializationHelper serialization, Config config, Settings? current) =>
    SettingsValidation.Check(config.settings, current)
      ?? NotificationsValidation.Check(config.notifications)
      // After the checks, which tidy a blank address away: a document whose only value was
      // one is judged as it would be stored. Saving a document of empty sections, {} among
      // them, replaced the whole configuration with nothing while answering it went well.
      ?? (SetsNothing(serialization, config) ? EmptyYaml : null);

  // Read from the Json the store keeps, which leaves the nulls out, so a section only counts
  // when a value is set somewhere under it. A list counts, empty or not: emptying one is a
  // choice somebody made.
  private static bool SetsNothing(SerializationHelper serialization, Config config) =>
    !HasAValue(JsonNode.Parse(serialization.SerializeToJson(config)));

  private static bool HasAValue(JsonNode? node) => node switch
  {
    null => false,
    JsonObject members => members.Any(member => HasAValue(member.Value)),
    _ => true,
  };

  /// <summary>
  /// The configuration, as the calling user should receive it.
  /// </summary>
  /// <returns>The configuration.</returns>
  /// <remarks>
  /// An administrator gets it untouched. Anyone else gets their settings resolved
  /// across the three targeting levels, with credentials removed and the server side
  /// blocks left out. Until P1.4 this served the whole configuration, Seerr admin key
  /// included, to every account on the server.
  /// </remarks>
  [HttpGet("v1/config")]
  [HttpGet("config")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult getConfig()
  {
    return new JsonStringResult(_serializationHelperService.SerializeForApp(IntegrationBlocks.ForApp(ConfigForCaller())));
  }

  [HttpGet("v1/config/schema")]

  [HttpGet("config/schema")]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult getConfigSchema(
  )
  {
    return new JsonStringResult(SerializationHelper.GetJsonSchema<Config>());
  }

  /// <summary>
  /// The admin form, one entry per setting.
  /// </summary>
  /// <returns>The fields the form draws, in the order the settings are declared.</returns>
  /// <remarks>
  /// Beside <c>config/schema</c> rather than replacing it: the schema describes the
  /// configuration for anything that wants to validate or edit it, notably the YAML
  /// page, and this describes how to draw it. P3.1 asked the schema to do both, which
  /// meant reshaping it four ways for one browser library and left the choice of control
  /// happening in JavaScript where nothing could test it.
  ///
  /// <para>
  /// Elevated, because the descriptions are written for an administrator and some of
  /// them name what a credential grants.
  /// </para>
  /// </remarks>
  [HttpGet("v1/settings/form")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<IReadOnlyList<SettingsFormField>> GetSettingsForm() =>
    new JsonResult(SettingsForm.Describe(Libraries()));

  /// <summary>
  /// How many devices ran each version of the app lately, for each account.
  /// </summary>
  /// <param name="devices">The server's devices.</param>
  /// <param name="days">How far back a device counts, from 1 to 365 days.</param>
  /// <returns>The counts, which name no device.</returns>
  /// <remarks>
  /// The form says which versions read a setting, and this says how many devices run them, so a
  /// page can tell an administrator that a lock reaches nobody yet.
  /// </remarks>
  [HttpGet("v1/devices/versions")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  public ActionResult<AppDeviceVersions> GetAppDeviceVersions([FromServices] IDeviceManager devices, [FromQuery] int days = 30) =>
    AppDeviceVersions.Read(devices, _time, days) is { } counted ? new JsonResult(counted) : BadRequest("days goes from 1 to 365.");

  /// <summary>
  /// The admin pages' texts in one language.
  /// </summary>
  /// <param name="language">The dashboard's language, as the browser names it.</param>
  /// <returns>Each English text that has a translation, with it.</returns>
  /// <remarks>
  /// Jellyfin gives a plugin's page no way to its own translations, so the pages ask for
  /// theirs here. An unknown language answers nothing, and the pages stay in English.
  /// </remarks>
  [HttpGet("v1/texts")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<IReadOnlyDictionary<string, string>> GetPageTexts([FromQuery] string? language) =>
    new JsonResult(PageTexts.For(language));

  /// <summary>
  /// The notification events, as the admin page needs them.
  /// </summary>
  /// <returns>One field per property of every declared event.</returns>
  /// <remarks>
  /// The same device as <c>v1/settings/form</c>, for the same reason: the four events
  /// were written twice, once as properties here and once as markup in the page, and the
  /// two could disagree about what a field was called. The page draws what it is handed.
  ///
  /// <para>
  /// The libraries an event can be restricted to are choices this server has, so they
  /// are sent with the description rather than fetched separately and matched by a name
  /// the page had to know.
  /// </para>
  /// </remarks>
  [HttpGet("v1/notifications/form")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<IReadOnlyList<SettingsFormField>> GetNotificationsForm() =>
    new JsonResult(NotificationsForm.Describe(Libraries()));

  // The server's libraries, by id and name, for the fields that hold library ids.
  private List<SettingsChoice> Libraries() =>
    _libraryManager.GetVirtualFolders()
      .Select(folder => new SettingsChoice(folder.ItemId, folder.Name))
      .ToList();

  /// <summary>
  /// The events, for a page that says who gets them rather than how they read.
  /// </summary>
  /// <returns>Every event this server has, in the order they are declared.</returns>
  /// <remarks>
  /// Beside <c>notifications/form</c> rather than inside it: the form describes the
  /// fields of one event so the Notifications tab can draw them, and this describes the
  /// events themselves so the Targeting tab can list them. Both read the same
  /// declarations, so an event added to the configuration appears in both without being
  /// written anywhere else.
  /// </remarks>
  [HttpGet("v1/notifications/events")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<IReadOnlyList<NotificationsForm.NotificationEvent>> GetNotificationEvents() =>
    new JsonResult(NotificationsForm.Events());

  /// <summary>
  /// Every sentence the plugin can write, for a page that offers to rewrite them.
  /// </summary>
  /// <returns>The sentences, with what they say today and what they name.</returns>
  /// <remarks>
  /// Read from the plugin's English resources rather than from a list written beside
  /// them, so a sentence added to an event appears here without being written twice.
  /// </remarks>
  [HttpGet("v1/notifications/sentences")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<IReadOnlyList<Wording.Sentence>> GetNotificationSentences() =>
    new JsonResult(Wording.Sentences());

  /// <summary>
  /// Everything an administrator set, as one file.
  /// </summary>
  /// <returns>The backup.</returns>
  /// <remarks>
  /// The configuration alone is not the work. The targeting levels are, and they live
  /// in the plugin's database rather than in Jellyfin's XML, so nothing a server
  /// administrator backs up today carries them.
  ///
  /// <para>
  /// It carries the credentials the configuration carries, because a backup that cannot
  /// restore a working server is not one. Elevated, and the page says so before it
  /// hands the file over.
  /// </para>
  /// </remarks>
  [HttpGet("v1/backup")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult GetBackup()
  {
    var database = StreamyfinPlugin.Instance!.Database;

    // Through the plugin's own serializer, which is the one that reads it back. MVC
    // writes an enum as its name and this reader expects the number it stores, so a
    // backup taken through the route was a file the restore refused.
    return new JsonStringResult(_serializationHelperService.SerializeToJson(new ConfigurationBackup
    {
      Plugin = StreamyfinPlugin.Instance!.Version.ToString(),
      // Not before the start-up carry-over is done: until then a stored empty quality may mean Max.
      EmptyBitrateIsAuto = database.HasMarker(ImportMarker.LockedMaxBitrate),
      TakenAt = _time.GetUtcNow(),
      Config = StreamyfinPlugin.Instance!.Settings.Current,
      Groups = [.. GroupsWithMembers()],
      Users = [.. database.GetAllUserSettingsOverrides()
        .Select(stored => new UserBackup
        {
          UserId = stored.UserId,
          Settings = Resolution.ReadLevel(stored.SettingsJson, $"user {stored.UserId}"),
          Notifications = Said(stored.NotificationsJson)
        })],
      NotificationPreferences = [.. database.AllNotificationPreferences()
        .Select(stored => new PreferencesBackup { UserId = stored.Key, Preferences = stored.Value })],
      Awaited = [.. database.AllAwaitedTitles().Select(AwaitedTitleBackup.From)]
    }));
  }

  /// <summary>
  /// Puts a backup back, replacing what is there.
  /// </summary>
  /// <returns>What was restored, and what this server had never heard of.</returns>
  /// <remarks>
  /// Replaces rather than merges: half a restore is worse than none, and an
  /// administrator reaching for a backup wants the server it came from.
  ///
  /// <para>
  /// A file taken on another server names users this one does not have. Those are
  /// skipped and counted rather than refusing the file, since the rest of it is still
  /// the work.
  /// </para>
  /// </remarks>
  [HttpPost("v1/backup")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [Consumes("application/json")]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  public async Task<ActionResult<RestoreReport>> Restore()
  {
    // Read rather than bound. A setting is a required member on a Lockable, the
    // serializer omits a null when it writes, and model validation then refuses a file
    // this plugin produced itself: taking a backup and putting it straight back was a
    // 400 about four notification fields. The plugin's own reader is the tolerant one.
    ConfigurationBackup? backup;
    try
    {
      using var reader = new System.IO.StreamReader(Request.Body);
      backup = _serializationHelperService.DeserializeJson<ConfigurationBackup>(
        await reader.ReadToEndAsync().ConfigureAwait(false));
    }
    catch (System.Text.Json.JsonException e)
    {
      return BadRequest(new RestoreReport { Problem = $"That file is not a backup this plugin can read. {e.Message}" });
    }

    if (backup is null || backup.Groups is null || backup.Users is null)
    {
      return BadRequest(new RestoreReport { Problem = "That file is not a backup this plugin can read." });
    }

    // First, since reading the levels below needs every entry to be there.
    if (backup.TargetingProblem() is { } targetingProblem)
    {
      return BadRequest(new RestoreReport { Problem = targetingProblem });
    }

    // A file older than the explicit Max meant Max by a quality it locked empty.
    backup.CarryLockedMaxOver();

    // And one made before the server moved to Jellyfin 12 names some views by a former id.
    backup.FollowMovedViews(_movedViews.Moved());

    // Everything it carries is checked before anything is written, so a file with one
    // bad level does not leave the server half restored.
    foreach (var (settings, before) in LevelsBeside(backup))
    {
      if (SettingsValidation.Check(settings, before) is { } problem)
      {
        return BadRequest(new RestoreReport { Problem = problem });
      }
    }

    var known = _userManager.GetUsers().Select(user => user.Id).ToHashSet();

    if (backup.NotificationsProblem(known) is { } notificationsProblem)
    {
      return BadRequest(new RestoreReport { Problem = notificationsProblem });
    }

    if (backup.PreferencesProblem() is { } choicesProblem)
    {
      return BadRequest(new RestoreReport { Problem = choicesProblem });
    }

    if (backup.AwaitedProblem(known) is { } awaitedProblem)
    {
      return BadRequest(new RestoreReport { Problem = awaitedProblem });
    }

    var database = StreamyfinPlugin.Instance!.Database;
    var rows = backup.ToRows(_serializationHelperService, known);
    var report = new RestoreReport { UnknownMembers = rows.UnknownMembers, UnknownUsers = rows.UnknownUsers };

    // The configuration first, then one transaction for the levels: a failure partway
    // through the levels leaves a server with neither what it had nor what the file
    // carried, which is worse than either.
    if (backup.Config is not null)
    {
      StreamyfinPlugin.Instance!.Settings.Save(backup.Config);
      report.Configuration = true;
    }

    database.ReplaceTargeting(rows.Groups, rows.Users);

    report.Groups = rows.Groups.Count;
    report.Users = rows.Users.Count;

    // An older backup has nothing to say about anyone's own choices, so they stay.
    if (backup.NotificationPreferences is { } choices)
    {
      var kept = choices
        .Where(choice => choice.Preferences is not null && known.Contains(choice.UserId))
        .Select(choice => (choice.UserId, choice.Preferences!))
        .ToList();

      database.ReplaceNotificationPreferences(kept);
      report.Preferences = kept.Count;
    }

    // An older backup has nothing to say about what anyone waits for, so that stays too.
    if (backup.Awaited is { } awaited)
    {
      var kept = awaited.Where(title => known.Contains(title.UserId)).Select(title => title.ToRow()).ToList();

      database.ReplaceAwaitedTitles(kept);
      report.Awaited = kept.Count;
    }

    _logger.LogInformation(
      "Restored a backup taken by {Plugin} on {Taken}: configuration {Configuration}, {Groups} group(s), "
      + "{Users} user override(s), {Preferences} person's own choice(s), {Awaited} awaited title(s), {UnknownMembers} member(s) and "
      + "{UnknownUsers} user(s) this server does not have",
      backup.Plugin.ForLog(),
      backup.TakenAt,
      report.Configuration,
      report.Groups,
      report.Users,
      report.Preferences,
      report.Awaited,
      report.UnknownMembers,
      report.UnknownUsers);

    return report;
  }

  private static IEnumerable<Configuration.Settings.Settings?> Levels(ConfigurationBackup backup) =>
    new[] { backup.Config?.settings }
      .Concat(backup.Groups.Select(group => group.Settings))
      .Concat(backup.Users.Select(user => user.Settings));

  // Each level of a backup beside what the same level holds on this server now, so a
  // value it already stores is not refused by bounds that arrived after it was stored.
  // Restoring the server's own backup is the case that has to work.
  private IEnumerable<(Configuration.Settings.Settings? Settings, Configuration.Settings.Settings? Before)> LevelsBeside(ConfigurationBackup backup)
  {
    var database = StreamyfinPlugin.Instance!.Database;

    yield return (backup.Config?.settings, StreamyfinPlugin.Instance!.Settings.Current.settings);

    foreach (var group in backup.Groups)
    {
      var stored = database.GetSettingsGroup(group.Id);
      yield return (group.Settings, stored is null ? null : Resolution.ReadLevel(stored.SettingsJson, $"group {stored.Id}"));
    }

    foreach (var user in backup.Users)
    {
      var stored = database.GetUserSettingsOverride(user.UserId);
      yield return (user.Settings, stored is null ? null : Resolution.ReadLevel(stored.SettingsJson, $"user {user.UserId}"));
    }
  }

  /// <summary>
  /// Asks one integration whether it is there, at an address that has not been saved yet.
  /// </summary>
  /// <param name="request">Which service, and the address to try.</param>
  /// <param name="cancellationToken">Stops the probe when the caller goes away.</param>
  /// <returns>What the probe found.</returns>
  /// <remarks>
  /// The server is the only thing that can answer this. An administrator types an
  /// address their server reaches and a phone on mobile data never will, saves it, and
  /// finds out it was wrong when a user reports an empty tab.
  ///
  /// <para>
  /// Elevated, because it makes the server open an address the caller chose. That is
  /// already within what an administrator can do here, and it is not within what anyone
  /// else can.
  /// </para>
  /// </remarks>
  [HttpPost("v1/integrations/probe")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public async Task<ActionResult<IntegrationHealth>> ProbeIntegration(
    [FromBody, Required] IntegrationProbeRequest request,
    CancellationToken cancellationToken)
  {
    // A null body and a missing kind are both refused by model validation before this
    // runs. An undeclared value reaches here as an integer the converter accepted.
    if (request.Kind is not { } kind || !Enum.IsDefined(kind))
    {
      return BadRequest("Say which service to try: Seerr, Marlin or Streamystats.");
    }

    return await _integrations.Probe(kind, request.Url, cancellationToken).ConfigureAwait(false);
  }

  /// <summary>
  /// Whether the integrations this caller is pointed at are answering.
  /// </summary>
  /// <param name="cancellationToken">Stops the probes when the caller goes away.</param>
  /// <returns>One answer per service, configured or not.</returns>
  /// <remarks>
  /// The app changes what it offers by this: a Seerr tab that opens onto nothing is
  /// worse than one that says the server is not answering. The addresses are the ones
  /// resolved for this caller, never ones they supply, and no answer carries a URL or a
  /// key, so a user learns that an integration is down without learning where it lives.
  /// The version goes with them for anyone who is not an administrator, since the exact
  /// build of a private service is how a published vulnerability is picked for it.
  ///
  /// <para>
  /// The answer is held briefly. Every signed in account may call this, each call
  /// reaches three third party services from the server's own network position, and an
  /// unanswering one holds the request for the client timeout. Without the cache a
  /// handful of apps starting at once, or one account in a loop, turns the plugin into
  /// something pointed at the administrator's own services.
  /// </para>
  /// </remarks>
  [HttpGet("v1/integrations/health")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public async Task<ActionResult<IReadOnlyList<IntegrationHealth>>> GetIntegrationHealth(
    CancellationToken cancellationToken)
  {
    // Resolved for the caller even when the caller is an administrator, who would
    // otherwise be shown the plugin level configuration while every member of a group
    // that overrides an address is served something else.
    var callerId = CallerId;
    var database = StreamyfinPlugin.Instance!.Database;
    var settings = Resolution.Resolve(
      StreamyfinPlugin.Instance!.Settings.Current?.settings,
      database.GetGroupsForUser(callerId),
      database.GetUserSettingsOverride(callerId));

    var health = await _integrations.HealthOf(settings, cancellationToken).ConfigureAwait(false);

    return new JsonResult(CallerIsApiKey || _userManager.IsAdministrator(callerId)
      ? health
      : IntegrationProbe.WithoutVersions(health));
  }

  /// <summary>
  /// The configuration as YAML, filtered the same way as the JSON.
  /// </summary>
  /// <returns>The configuration.</returns>
  [HttpGet("v1/config/yaml")]
  [HttpGet("config/yaml")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<ConfigYamlRes> getConfigYaml()
  {
    // Read before the document: a save in between makes the version the older of the two, and
    // the next save is refused for nothing rather than stored over that one.
    var version = CallerIsApiKey || _userManager.IsAdministrator(CallerId) ? StreamyfinPlugin.Instance!.Settings.Version : null;

    return new ConfigYamlRes
    {
      Value = _serializationHelperService.SerializeToYaml(ConfigForCaller()),
      Version = version
    };
  }
  
  [HttpGet("v1/config/default")]
  
  [HttpGet("config/default")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<ConfigYamlRes> getDefaultConfig()
  {
    return new ConfigYamlRes
    {
      Value = _serializationHelperService.SerializeToYaml(PluginConfiguration.DefaultConfig())
    };
  }

  /// <summary>
  /// Post expo push tokens for a specific user and device
  /// </summary>
  /// <param name="deviceToken"></param>
  [HttpPost("v1/devices")]
  [HttpPost("v1/device")]
  [HttpPost("device")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult PostDeviceToken([FromBody, Required] DeviceToken deviceToken)
  {
    if (deviceToken is null) return BadRequest("A device registration is required");

    switch (DeviceRegistration.Check(deviceToken, CallerId, CallerIsApiKey))
    {
      case Registration.NoToken:
        _logger.LogWarning("Refused a device registration for {0} that carries no push token", deviceToken.DeviceId);
        return BadRequest("A push token is required");

      case Registration.NotYours:
        _logger.LogWarning(
          "Refused a device registration for {0}: it names another account than the one asking",
          deviceToken.DeviceId);
        return Forbid();

      case Registration.TokenTooLong:
        _logger.LogWarning(
          "Refused a device registration for {0} whose push token is {1} characters long",
          deviceToken.DeviceId,
          deviceToken.Token.Length);
        return BadRequest($"A push token is at most {DeviceToken.LongestToken} characters");
    }

    _logger.LogInformation("Posting device token for deviceId: {0}", deviceToken.DeviceId);
    return new JsonResult(
      _serializationHelperService.ToJson(StreamyfinPlugin.Instance!.Database.AddDeviceToken(deviceToken))
    );
  }
  
  /// <summary>
  /// Delete expo push tokens for a specific device 
  /// </summary>
  /// <param name="deviceId"></param>
  [HttpDelete("v1/devices/{deviceId}")]
  [HttpDelete("v1/device/{deviceId}")]
  [HttpDelete("device/{deviceId}")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult DeleteDeviceToken([FromRoute, Required] Guid? deviceId)
  {
    if (deviceId == null) return BadRequest("Device id is required");

    _logger.LogInformation("Deleting device token for deviceId: {0}", deviceId);
    StreamyfinPlugin.Instance!.Database.RemoveDeviceToken(
      (Guid) deviceId,
      DeviceRegistration.Remover(CallerId, CallerIsApiKey));

    return new OkResult();
  }

  /// <summary>
  /// Whether a notification of a posted list has something to show.
  /// </summary>
  /// <param name="notification">One item of the list, as the request carried it.</param>
  /// <returns>Whether it is sent. The others are left out, as they always were.</returns>
  internal static bool IsSendable(Notification? notification)
  {
    // An empty item, a null in the list, has nothing to show either. Reading its title
    // failed the whole request with a 500.
    if (notification is null || notification.Body.IsNullOrNonWord())
    {
      return false;
    }

    // A body is required. A title may be left out, but one that is there needs a word:
    // a title of only spaces or symbols leaves the item out, as it always has.
    return string.IsNullOrEmpty(notification.Title) || !notification.Title.IsNullOrNonWord();
  }

  /// <summary>
  /// Forward notifications to Expo's push service using the persisted device tokens.
  /// </summary>
  /// <param name="notifications">What to send, each with an optional target.</param>
  /// <returns>Expo's answer, or 202 when there was nobody to send to.</returns>
  /// <remarks>
  /// Elevated. A notification with no target goes to every registered device, so with a
  /// plain <c>Authorize</c> any account on the server could push to everyone. The app
  /// never calls this route: it registers and removes its own device and nothing else.
  /// The callers are administrators and integrations holding an API key, which Jellyfin
  /// treats as an administrator, so the webhook senders keep working.
  /// </remarks>
  [HttpPost("v1/notifications")]
  [HttpPost("v1/notification")]
  [HttpPost("notification")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status202Accepted)]
  [ProducesResponseType(StatusCodes.Status502BadGateway)]
  public async Task<ActionResult> PostNotifications([FromBody, Required] List<Notification?> notifications)
  {
    var db = StreamyfinPlugin.Instance?.Database;

    if (db?.TotalDevicesCount() == 0)
    {
      _logger.LogInformation("There are currently no devices setup to receive push notifications");
      return new AcceptedResult();
    }

    List<DeviceToken>? allTokens = null;
    // Read once for every notification below: what each person kept of what is relayed.
    var preferences = db?.AllNotificationPreferences() ?? [];
    var now = _time.GetUtcNow().UtcDateTime;

    // Declared nullable so that nothing reads an item before the nulls are left out.
    var validNotifications = notifications
      .OfType<Notification>()
      .Where(IsSendable)
      .SelectMany(notification =>
      {
        List<DeviceToken> tokens = [];

        // Get tokens for target user
        if (notification.UserId != null || !string.IsNullOrWhiteSpace(notification.Username))
        {
          Guid? userId = null;

          if (notification.UserId != null)
          {
            userId = notification.UserId;
          } 
          else if (notification.Username != null)
          {
            userId = _userManager.GetUsers().ToList().Find(u => u.Username == notification.Username)?.Id;
          }
          if (userId != null)
          {
            _logger.LogInformation("Getting device tokens associated to userId: {0}", userId);
            tokens.AddRange(
              db?.GetUserDeviceTokens((Guid) userId)
              ?? []
            );
          }
        }
        // Get all available tokens
        else if (!notification.IsAdmin)
        {
          _logger.LogInformation("No user target provided. Getting all device tokens...");
          allTokens ??= db?.GetAllDeviceTokens() ?? [];
          tokens.AddRange(allTokens);
          _logger.LogInformation("All known device tokens count: {0}", allTokens.Count);
        }

        // Get all available tokens for admins
        if (notification.IsAdmin)
        {
          _logger.LogInformation("Notification being posted for admins");
          tokens.AddRange(_userManager.GetAdminDeviceTokens());
        }

        // A disabled or deleted account is told nothing, as on every other path. A
        // notification relayed for an event, Seerr's, skips who turned that event off.
        var reachable = NotificationHelper.Reachable(tokens, id => _userManager.GetUserById(id));
        var kept = NotificationHelper.KeptBy(reachable, notification.EventKey, preferences, now);

        return NotificationHelper.PostedTo(kept, notification, _notificationHelper.ServerId);
      })
      .Where(n => n.To.Count > 0)
      .ToArray();

    _logger.LogInformation("Received {0} valid notifications", validNotifications.Length);

    if (validNotifications.Length == 0)
    {
      return new AcceptedResult();
    }

    _logger.LogInformation("Posting notifications...");

    // Awaited rather than waited on: the send to Expo, its retries included, held one of the
    // threads the whole server shares for as long as it took (#246). No token is passed, so a
    // caller that stops waiting does not stop the send between two batches: it goes on until
    // every batch is answered, or one is refused or times out.
    var answer = await _notificationHelper.Send(validNotifications).ConfigureAwait(false);
    return (ActionResult?)Unsent(answer) ?? new JsonResult(_serializationHelperService.ToJson(answer));
  }

  /// <summary>
  /// What the notifications route answers when Expo took none of the notifications.
  /// </summary>
  /// <param name="answer">
  /// What the send returned: <c>null</c> when Expo refused, or did not answer, the first batch.
  /// </param>
  /// <returns>A 502 that says so, or <c>null</c> when Expo took them.</returns>
  /// <remarks>
  /// It answered 200 with the body "null", so Seerr and the integrations took a send that
  /// reached nobody for a delivered one.
  /// </remarks>
  internal static ObjectResult? Unsent(ExpoNotificationResponse? answer) => answer is null
    ? new ObjectResult("Expo did not take the notifications, so nobody was told. The server log has its answer.")
    {
      StatusCode = StatusCodes.Status502BadGateway
    }
    : null;

  /// <summary>
  /// Receive a Seerr webhook and turn it into a notification.
  /// </summary>
  /// <param name="payload">Seerr's own webhook body, posted unchanged.</param>
  /// <returns>Expo's answer, or 202 when the event is not one this handles.</returns>
  /// <remarks>
  /// The generic notification route already accepts Seerr, through a JSON template the
  /// administrator writes in Seerr's webhook agent, and NOTIFICATIONS.md documents it.
  /// This exists for the part a template cannot express: who the notification is for. An
  /// approval goes to the person who asked and to nobody else, a failure goes to the
  /// people who can act on it.
  ///
  /// <para>
  /// Elevated, and reached the same way as the route above: Seerr's webhook agent sends
  /// an <c>Authorization</c> header holding a Jellyfin API key, which Jellyfin treats as
  /// an administrator. No versionless shim, since this route is new and nothing in the
  /// field calls it.
  /// </para>
  ///
  /// <para>
  /// The payload is never logged. Seerr sends the requester's email address, Discord id
  /// and Telegram chat id alongside their username, so a debug line carrying the body
  /// would write other people's contact details into the server log.
  /// </para>
  /// </remarks>
  [HttpPost("v1/notifications/seerr")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status202Accepted)]
  public async Task<ActionResult> PostSeerrNotification([FromBody, Required] SeerrWebhookPayload payload)
  {
    var notification = _seerr.Map(payload);

    if (notification is null)
    {
      return new AcceptedResult();
    }

    return await PostNotifications([notification]).ConfigureAwait(false);
  }

  // region A person's own notifications (P4.5)
  //
  // Read and written by the person on their own account, never by an API key, which has no
  // person behind it. What they keep only narrows what their levels send them.

  /// <summary>
  /// The events that can reach a person, in the app's order. The levels decide, as they do when
  /// an event is sent. Seerr's two are only known on the person's side, so they stand on Seerr
  /// being set up, and pending requests on being an administrator.
  /// </summary>
  private IEnumerable<string> EventsThatReach(User user)
  {
    var current = StreamyfinPlugin.Instance!.Settings.Current;
    var notifications = current.notifications;
    var targets = NotificationTargets.From(StreamyfinPlugin.Instance!.Database);
    var administrator = user.IsAdministrator();
    var seerr = !string.IsNullOrWhiteSpace(current.settings?.jellyseerrServerUrl?.value);

    (string Key, bool Reaches)[] events =
    [
      (NotificationEvents.ItemAdded, Reaches(NotificationEvents.ItemAdded, notifications?.ItemAdded, byDefault: true)),
      (NotificationEvents.SeerrRequests, seerr),
      // Asked for from the app's Seerr pages, so offered where Seerr is set up.
      (NotificationEvents.AwaitedTitle, seerr && Reaches(NotificationEvents.AwaitedTitle, notifications?.AwaitedTitle, byDefault: true)),
      // Everyone hears about their own account being locked out.
      (NotificationEvents.UserLockedOut, Reaches(NotificationEvents.UserLockedOut, notifications?.UserLockedOut, byDefault: true)),
      (NotificationEvents.SeerrPending, seerr && administrator),
      ("sessionStarted", Reaches("sessionStarted", notifications?.SessionStarted, administrator)),
      ("playbackStarted", Reaches("playbackStarted", notifications?.PlaybackStarted, administrator)),
      ("signInFailed", Reaches("signInFailed", notifications?.SignInFailed, administrator)),
      ("taskFailed", Reaches("taskFailed", notifications?.TaskFailed, administrator)),
      ("pluginChanged", Reaches("pluginChanged", notifications?.PluginChanged, administrator))
    ];

    return events.Where(e => e.Reaches).Select(e => e.Key);

    bool Reaches(string key, NotificationConfiguration? server, bool byDefault) =>
      targets.Reaches(key, user.Id, server is { Enabled: true }, byDefault);
  }

  /// <summary>
  /// Describes a person's choices for the app. A show's name is only read through the person's
  /// own access, so muting an id they cannot open does not tell them what it is.
  /// </summary>
  private MyNotificationsDto DescribeFor(
    User user,
    NotificationPreferences? mine,
    IEnumerable<(Guid Id, string Name)>? offered = null) =>
    MyNotifications.Describe(
      mine,
      EventsThatReach(user),
      offered ?? OfferedLibraries(user, _libraryManager.GetVirtualFolders()),
      mine?.MutedShows ?? [],
      id => _libraryManager.GetItemById<BaseItem>(id, user)?.Name);

  /// <summary>
  /// The libraries whose new items can reach a person, which their choices are offered for.
  /// </summary>
  private IEnumerable<(Guid Id, string Name)> OfferedLibraries(User user, IEnumerable<VirtualFolderInfo> folders) =>
    MyNotifications.LibrariesFor(
      folders,
      StreamyfinPlugin.Instance!.Settings.Current.notifications?.ItemAdded?.EnabledLibraries,
      id => _libraryManager.GetItemById<BaseItem>(id, user) is not null);

  /// <summary>
  /// The signed in person, or nobody for an API key or a call that carries no user.
  /// </summary>
  private User? Person() =>
    CallerIsApiKey || CallerId.Equals(Guid.Empty) ? null : _userManager.GetUserById(CallerId);

  /// <summary>
  /// Reads, changes and stores a person's choices in one step, then describes them back.
  /// </summary>
  private MyNotificationsDto Change(User user, Action<NotificationPreferences> change)
  {
    var (mine, _) = StreamyfinPlugin.Instance!.Database.ChangeNotificationPreferences(user.Id, stored =>
    {
      change(stored);
      return null;
    });
    return DescribeFor(user, mine);
  }

  /// <summary>
  /// What reaches the caller, and what they kept of it.
  /// </summary>
  /// <returns>Their events, libraries, followed shows, muted shows and pause.</returns>
  [HttpGet("v1/notifications/mine")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<MyNotificationsDto> GetMyNotifications()
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    return DescribeFor(user, StreamyfinPlugin.Instance!.Database.GetNotificationPreferences(user.Id));
  }

  /// <summary>
  /// Changes the events, libraries and followed shows the caller keeps. An event the update names
  /// takes its value; the libraries they are not offered now keep their choice while the server
  /// has them; what the update leaves out stays as it is, and the follow choice, when sent, is
  /// replaced whole. The pause and the muted shows have routes of their own.
  /// </summary>
  /// <param name="update">Their choices for what the app shows them.</param>
  /// <returns>Their choices as stored.</returns>
  [HttpPut("v1/notifications/mine")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<MyNotificationsDto> SetMyNotifications([FromBody, Required] MyNotificationsUpdate update)
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    if (MyNotifications.Problem(update) is { } problem)
    {
      return BadRequest(problem);
    }

    // Read once, for the update and for the answer: each read lists the server's libraries.
    var folders = _libraryManager.GetVirtualFolders();
    var offered = OfferedLibraries(user, folders).ToList();
    var existing = folders.Select(folder => Guid.TryParse(folder.ItemId, out var id) ? id : Guid.Empty).ToList();
    var (mine, refused) = StreamyfinPlugin.Instance!.Database.ChangeNotificationPreferences(
      user.Id,
      stored => MyNotifications.Apply(update, stored, offered.Select(library => library.Id), existing));
    return refused is null ? DescribeFor(user, mine, offered) : BadRequest(refused);
  }

  /// <summary>
  /// Pauses everything for the caller, for some hours or until they lift it.
  /// </summary>
  /// <param name="request">How many hours, or none until lifted.</param>
  /// <returns>Their choices as stored.</returns>
  [HttpPost("v1/notifications/mine/pause")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<MyNotificationsDto> PauseMyNotifications([FromBody, Required] PauseRequest request)
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    if (MyNotifications.PauseFor(request.Hours, _time.GetUtcNow().UtcDateTime) is not { } pause)
    {
      return BadRequest($"A pause lasts from 1 to {MyNotifications.LongestPauseHours} hours, or until it is lifted.");
    }

    return Change(user, mine => mine.Pause = pause);
  }

  /// <summary>
  /// Lifts the caller's pause.
  /// </summary>
  /// <returns>Their choices as stored.</returns>
  [HttpDelete("v1/notifications/mine/pause")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<MyNotificationsDto> ResumeMyNotifications()
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    return Change(user, mine => mine.Pause = null);
  }

  /// <summary>
  /// Turns a show off for the caller.
  /// </summary>
  /// <param name="seriesId">The show, which they must be able to open.</param>
  /// <returns>Their choices as stored.</returns>
  [HttpPost("v1/notifications/mine/shows/{seriesId}/mute")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  [ProducesResponseType(StatusCodes.Status404NotFound)]
  public ActionResult<MyNotificationsDto> MuteShow([FromRoute, Required] Guid seriesId)
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    // Only a show they can open: an id of anything else would only grow the row every
    // send reads.
    if (_libraryManager.GetItemById<BaseItem>(seriesId, user) is not Series)
    {
      return NotFound($"There is no show {seriesId:N} on this account.");
    }

    var (mine, problem) = StreamyfinPlugin.Instance!.Database.ChangeNotificationPreferences(
      user.Id,
      stored => MyNotifications.Mute(stored, seriesId));
    if (problem is not null)
    {
      return BadRequest(problem);
    }

    return DescribeFor(user, mine);
  }

  /// <summary>
  /// Turns a show back on for the caller.
  /// </summary>
  /// <param name="seriesId">The show.</param>
  /// <returns>Their choices as stored.</returns>
  [HttpDelete("v1/notifications/mine/shows/{seriesId}/mute")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<MyNotificationsDto> UnmuteShow([FromRoute, Required] Guid seriesId)
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    return Change(user, mine => mine.MutedShows.Remove(seriesId));
  }

  /// <summary>
  /// The titles the caller waits for, the latest first (#225).
  /// </summary>
  /// <returns>Their list.</returns>
  [HttpGet("v1/notifications/mine/awaited")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<List<AwaitedTitleDto>> GetMyAwaitedTitles()
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    return AwaitedFor(user);
  }

  /// <summary>
  /// Adds a title to what the caller waits for (#225).
  /// </summary>
  /// <param name="request">The title, from a Seerr page.</param>
  /// <returns>Their list.</returns>
  [HttpPost("v1/notifications/mine/awaited")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  [ProducesResponseType(StatusCodes.Status409Conflict)]
  public ActionResult<List<AwaitedTitleDto>> AwaitTitle([FromBody, Required] AwaitTitleRequest request)
  {
    ArgumentNullException.ThrowIfNull(request);

    if (Person() is not { } user)
    {
      return Forbid();
    }

    if (AwaitedTitles.Problem(request.MediaType, request.TmdbId, request.TvdbId, request.Title) is { } problem)
    {
      return BadRequest(problem);
    }

    // Nothing to wait for: it is here, and they can open it.
    if (AlreadyHere(user, request.MediaType!, request.TmdbId, request.TvdbId))
    {
      return Conflict("That title is already on this server.");
    }

    if (StreamyfinPlugin.Instance!.Database.AddAwaitedTitle(request.ToRow(user.Id, _time.GetUtcNow().UtcDateTime)) == AwaitResult.Full)
    {
      return BadRequest($"At most {AwaitedTitles.MostAwaited} titles can be awaited.");
    }

    return AwaitedFor(user);
  }

  /// <summary>
  /// Takes a title off what the caller waits for (#225).
  /// </summary>
  /// <param name="mediaType">The kind of title, <c>movie</c> or <c>tv</c>.</param>
  /// <param name="tmdbId">Its TMDB id.</param>
  /// <returns>Their list.</returns>
  [HttpDelete("v1/notifications/mine/awaited/{mediaType}/{tmdbId}")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status403Forbidden)]
  public ActionResult<List<AwaitedTitleDto>> StopAwaitingTitle(
    [FromRoute, Required] string mediaType,
    [FromRoute, Required] int tmdbId)
  {
    if (Person() is not { } user)
    {
      return Forbid();
    }

    StreamyfinPlugin.Instance!.Database.RemoveAwaitedTitle(user.Id, mediaType, tmdbId);
    return AwaitedFor(user);
  }

  private List<AwaitedTitleDto> AwaitedFor(User user) =>
    [.. StreamyfinPlugin.Instance!.Database.GetAwaitedTitles(user.Id).Select(row => AwaitedTitleDto.From(
      row,
      row.ArrivedItemId is { } held && AwaitedTitleAnnouncer.MaySayItIsHere(_libraryManager, user, held)))];

  // Whether the person can already open the title here, found by its ids. A show counts
  // only with an episode in it: Sonarr makes a show's folder before anything is in it.
  private bool AlreadyHere(User user, string mediaType, int tmdbId, int? tvdbId)
  {
    var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
      [MediaBrowser.Model.Entities.MetadataProvider.Tmdb.ToString()] = tmdbId.ToString(CultureInfo.InvariantCulture)
    };

    if (tvdbId is { } tvdb)
    {
      ids[MediaBrowser.Model.Entities.MetadataProvider.Tvdb.ToString()] = tvdb.ToString(CultureInfo.InvariantCulture);
    }

    var movie = mediaType == AwaitedTitles.Movie;
    var found = _libraryManager.GetItemList(new InternalItemsQuery(user)
    {
      IncludeItemTypes = [movie ? BaseItemKind.Movie : BaseItemKind.Series],
      HasAnyProviderId = ids,
      Recursive = true,
      DtoOptions = new DtoOptions(false)
    });

    return movie
      ? found.Count > 0
      : found.Any(series => _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
          IncludeItemTypes = [BaseItemKind.Episode],
          AncestorIds = [series.Id],
          Recursive = true,
          Limit = 1,
          DtoOptions = new DtoOptions(false)
        }).Count > 0);
  }

  // endregion A person's own notifications (P4.5)

  // region Settings groups
  //
  // The three targeting levels of P1: what the server declares for everyone, the
  // groups an administrator defines, and anything aimed at one user. Everything
  // that writes is elevation only. The one route that reads is the caller's own
  // resolved set.

  private const string UserIdClaim = "Jellyfin-UserId";
  private const string IsApiKeyClaim = "Jellyfin-IsApiKey";

  private static string Because(Exception thrown, string? yaml = null)
  {
    var said = thrown.Message;
    Mark? where = null;
    var overflowed = false;

    for (var one = thrown; one is not null; one = one.InnerException)
    {
      overflowed |= one is OverflowException;

      if (!ReferenceEquals(one, thrown))
      {
        said += " " + one.Message;
      }

      // YamlDotNet keeps where it gave up beside its message, not in it, so the banner said
      // what was wrong and never where.
      // Mark.Empty is also the document's first character, so a position is only missing when
      // both ends are empty: a misspelt first key lost it.
      if (where is null && one is YamlException { Start: var start, End: var end } && !(start.Equals(Mark.Empty) && end.Equals(Mark.Empty)))
      {
        where = start;
      }
    }

    // The deserializer names the CLR type it could not make, not the setting: where the place
    // is one setting's value or lock, the sentence names the setting and what it takes.
    if (where is { } stopped && yaml is not null && YamlWrongType.Describe(yaml, stopped, overflowed) is { } named)
    {
      said = named;
    }

    return where is { } mark ? $"Line {mark.Line}, column {mark.Column}: {said}" : said;
  }

  /// <summary>
  /// The libraries the caller can open, as a row.
  /// </summary>
  /// <param name="startIndex">Where in the row to start, for a second page.</param>
  /// <param name="limit">How many to answer with.</param>
  /// <returns>A page of the caller's libraries.</returns>
  /// <remarks>
  /// <para>
  /// Issue #78, and the app needs nothing new for it: a home section of kind
  /// <c>custom</c> pointed at <c>/streamyfin/v1/my-media</c> draws it.
  /// </para>
  /// <para>
  /// It exists because Jellyfin's own <c>/UserViews</c> ignores <c>startIndex</c> and
  /// <c>limit</c>: measured on 10.11.11, asking for two rows starting at the third of
  /// three answers all three with <c>StartIndex: 0</c>. The app's rows scroll and ask for
  /// the next page, so a row pointed straight at it repeats its libraries for as long as
  /// somebody keeps scrolling.
  /// </para>
  /// <para>
  /// Built for whoever is calling, like every other row here: the app sends a
  /// <c>userId</c> with each home query and it is ignored, so nobody sees a library
  /// through somebody else's account.
  /// </para>
  /// </remarks>
  [HttpGet("v1/my-media")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  public ActionResult<QueryResult<BaseItemDto>> GetMyMedia(
    [FromQuery] int? startIndex,
    [FromQuery] int? limit)
  {
    var callerId = CallerId;
    var user = callerId.Equals(default) ? null : _userManager.GetUserById(callerId);

    if (user is null)
    {
      return BadRequest("These are somebody's libraries, and an API key is nobody.");
    }

    // The same query the web client's home screen makes: the libraries this account was
    // given, hidden ones left out, and whatever the server allows from elsewhere.
    var views = _userViews.GetUserViews(new UserViewQuery
    {
      User = user,
      IncludeExternalContent = _config.Configuration.EnableExternalContentInSuggestions,
      IncludeHidden = false
    });

    var page = Paging.Of(views, startIndex, limit);

    return new QueryResult<BaseItemDto>(
      page.StartIndex,
      page.Total,
      Dtos.Of(_dtoService, [.. page.Items], new DtoOptions(), user));
  }

  /// <summary>
  /// Recommends things to watch, out of what the caller has watched.
  /// </summary>
  /// <param name="startIndex">Where in the row to start, for a second page.</param>
  /// <param name="limit">How many to answer with.</param>
  /// <param name="seeds">How many recently watched things the row is built from.</param>
  /// <param name="perSeed">How much of each of those counts.</param>
  /// <returns>A page of the row, newest guess first.</returns>
  /// <remarks>
  /// <para>
  /// Issue #21. The app needs nothing new to show it: a home section of kind
  /// <c>custom</c> pointed at <c>/streamyfin/v1/for-you</c> already reads exactly this
  /// shape, and an administrator turns the row on by adding that section.
  /// </para>
  /// <para>
  /// It is built for whoever is calling and for nobody else. The app sends a
  /// <c>userId</c> along with every home query, and it is ignored here: what one person
  /// watched is not something another may ask about, not even an administrator.
  /// </para>
  /// </remarks>
  [HttpGet("v1/for-you")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  public ActionResult<QueryResult<BaseItemDto>> GetForYou(
    [FromQuery] int? startIndex,
    [FromQuery] int? limit,
    [FromQuery] int? seeds,
    [FromQuery] int? perSeed)
  {
    // An API key is granted by an administrator and carries no user. Every other route
    // here treats it as one, but a row of recommendations is somebody's or it is nothing.
    // Asked before the user manager rather than after, because it throws on an empty id
    // rather than answering null, which turned this into a stack trace in the log.
    var callerId = CallerId;
    var user = callerId.Equals(default) ? null : _userManager.GetUserById(callerId);

    if (user is null)
    {
      return BadRequest("This row is built out of what one person watched, and an API key is nobody.");
    }

    var fromWatched = Math.Clamp(seeds ?? Seeds, 1, MostSeeds);
    var ofEach = Math.Clamp(perSeed ?? ForYou.PerSeed, 1, MostPerSeed);
    var page = Math.Clamp(limit ?? ShelfPage, 1, LongestShelfPage);
    var from = Math.Max(0, startIndex ?? 0);

    var shelf = _shelves.For(
      user.Id,
      () => BuildShelf(user, fromWatched, ofEach),
      FormattableString.Invariant($"{fromWatched}:{ofEach}"));

    // Asked for again rather than carried through the shelf, because the shelf outlives
    // the request: a library taken away from somebody between two pages must not be
    // answered from the page that was built while they still had it.
    var items = shelf
      .Skip(from)
      .Take(page)
      .Select(id => _libraryManager.GetItemById<BaseItem>(id, user))
      .OfType<BaseItem>()
      .ToList();

    return new QueryResult<BaseItemDto>(from, shelf.Count, Dtos.Of(_dtoService, items, new DtoOptions(), user));
  }

  /// <summary>
  /// Works out what to recommend somebody: what they watched most recently, then
  /// everything they have not watched that shares a genre or a tag with any of it,
  /// scored.
  /// </summary>
  private List<Guid> BuildShelf(User user, int seeds, int perSeed)
  {
    // Movies and series, not episodes: a row of episodes from a series somebody is part
    // way through is what "continue watching" is for.
    BaseItemKind[] kinds = [BaseItemKind.Movie, BaseItemKind.Series];

    var watched = _libraryManager.GetItemList(new InternalItemsQuery(user)
    {
      IncludeItemTypes = kinds,
      IsPlayed = true,
      Recursive = true,
      OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
      Limit = seeds,
      DtoOptions = new DtoOptions(false)
    });

    // What they are watching right now counts as watched here, and is in none of the
    // queries above: Jellyfin calls an item played when it ends, not when it starts.
    var seedsFromPlaying = _shelves
      .JustStarted(user.Id)
      .Select(id => _libraryManager.GetItemById<BaseItem>(id, user))
      .OfType<BaseItem>()
      .Where(item => !watched.Any(already => already.Id.Equals(item.Id)))
      .ToList();

    watched = [.. watched, .. seedsFromPlaying];

    var genres = Names(watched, item => item.Genres);
    var tags = Names(watched, item => item.Tags);

    // Nothing watched, or nothing watched that carries a genre or a tag, is an empty row
    // rather than a query for the whole library.
    if (genres.Length == 0 && tags.Length == 0)
    {
      return [];
    }

    var watchedIds = watched.Select(item => item.Id).ToArray();

    // Two queries rather than one with both, because the server puts them together with
    // an "and": asking for a genre and a tag at once answers only what carries both, and
    // sharing either is what a score here is made of. A studio in common and nothing else
    // is the one thing this misses, since a studio cannot be asked for by name.
    //
    // Each is asked for only when there is something to ask for. The server reads an empty
    // list as "no filter at all", so a query with neither would answer the whole library
    // rather than nothing, which is exactly what somebody who watches untagged, ungenred
    // films would have got.
    var pool = new Dictionary<Guid, BaseItem>();

    foreach (var narrowing in new[] { (Genres: genres, Tags: Array.Empty<string>()), (Genres: Array.Empty<string>(), Tags: tags) })
    {
      if (narrowing.Genres.Length == 0 && narrowing.Tags.Length == 0)
      {
        continue;
      }

      foreach (var item in Unwatched(user, kinds, watchedIds, narrowing.Genres, narrowing.Tags))
      {
        pool[item.Id] = item;
      }
    }

    return ForYou.Shelf([.. watched.Select(Facts)], [.. pool.Values.Select(Facts)], perSeed);
  }

  /// <summary>
  /// Everything somebody has not watched that carries one of the names asked for.
  /// </summary>
  private IReadOnlyList<BaseItem> Unwatched(
    User user,
    BaseItemKind[] kinds,
    Guid[] watched,
    string[] genres,
    string[] tags) =>
    _libraryManager.GetItemList(new InternalItemsQuery(user)
    {
      IncludeItemTypes = kinds,
      IsPlayed = false,
      Recursive = true,
      Genres = genres,
      Tags = tags,
      ExcludeItemIds = watched,
      Limit = MostConsidered,
      OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
      DtoOptions = new DtoOptions(false)
    });

  private static string[] Names(IReadOnlyList<BaseItem> items, Func<BaseItem, string[]?> carried) =>
    [.. items
      .SelectMany(item => carried(item) ?? [])
      .Where(name => !string.IsNullOrWhiteSpace(name))
      .Distinct(StringComparer.OrdinalIgnoreCase)];

  private static ItemFacts Facts(BaseItem item) =>
    new(item.Id, item.Genres ?? [], item.Tags ?? [], item.Studios ?? []);

  private Guid CallerId =>
    Guid.TryParse(User?.FindFirst(UserIdClaim)?.Value, out var id) ? id : Guid.Empty;

  // An API key is granted by an administrator and carries no user, which is why
  // Jellyfin's own RequiresElevation accepts one. Treated the same here, or the
  // routes an admin can call with their account would answer differently to the
  // key they created for a script.
  private bool CallerIsApiKey =>
    bool.TryParse(User?.FindFirst(IsApiKeyClaim)?.Value, out var isApiKey) && isApiKey;

  private SettingsResolutionService Resolution =>
    new(_serializationHelperService, _loggerFactory.CreateLogger<SettingsResolutionService>());

  /// <summary>
  /// Lists the settings groups.
  /// </summary>
  /// <returns>The groups, least specific first, each with its members.</returns>
  [HttpGet("v1/groups")]
  [HttpGet("groups")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<List<SettingsGroupDto>> GetSettingsGroups()
  {
    var database = StreamyfinPlugin.Instance!.Database;

    return GroupsWithMembers().ToList();
  }

  /// <summary>
  /// Creates a settings group.
  /// </summary>
  /// <param name="request">The group to create. Its id is ignored.</param>
  /// <returns>The created group.</returns>
  [HttpPost("v1/groups")]
  [HttpPost("groups")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  public ActionResult<SettingsGroupDto> CreateSettingsGroup([FromBody, Required] SettingsGroupDto request)
  {
    ArgumentNullException.ThrowIfNull(request);

    if (GroupName.Problem(request.Name) is { } nameProblem)
    {
      return BadRequest(nameProblem);
    }

    var problem = SettingsValidation.Check(request.Settings)
      ?? NotificationsValidation.CheckTargeting(request.Notifications);

    if (problem is not null)
    {
      return BadRequest(problem);
    }

    var database = StreamyfinPlugin.Instance!.Database;

    SettingsGroup stored;
    try
    {
      stored = database.SaveSettingsGroup(new SettingsGroup
      {
        Id = Guid.Empty,
        Name = GroupName.Tidy(request.Name),
        Priority = request.Priority,
        SettingsJson = _serializationHelperService.SerializeToJson(request.Settings ?? new Configuration.Settings.Settings()),
        NotificationsJson = NotificationTargeting.Write(request.Notifications)
      });
    }
    catch (GroupNameTakenException taken)
    {
      _logger.LogWarning("Refused a group named {Name}: another group has that name", request.Name.ForLog());
      return BadRequest(taken.Message);
    }

    try
    {
      database.SetGroupMembers(stored.Id, request.UserIds);
    }
    catch (GroupGoneException)
    {
      // Deleted by another administrator the moment it was created.
      return NotFound();
    }

    return ToDto(stored, database.GetGroupMembers(stored.Id));
  }

  /// <summary>
  /// Updates a settings group.
  /// </summary>
  /// <param name="id">The group id.</param>
  /// <param name="request">What it should become. Members are left alone.</param>
  /// <returns>The updated group.</returns>
  [HttpPut("v1/groups/{id}")]
  [HttpPut("groups/{id}")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  [ProducesResponseType(StatusCodes.Status404NotFound)]
  public ActionResult<SettingsGroupDto> UpdateSettingsGroup(
    [FromRoute, Required] Guid id,
    [FromBody, Required] SettingsGroupDto request)
  {
    ArgumentNullException.ThrowIfNull(request);

    var database = StreamyfinPlugin.Instance!.Database;

    // Looked up first, and once, so a group that is gone answers 404 whatever the body says.
    // The settings were checked first, and an unknown group answered 400 or 404 by its body.
    var existing = database.GetSettingsGroup(id);
    if (existing is null)
    {
      return NotFound();
    }

    if (GroupName.Problem(request.Name) is { } nameProblem)
    {
      return BadRequest(nameProblem);
    }

    var problem = SettingsValidation.Check(request.Settings, Resolution.ReadLevel(existing.SettingsJson, $"group {id}"))
      ?? NotificationsValidation.CheckTargeting(request.Notifications);

    if (problem is not null)
    {
      return BadRequest(problem);
    }

    SettingsGroup stored;
    try
    {
      stored = database.SaveSettingsGroup(new SettingsGroup
      {
        Id = id,
        Name = GroupName.Tidy(request.Name),
        Priority = request.Priority,
        SettingsJson = _serializationHelperService.SerializeToJson(request.Settings ?? new Configuration.Settings.Settings()),
        NotificationsJson = NotificationTargeting.Write(request.Notifications)
      });
    }
    catch (GroupNameTakenException taken)
    {
      _logger.LogWarning("Refused renaming group {Id} to {Name}: another group has that name", id, request.Name.ForLog());
      return BadRequest(taken.Message);
    }
    catch (GroupGoneException)
    {
      // Deleted since the lookup above, by another administrator: it stays deleted.
      _logger.LogInformation("Group {Id} was deleted while it was being updated, and stays deleted", id);
      return NotFound();
    }

    return ToDto(stored, database.GetGroupMembers(id));
  }

  /// <summary>
  /// Deletes a settings group and everyone's membership of it.
  /// </summary>
  /// <param name="id">The group id.</param>
  /// <returns>No content.</returns>
  [HttpDelete("v1/groups/{id}")]
  [HttpDelete("groups/{id}")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status204NoContent)]
  public ActionResult DeleteSettingsGroup([FromRoute, Required] Guid id)
  {
    StreamyfinPlugin.Instance!.Database.RemoveSettingsGroup(id);
    return NoContent();
  }

  /// <summary>
  /// Replaces the membership of a group.
  /// </summary>
  /// <param name="id">The group id.</param>
  /// <param name="request">Who should be in it afterwards.</param>
  /// <returns>The group, with its new members.</returns>
  [HttpPut("v1/groups/{id}/members")]
  [HttpPut("groups/{id}/members")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  [ProducesResponseType(StatusCodes.Status404NotFound)]
  public ActionResult<SettingsGroupDto> SetSettingsGroupMembers(
    [FromRoute, Required] Guid id,
    [FromBody, Required] SettingsGroupMembersDto request)
  {
    ArgumentNullException.ThrowIfNull(request);

    var database = StreamyfinPlugin.Instance!.Database;
    var group = database.GetSettingsGroup(id);

    if (group is null)
    {
      return NotFound();
    }

    try
    {
      database.SetGroupMembers(id, request.UserIds);
    }
    catch (GroupGoneException)
    {
      // Deleted since the lookup above: it gets no members, and stays deleted.
      return NotFound();
    }

    return ToDto(group, database.GetGroupMembers(id));
  }

  /// <summary>
  /// The settings targeted at one user.
  /// </summary>
  /// <param name="userId">The Jellyfin user id.</param>
  /// <returns>The settings, in an object that carries none when the user has no override.</returns>
  /// <remarks>
  /// Always a JSON object and never an empty body: a user with no override answers with
  /// the settings simply absent. That is what lets the targeting screen read every answer
  /// the same way instead of special casing one of them.
  ///
  /// <para>
  /// The only one of the targeting routes with no unversioned shim, because it is the
  /// only one that was never served: P1.2 gave this level a write and a delete and no
  /// read, which left the targeting screen nothing to open an existing override with.
  /// Read through the same tolerant path the resolution uses, so an override whose JSON
  /// cannot be read still answers rather than failing, and an administrator can see it
  /// to repair it.
  /// </para>
  /// </remarks>
  [HttpGet("v1/users/{userId}/settings")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult<UserSettingsOverrideDto> GetUserSettingsOverride([FromRoute, Required] Guid userId)
  {
    var stored = StreamyfinPlugin.Instance!.Database.GetUserSettingsOverride(userId);

    return new UserSettingsOverrideDto
    {
      Settings = stored is null ? null : Resolution.ReadLevel(stored.SettingsJson, $"user {userId}"),
      Notifications = stored is null ? null : Said(stored.NotificationsJson),
      // GetUserById throws on an empty id rather than finding nobody.
      OwnChoices = !userId.Equals(Guid.Empty) && _userManager.GetUserById(userId) is { } person
        ? DescribeFor(person, StreamyfinPlugin.Instance!.Database.GetNotificationPreferences(userId))
        : null
    };
  }

  /// <summary>
  /// Sets the settings targeted at one user.
  /// </summary>
  /// <param name="userId">The Jellyfin user id.</param>
  /// <param name="request">
  /// What this user gets instead of what everyone gets: settings, what they are told
  /// about, or both. A body saying neither clears the row.
  /// </param>
  /// <returns>No content.</returns>
  [HttpPut("v1/users/{userId}/settings")]
  [HttpPut("users/{userId}/settings")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status204NoContent)]
  [ProducesResponseType(StatusCodes.Status400BadRequest)]
  public ActionResult SetUserSettingsOverride(
    [FromRoute, Required] Guid userId,
    [FromBody, Required] UserSettingsOverrideDto request)
  {
    ArgumentNullException.ThrowIfNull(request);

    var database = StreamyfinPlugin.Instance!.Database;

    // Both halves live in one row, so it goes only when both are empty. Clearing the
    // settings used to mean clearing the row, which would now throw away what an
    // administrator said about this person's notifications as well.
    if (request.Settings is null && request.Notifications is not { Count: > 0 })
    {
      database.RemoveUserSettingsOverride(userId);
      return NoContent();
    }

    var storedLevel = database.GetUserSettingsOverride(userId);
    var problem = SettingsValidation.Check(
        request.Settings,
        storedLevel is null ? null : Resolution.ReadLevel(storedLevel.SettingsJson, $"user {userId}"))
      ?? NotificationsValidation.CheckTargeting(request.Notifications);

    if (problem is not null)
    {
      return BadRequest(problem);
    }

    database.SaveUserSettingsOverride(
      userId,
      _serializationHelperService.SerializeToJson(request.Settings ?? new Configuration.Settings.Settings()),
      NotificationTargeting.Write(request.Notifications));
    return NoContent();
  }

  /// <summary>
  /// Clears the settings targeted at one user.
  /// </summary>
  /// <param name="userId">The Jellyfin user id.</param>
  /// <returns>No content.</returns>
  [HttpDelete("v1/users/{userId}/settings")]
  [HttpDelete("users/{userId}/settings")]
  [Authorize(Policy = Policies.RequiresElevation)]
  [ProducesResponseType(StatusCodes.Status204NoContent)]
  public ActionResult ClearUserSettingsOverride([FromRoute, Required] Guid userId)
  {
    StreamyfinPlugin.Instance!.Database.RemoveUserSettingsOverride(userId);
    return NoContent();
  }

  /// <summary>
  /// The settings the calling user actually gets, with the three levels resolved.
  /// </summary>
  /// <returns>The resolved settings.</returns>
  /// <remarks>
  /// Credentials are stripped unless the caller administers the server. That is not
  /// P1.4, which is about retiring the behaviour of <c>GET config</c> and dealing
  /// with what the app does about it. It is this route not being a second way to
  /// read the Seerr key.
  ///
  /// <para>
  /// A caller authenticating with an API key has no user, so there is nothing to
  /// resolve beyond what the server declares for everyone. The key is granted by an
  /// administrator, and Jellyfin's own elevation policy accepts one, so it is treated
  /// as elevated here too rather than as an anonymous caller.
  /// </para>
  /// </remarks>
  [HttpGet("v1/config/resolved")]
  [HttpGet("config/resolved")]
  [Authorize]
  [ProducesResponseType(StatusCodes.Status200OK)]
  public ActionResult GetResolvedSettings()
  {
    var callerId = CallerId;
    var database = StreamyfinPlugin.Instance!.Database;

    var resolved = Resolution.Resolve(
      StreamyfinPlugin.Instance!.Settings.Current.settings,
      database.GetGroupsForUser(callerId),
      database.GetUserSettingsOverride(callerId),
      LibrariesTheCallerCanOpen());

    if (!CallerIsApiKey && !_userManager.IsAdministrator(callerId))
    {
      resolved = SettingsResolver.Redact(resolved);
    }

    return new JsonStringResult(_serializationHelperService.SerializeForApp(resolved));
  }

  // Through the same tolerant read the resolution uses. Nothing validates the JSON
  // on the way in, and a group whose settings cannot be read has to still appear in
  // the list, or an administrator cannot see it to repair it.
  /// <summary>
  /// The configuration the caller is allowed to see, with their levels resolved.
  /// </summary>
  /// <returns>The configuration.</returns>
  private Configuration.Config ConfigForCaller()
  {
    var callerId = CallerId;
    var database = StreamyfinPlugin.Instance!.Database;

    return Resolution.ForCaller(
      StreamyfinPlugin.Instance!.Settings.Current,
      database.GetGroupsForUser(callerId),
      database.GetUserSettingsOverride(callerId),
      CallerIsApiKey || _userManager.IsAdministrator(callerId),
      LibrariesTheCallerCanOpen());
  }

  /// <summary>
  /// Whether the caller may open a library, asked the way Jellyfin asks it for its own
  /// routes.
  /// </summary>
  /// <returns>
  /// The question, or <c>null</c> when nothing is filtered: an API key, which carries no
  /// user, and an administrator, who edits what the server serves and has to see all of it
  /// whatever their own libraries are.
  /// </returns>
  /// <remarks>
  /// <c>GetItemById</c> with a user answers only an item that user may see: the library
  /// they were given, within their parental rating and tags. A caller who is no longer a
  /// user may open nothing.
  /// </remarks>
  private Func<Guid, bool>? LibrariesTheCallerCanOpen()
  {
    var callerId = CallerId;

    // Answered here rather than at each route, or the two that resolve settings would have
    // to agree on it twice, and one of them did not.
    if (CallerIsApiKey || _userManager.IsAdministrator(callerId))
    {
      return null;
    }

    var user = callerId.Equals(default) ? null : _userManager.GetUserById(callerId);

    return user is null
      ? _ => false
      : library => _libraryManager.GetItemById<BaseItem>(library, user) is not null;
  }

  private IEnumerable<SettingsGroupDto> GroupsWithMembers()
  {
    var database = StreamyfinPlugin.Instance!.Database;

    return database.GetSettingsGroups().Select(group => ToDto(group, database.GetGroupMembers(group.Id)));
  }

  private SettingsGroupDto ToDto(SettingsGroup group, List<Guid> members) => new()
  {
    Id = group.Id,
    Name = group.Name,
    Priority = group.Priority,
    Settings = Resolution.ReadLevel(group.SettingsJson, $"group {group.Id}"),
    Notifications = Said(group.NotificationsJson),
    UserIds = members
  };

  // What a level says about the events, as the page reads it. A level that says nothing,
  // or whose row cannot be read, says nothing rather than taking the page down with it.
  private static Dictionary<string, NotificationTargeting>? Said(string? stored) =>
    NotificationTargeting.Read(stored) is { } said
      ? said.ToDictionary(one => one.Key, one => one.Value, StringComparer.Ordinal)
      : null;

  // endregion Settings groups
}
