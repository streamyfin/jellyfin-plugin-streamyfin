using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.Streamyfin.Api;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Jellyfin.Plugin.Streamyfin.Db;
using Microsoft.Data.Sqlite;
using Xunit;
using Settings = Jellyfin.Plugin.Streamyfin.Configuration.Settings.Settings;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The Live TV and Playlists views Jellyfin 12 gave another id stay hidden (#255).
/// </summary>
public class MovedViewsTests : IDisposable
{
    private static readonly Guid Ann = Guid.Parse("11111111111111111111111111111111");
    private static readonly Guid Ben = Guid.Parse("22222222222222222222222222222222");
    private static readonly Guid Folder = Guid.Parse("33333333333333333333333333333333");
    private static readonly Guid Movies = Guid.Parse("f137a2dd21bbc1b99aa5c0f6bf02a805");

    private readonly string _directory = TestDirectory.Create();
    private readonly PluginDatabase _db;
    private readonly SerializationHelper _serialization = new();
    private readonly GlobalConfigurationStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="MovedViewsTests"/> class.
    /// </summary>
    public MovedViewsTests()
    {
        _db = new PluginDatabase(_directory);
        _store = new GlobalConfigurationStore(_db, _serialization);
    }

    // The folder as Jellyfin writes it in the key, relative to its data.
    private const string LiveTv = @"metadata\views\livetv";

    // Jellyfin's LibraryManager.GetNewItemId for a view, with the case kept as it is by default.
    private static Guid IdOf(string key) =>
        new(MD5.HashData(Encoding.Unicode.GetBytes("MediaBrowser.Controller.Entities.UserView" + key)));

    private static Dictionary<Guid, Guid> Moved() => MovedViews.Between(
        IdOf, LiveTv, ["Live TV", "TV en direct"], Folder, ["Playlists"], [Ann, Ben]);

    private static Settings Hiding(bool locked, params string[] ids) => new()
    {
        hiddenLibraries = new Lockable<string[]> { locked = locked, value = ids }
    };

    /// <summary>
    /// Before 12 the id of Live TV came from its translated name, so each language had its own;
    /// they all lead to the one it has now, the names 12 has since translated otherwise included.
    /// </summary>
    /// <param name="name">What the server called it.</param>
    [Theory]
    [InlineData("Live TV")]
    [InlineData("TV en direct")]
    [InlineData("ทีวีสด")]
    [InlineData("TV Em Direto")]
    public void LiveTvIsFoundUnderEachOfItsFormerNames(string name) =>
        Assert.Equal(
            IdOf(LiveTv + "_namedview_livetv"),
            Moved()[IdOf(LiveTv + "_namedview_" + name)]);

    /// <summary>
    /// The two ids a server had before and after it moved from 10.11.11 to 12.2.
    /// </summary>
    [Fact]
    public void LiveTvMovesAsItDidOnARealServer() =>
        Assert.Equal(
            Guid.Parse("54c4e8dbdc43511d9b3a452c48adf58a"),
            Moved()[Guid.Parse("2b2bca16aacc8a14d53a11bb829eafa5")]);

    /// <summary>
    /// Playlists has an id for each account, and each moves to that account's own.
    /// </summary>
    [Fact]
    public void PlaylistsMovesToTheSameAccounts()
    {
        var moved = Moved();

        foreach (var user in new[] { Ann, Ben })
        {
            Assert.Equal(
                IdOf($"38_namedview_{user:N}{Folder:N}playlists"),
                moved[IdOf($"38_namedview_Playlists{user:N}{Folder:N}playlists")]);
        }
    }

    /// <summary>
    /// Only the ids that moved change. The others, the order, the lock and the way each id was
    /// written stay, and a view listed under both its ids is listed once.
    /// </summary>
    [Fact]
    public void OnlyTheIdsThatMovedChange()
    {
        var before = IdOf(LiveTv + "_namedview_Live TV");
        var after = IdOf(LiveTv + "_namedview_livetv");
        var plain = Hiding(true, Movies.ToString("N"), before.ToString("N"), "not an id");
        var dashed = Hiding(false, before.ToString("D"));
        var both = Hiding(false, after.ToString("N"), before.ToString("N"));

        Assert.True(MovedViews.Follow(plain, Moved()));
        Assert.True(MovedViews.Follow(dashed, Moved()));
        Assert.True(MovedViews.Follow(both, Moved()));

        Assert.Equal(new[] { Movies.ToString("N"), after.ToString("N"), "not an id" }, plain.hiddenLibraries!.value);
        Assert.True(plain.hiddenLibraries.locked);
        Assert.Equal(new[] { after.ToString("D") }, dashed.hiddenLibraries!.value);
        Assert.Equal(new[] { after.ToString("N") }, both.hiddenLibraries!.value);
    }

    /// <summary>
    /// The library in the tab bar follows as the hidden ones do, alone or beside them.
    /// </summary>
    [Fact]
    public void TheLibraryInTheTabBarFollows()
    {
        var before = IdOf(LiveTv + "_namedview_Live TV");
        var after = IdOf(LiveTv + "_namedview_livetv");
        var alone = new Settings { tabBarLibrary = new Lockable<string> { locked = true, value = before.ToString("D") } };
        var beside = Hiding(false, before.ToString("N"));
        beside.tabBarLibrary = new Lockable<string> { value = before.ToString("N") };
        var other = new Settings { tabBarLibrary = new Lockable<string> { value = Movies.ToString("N") } };

        Assert.True(MovedViews.Follow(alone, Moved()));
        Assert.True(MovedViews.Follow(beside, Moved()));
        Assert.False(MovedViews.Follow(other, Moved()));

        Assert.Equal(after.ToString("D"), alone.tabBarLibrary.value);
        Assert.True(alone.tabBarLibrary.locked);
        Assert.Equal(after.ToString("N"), beside.tabBarLibrary.value);
        Assert.Equal(new[] { after.ToString("N") }, beside.hiddenLibraries!.value);
        Assert.Equal(Movies.ToString("N"), other.tabBarLibrary.value);
    }

    /// <summary>
    /// Nothing to change is said, so nothing is written on the next starts.
    /// </summary>
    [Fact]
    public void NothingToChangeIsSaid()
    {
        Assert.False(MovedViews.Follow(null, Moved()));
        Assert.False(MovedViews.Follow(new Settings(), Moved()));
        Assert.False(MovedViews.Follow(Hiding(true), Moved()));
        Assert.False(MovedViews.Follow(Hiding(true, Movies.ToString("N"), Movies.ToString("N")), Moved()));
        Assert.False(MovedViews.Follow(Hiding(true, IdOf(LiveTv + "_namedview_livetv").ToString("N")), Moved()));
    }

    /// <summary>
    /// The server's, a group's and a person's settings all follow, past a row that cannot be read.
    /// </summary>
    [Fact]
    public void EveryLevelFollows()
    {
        var before = IdOf($"38_namedview_Playlists{Ann:N}{Folder:N}playlists").ToString("N");
        var after = IdOf($"38_namedview_{Ann:N}{Folder:N}playlists").ToString("N");
        var stored = _serialization.SerializeToJson(Hiding(true, before));
        _store.Save(new Config { settings = Hiding(true, before) });
        _db.SaveSettingsGroup(new SettingsGroup { Name = "Broken", Priority = 0, SettingsJson = "{not json" });
        var group = _db.SaveSettingsGroup(new SettingsGroup { Name = "TVs", Priority = 1, SettingsJson = stored });
        _db.SaveUserSettingsOverride(Ann, stored, "{\"kept\":true}");

        _store.FollowMovedViews(Moved());

        Assert.Equal(new[] { after }, _store.Current.settings!.hiddenLibraries!.value);
        Assert.Equal(new[] { after }, new GlobalConfigurationStore(_db, _serialization).Current.settings!.hiddenLibraries!.value);
        Assert.Equal(new[] { after }, Read(_db.GetSettingsGroup(group.Id)!.SettingsJson));
        Assert.Equal(new[] { after }, Read(_db.GetUserSettingsOverride(Ann)!.SettingsJson));
        Assert.Equal("{\"kept\":true}", _db.GetUserSettingsOverride(Ann)!.NotificationsJson);
    }

    /// <summary>
    /// The server's settings that cannot be saved do not keep the groups and the people from following.
    /// </summary>
    [Fact]
    public void ALevelThatCannotBeSavedDoesNotStopTheNext()
    {
        var before = IdOf(LiveTv + "_namedview_Live TV").ToString("N");
        var after = IdOf(LiveTv + "_namedview_livetv").ToString("N");
        var stored = _serialization.SerializeToJson(Hiding(true, before));
        _store.Save(new Config { settings = Hiding(true, before) });
        var group = _db.SaveSettingsGroup(new SettingsGroup { Name = "TVs", Priority = 0, SettingsJson = stored });
        _db.SaveUserSettingsOverride(Ann, stored, "{}");
        using (var connection = new SqliteConnection($"Data Source={_db.DbFilePath}"))
        {
            connection.Open();
            using var refuse = connection.CreateCommand();
            refuse.CommandText = "CREATE TRIGGER refuse_server BEFORE UPDATE ON GlobalConfigurations BEGIN SELECT RAISE(ABORT, 'refused by the test'); END";
            refuse.ExecuteNonQuery();
        }

        _store.FollowMovedViews(Moved());

        Assert.Equal(new[] { before }, new GlobalConfigurationStore(_db, _serialization).Current.settings!.hiddenLibraries!.value);
        Assert.Equal(new[] { after }, Read(_db.GetSettingsGroup(group.Id)!.SettingsJson));
        Assert.Equal(new[] { after }, Read(_db.GetUserSettingsOverride(Ann)!.SettingsJson));
    }

    /// <summary>
    /// A backup made before the move hides the same views once restored after it, without waiting
    /// for the next start, at every level.
    /// </summary>
    [Fact]
    public void ABackupMadeBeforeTheMoveFollows()
    {
        var before = IdOf(LiveTv + "_namedview_Live TV").ToString("N");
        var after = IdOf(LiveTv + "_namedview_livetv").ToString("N");
        var backup = new ConfigurationBackup
        {
            Config = new Config { settings = Hiding(true, before) },
            Groups = [new SettingsGroupDto { Name = "TVs", Settings = Hiding(true, before) }, new SettingsGroupDto { Name = "Empty" }],
            Users = [new UserBackup { UserId = Ann, Settings = Hiding(false, before) }]
        };

        backup.FollowMovedViews(Moved());

        Assert.Equal(new[] { after }, backup.Config.settings!.hiddenLibraries!.value);
        Assert.Equal(new[] { after }, backup.Groups[0].Settings!.hiddenLibraries!.value);
        Assert.Equal(new[] { after }, backup.Users[0].Settings!.hiddenLibraries!.value);
    }

    private string[]? Read(string json) => _serialization.DeserializeJson<Settings>(json)?.hiddenLibraries?.value;

    /// <inheritdoc />
    public void Dispose()
    {
        TestDirectory.Delete(_directory);
        GC.SuppressFinalize(this);
    }
}
