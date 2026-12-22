using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Streamyfin.Api;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Jellyfin.Plugin.Streamyfin.Db;
using Xunit;
using Settings = Jellyfin.Plugin.Streamyfin.Configuration.Settings.Settings;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// Saving a Yaml document the way <c>POST config/yaml</c> does, down to the store the plugin
/// keeps its configuration in.
/// </summary>
/// <remarks>
/// <see cref="EmptyBodiesTests"/> holds what is decided about a document. This holds what the
/// route does with the decision: a refused document leaves what is stored as it was, which a
/// save that ran after a refusal would break while every decision still read right.
/// </remarks>
public class YamlSaveTests : IDisposable
{
    private readonly string _directory;
    private readonly PluginDatabase _db;
    private readonly SerializationHelper _serialization = new();
    private readonly GlobalConfigurationStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="YamlSaveTests"/> class, with a stored
    /// configuration that holds a setting and an event.
    /// </summary>
    public YamlSaveTests()
    {
        _directory = TestDirectory.Create();
        _db = new PluginDatabase(_directory);
        _store = new GlobalConfigurationStore(_db, _serialization);
        _store.Save(new Config
        {
            settings = new Settings { forwardSkipTime = new Lockable<int> { value = 30 } },
            notifications = new Notifications { ItemAdded = new ItemAddedNotificationConfiguration { Enabled = true } }
        });
    }

    // Read from the database rather than from the store's memory, which is what a restart reads.
    private string Stored() => _serialization.SerializeToJson(new GlobalConfigurationStore(_db, _serialization).Current);

    /// <summary>
    /// A document that is refused stores nothing.
    /// </summary>
    /// <param name="yaml">What the editor sent.</param>
    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("settings: {}\n")]
    [InlineData("settings:\n  defaultPlaybackSpeed:\n    value: .nan\n")]
    [InlineData("settings: [unclosed\n")]
    public void ARefusedDocumentLeavesWhatIsStoredAsItWas(string yaml)
    {
        var before = Stored();

        var answer = StreamyfinController.SaveYaml(_serialization, yaml, _store);

        Assert.True(answer.Error);
        Assert.False(string.IsNullOrWhiteSpace(answer.Message));
        Assert.Equal(before, Stored());
    }

    /// <summary>
    /// A document that sets something becomes the configuration, as the editor means it to.
    /// </summary>
    [Fact]
    public void ADocumentThatSetsSomethingIsStored()
    {
        var answer = StreamyfinController.SaveYaml(_serialization, "settings:\n  forwardSkipTime:\n    value: 10\n", _store);

        Assert.False(answer.Error);
        var stored = new GlobalConfigurationStore(_db, _serialization).Current;
        Assert.Equal(10, stored.settings?.forwardSkipTime?.value);
        Assert.Null(stored.notifications?.ItemAdded);
    }

    /// <summary>
    /// A document made from a configuration somebody replaced since is refused, and what they
    /// stored stays (#284). Its answer to a save is the version to make the next one from.
    /// </summary>
    [Fact]
    public void ADocumentMadeFromAnOlderConfigurationIsRefused()
    {
        var read = _store.Version;
        var first = StreamyfinController.SaveYaml(_serialization, "settings:\n  forwardSkipTime:\n    value: 10\n", _store, read);
        var stored = Stored();

        var second = StreamyfinController.SaveYaml(_serialization, "settings:\n  forwardSkipTime:\n    value: 20\n", _store, read);

        Assert.False(first.Error);
        Assert.True(second.Error);
        Assert.Equal(StreamyfinController.OlderYaml, second.Message);
        Assert.Null(second.Value);
        Assert.Null(second.Version);
        Assert.Equal(stored, Stored());

        Assert.False(StreamyfinController.SaveYaml(_serialization, "settings:\n  forwardSkipTime:\n    value: 20\n", _store, first.Version).Error);
        Assert.Equal(20, _store.Current.settings?.forwardSkipTime?.value);
    }

    /// <summary>
    /// An older document is said to be older before it is checked: a number stored before it had
    /// bounds is let through while it is the stored one, so once somebody put it right, the page
    /// that still sends it was told of the number and never read the configuration again.
    /// </summary>
    [Fact]
    public void AnOlderDocumentIsSaidToBeOlderBeforeItIsChecked()
    {
        const string Unbounded = "settings:\n  forwardSkipTime:\n    value: 600\n";
        _store.Save(new Config { settings = new Settings { forwardSkipTime = new Lockable<int> { value = 600 } } });
        var read = _store.Version;
        Assert.False(StreamyfinController.SaveYaml(_serialization, "settings:\n  forwardSkipTime:\n    value: 30\n", _store, read).Error);

        Assert.Equal(StreamyfinController.OlderYaml, StreamyfinController.SaveYaml(_serialization, Unbounded, _store, read).Message);
        Assert.Contains("600", StreamyfinController.SaveYaml(_serialization, Unbounded, _store, _store.Version).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A text js-yaml would read as a number, a date or nothing is written with quotes: the page
    /// takes the answer to a save as its configuration, and its next save stored 007 as 7.
    /// </summary>
    /// <param name="text">A title, a name or a key an administrator typed.</param>
    [Theory]
    [InlineData("007")]
    [InlineData("1.10")]
    [InlineData("1_000")]
    [InlineData("0x1F")]
    [InlineData("0b101")]
    [InlineData("1e3")]
    [InlineData("5.")]
    [InlineData("+5")]
    [InlineData(".inf")]
    [InlineData("12345678901234567890")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("~")]
    [InlineData("2026-12-22")]
    [InlineData("2026-12-22 10:00:00")]
    public void ATextThatLooksLikeSomethingElseIsQuoted(string text)
    {
        var yaml = _serialization.SerializeToYaml(new Dictionary<string, string> { ["title"] = text }).TrimEnd();

        Assert.Contains(yaml, new[] { $"title: \"{text}\"", $"title: '{text}'" });
    }

    /// <summary>
    /// A caller that names no version, a script or a page opened before the update, is stored as
    /// it always was.
    /// </summary>
    [Fact]
    public void ADocumentThatNamesNoVersionIsStored()
    {
        _store.Save(new Config { settings = new Settings { forwardSkipTime = new Lockable<int> { value = 40 } } });

        Assert.False(StreamyfinController.SaveYaml(_serialization, "settings:\n  forwardSkipTime:\n    value: 10\n", _store).Error);
        Assert.Equal(10, _store.Current.settings?.forwardSkipTime?.value);
    }

    /// <summary>
    /// The version a save answers is that of what it wrote, not of what another save put there
    /// before the answer left: that one would let the next save go over the other unseen.
    /// </summary>
    [Fact]
    public void TheVersionAnsweredIsThatOfTheSaveItself()
    {
        var mine = new Config { settings = new Settings { forwardSkipTime = new Lockable<int> { value = 10 } } };
        var version = _store.SaveOver(mine, _store.Version);
        Assert.NotNull(version);

        _store.Save(new Config());
        Assert.NotEqual(version, _store.Version);

        _store.Save(mine);
        Assert.Equal(version, _store.Version);
    }

    /// <summary>
    /// The answer to a save carries what is stored now, as <c>GET config/yaml</c> gives it to an
    /// administrator, so the page has no need to read it again.
    /// </summary>
    [Fact]
    public void TheAnswerToASaveCarriesWhatWasStored()
    {
        var answer = StreamyfinController.SaveYaml(
            _serialization,
            "settings:\n  home:\n    value:\n      sections:\n      - title: Movies\n        items: {}\n",
            _store,
            _store.Version);

        var served = new SettingsResolutionService(_serialization).ForCaller(new GlobalConfigurationStore(_db, _serialization).Current, null, null, isElevated: true);
        Assert.False(answer.Error);
        Assert.Equal(_serialization.SerializeToYaml(served), answer.Value);
        Assert.Equal(_store.Version, answer.Version);
    }

    /// <summary>
    /// The version is the stored configuration's: a restart keeps it, reading does not change
    /// it, though the first read fills in what a home section leaves out, and a save does.
    /// </summary>
    [Fact]
    public void TheVersionIsThatOfWhatIsStored()
    {
        _store.Save(new Config { settings = new Settings { home = new Lockable<Home> { value = new Home { sections = [new Section { title = "Movies", items = new Items() }] } } } });
        var version = _store.Version;

        new SettingsResolutionService(_serialization).ForCaller(_store.Current, null, null, isElevated: true);
        Assert.Equal(version, _store.Version);
        Assert.Equal(version, new GlobalConfigurationStore(_db, _serialization).Version);

        _store.Save(new Config());
        Assert.NotEqual(version, _store.Version);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        TestDirectory.Delete(_directory);
        GC.SuppressFinalize(this);
    }
}
