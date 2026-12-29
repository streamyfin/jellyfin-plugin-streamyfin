using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Streamyfin.PushNotifications;
using Jellyfin.Plugin.Streamyfin.PushNotifications.Events;
using MediaBrowser.Controller.Authentication;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// A sign in refused for a name no account has reaches the plugin, which Jellyfin says nothing
/// about (#315), and nothing else about a sign in changes.
/// </summary>
public class UnknownNameFilterTests
{
    private const string Heard = "A sign in was refused";
    private readonly Lines _log = new();

    /// <summary>A name the server does not know is heard of.</summary>
    [Fact]
    public async Task ANameNoAccountHasIsHeardOf()
    {
        await SignIn("nobody", new AuthenticationException("Invalid username or password entered."));

        Assert.Contains(_log.Written, line => line.StartsWith(Heard, StringComparison.Ordinal));
    }

    /// <summary>
    /// Jellyfin publishes a wrong password on an account itself, and a disabled account, a sign in
    /// that works and one without a name are no unknown name.
    /// </summary>
    /// <param name="name">The name tried.</param>
    /// <param name="thrown">What Jellyfin refused it with, or nothing.</param>
    [Theory]
    [InlineData("alex", typeof(AuthenticationException))]
    [InlineData("nobody", typeof(MediaBrowser.Controller.Net.SecurityException))]
    [InlineData("nobody", null)]
    [InlineData(" ", typeof(AuthenticationException))]
    [InlineData(null, typeof(AuthenticationException))]
    public async Task NothingElseIs(string? name, Type? thrown)
    {
        await SignIn(name, thrown is null ? null : (Exception)Activator.CreateInstance(thrown, "refused")!);

        Assert.Empty(_log.Written);
    }

    /// <summary>
    /// Whoever types the name writes on the administrators' phones, so only what looks like a
    /// name is carried: no sentence, no address of a site, no control or direction mark,
    /// nothing long.
    /// </summary>
    /// <param name="typed">What was typed.</param>
    /// <param name="told">What the message carries.</param>
    [Theory]
    [InlineData("jhon", "jhon")]
    [InlineData("Zoé", "Zoé")]
    [InlineData("o'brien2", "o'brien2")]
    [InlineData("living-room", "living-room")]
    [InlineData("jhon@example.org", null)]
    [InlineData("evil-help.com", null)]
    [InlineData("Server-hacked_go-to_www.evil-help.com", null)]
    [InlineData("call-us-now", null)]
    [InlineData("Your server was hacked, call us", null)]
    [InlineData("root\n", null)]
    [InlineData("\u202Etoor", null)]
    [InlineData("https://example.org/fix", null)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaa", null)]
    public void OnlyWhatLooksLikeANameIsCarried(string typed, string? told) =>
        Assert.Equal(told, UnknownNameFilter.Told(typed));

    /// <summary>
    /// A name anybody can make up does not use the wait of a wrong password: tried first, it
    /// would hide the attempts on a real account from the same address.
    /// </summary>
    [Fact]
    public void AnUnknownNameDoesNotHideAWrongPassword()
    {
        Assert.NotEqual(SignInFailedEvent.KeyOf("zzz", "10.0.0.5", known: false), SignInFailedEvent.KeyOf("admin", "10.0.0.5", known: true));
        Assert.Equal(SignInFailedEvent.KeyOf("zzz", "10.0.0.5", known: false), SignInFailedEvent.KeyOf("yyy", "10.0.0.5", known: false));
        Assert.Equal(SignInFailedEvent.KeyOf("alex", "10.0.0.5", known: true), SignInFailedEvent.KeyOf("admin", "10.0.0.5", known: true));
    }

    /// <summary>One connection picks any IPv6 address of its network, and waits as one.</summary>
    [Fact]
    public void AnIPv6NetworkWaitsAsOneAddress()
    {
        Assert.Equal(SignInFailedEvent.NetworkOf("2001:db8:1:2::1"), SignInFailedEvent.NetworkOf("2001:db8:1:2:aaaa::9"));
        Assert.NotEqual(SignInFailedEvent.NetworkOf("2001:db8:1:2::1"), SignInFailedEvent.NetworkOf("2001:db8:1:3::1"));
        Assert.Equal("10.0.0.5", SignInFailedEvent.NetworkOf("10.0.0.5"));
        Assert.NotEqual(SignInFailedEvent.NetworkOf("::ffff:10.0.0.5"), SignInFailedEvent.NetworkOf("::ffff:10.0.0.6"));
    }

    /// <summary>A failure of the plugin's own does not take the place of Jellyfin's refusal.</summary>
    [Fact]
    public async Task ItsOwnFailureChangesNothing()
    {
        var refusal = new AuthenticationException("Invalid username or password entered.");

        Assert.Same(refusal, (await SignIn("nobody", refusal, services: new ServiceCollection())).Exception);
    }

    /// <summary>Only Jellyfin's sign in carries the filter: no other request goes through it.</summary>
    [Fact]
    public void OnlyTheSignInIsWatched()
    {
        var filter = new UnknownNameFilter();
        var signIn = new ActionModel(typeof(FakeController).GetMethod(UnknownNameFilter.SignIn)!, []);
        var other = new ActionModel(typeof(FakeController).GetMethod(nameof(FakeController.GetUsers))!, []);

        filter.Apply(signIn);
        filter.Apply(other);

        Assert.Same(filter, Assert.Single(signIn.Filters));
        Assert.Empty(other.Filters);
    }

    private async Task<ActionExecutedContext> SignIn(string? name, Exception? refusal, IServiceCollection? services = null)
    {
        services ??= new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(_log))
            .AddSingleton(DispatchProxy.Create<IUserManager, OneAccount>())
            .AddSingleton(provider => new SignInFailedEvent(
                provider.GetRequiredService<ILoggerFactory>(),
                new LocalizationHelper(null, null),
                null!,
                new NotificationHelper(null, null, new SerializationHelper(), null!)));

        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var body = new FakeController.Body { Username = name };
        var executing = new ActionExecutingContext(action, [], new Dictionary<string, object?> { ["request"] = body }, new object());
        var executed = new ActionExecutedContext(action, [], new object()) { Exception = refusal };

        await new UnknownNameFilter().OnActionExecutionAsync(executing, () => Task.FromResult(executed));
        return executed;
    }

    /// <summary>Jellyfin's user controller, as far as the filter reads it.</summary>
    public class FakeController
    {
        /// <summary>The route the filter is for.</summary>
        public static void AuthenticateUserByName() { }

        /// <summary>Another one.</summary>
        public static void GetUsers() { }

        /// <summary>What a sign in sends.</summary>
        public class Body
        {
            /// <summary>Gets or sets the name.</summary>
            public string? Username { get; set; }
        }
    }

    /// <summary>A server whose only account is alex.</summary>
    public class OneAccount : DispatchProxy
    {
        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IUserManager.GetUserByName) && args is ["alex"] ? new User("alex", "Default", "Default") : null;
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public List<string> Written { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add(formatter(state, exception));

        public void Dispose() { }
    }
}
