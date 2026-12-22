using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Authentication;
using MediaBrowser.Controller.Events.Authentication;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Streamyfin.PushNotifications.Events;

/// <summary>
/// Tells <see cref="SignInFailedEvent"/> about a sign in refused for a name no account has
/// (#315).
/// </summary>
/// <remarks>
/// Jellyfin publishes a refused sign in for a wrong password only: for a name it does not know
/// it throws before it gets there, on 10.11 and on 12. So the route is watched for that one
/// refusal. Our own event is told, rather than Jellyfin's published for it, which every other
/// listener on the server would hear too. What the caller is answered does not change.
/// </remarks>
public sealed partial class UnknownNameFilter : IAsyncActionFilter, IActionModelConvention
{
    /// <summary>Jellyfin's action behind <c>POST /Users/AuthenticateByName</c>.</summary>
    internal const string SignIn = "AuthenticateUserByName";

    /// <summary>Puts the filter on that action, as the server starts, and on no other.</summary>
    /// <param name="action">One of the server's actions.</param>
    public void Apply(ActionModel action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (action.ActionMethod.Name == SignIn)
        {
            action.Filters.Add(this);
        }
    }

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var name = NameIn(context);
        var executed = await next().ConfigureAwait(false);

        if (executed.Exception is not AuthenticationException || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var services = context.HttpContext.RequestServices;
        try
        {
            // An account of that name: Jellyfin published this one.
            if (services.GetRequiredService<IUserManager>().GetUserByName(name) is not null)
            {
                return;
            }

            await services.GetRequiredService<SignInFailedEvent>().OnEvent(new AuthenticationRequestEventArgs(new AuthenticationRequest
            {
                Username = Told(name),
                RemoteEndPoint = context.HttpContext.GetNormalizedRemoteIP().ToString()
            })).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Thrown on, it would take the place of the refusal.
            services.GetService<ILogger<UnknownNameFilter>>()?.LogError(e, "Could not tell the administrators about a refused sign in");
        }
    }

    /// <summary>
    /// The name as the message may carry it: nothing, unless it is one word a Jellyfin account
    /// could have.
    /// </summary>
    /// <param name="name">What was typed.</param>
    /// <returns>The name, or <c>null</c> for a message that gives the address only.</returns>
    /// <remarks>
    /// Anybody who reaches the server writes it, without an account, and it lands on the
    /// administrators' phones: a sentence there would read as the server's own.
    /// </remarks>
    internal static string? Told(string name) => OneWord().IsMatch(name) ? name : null;

    // Jellyfin's own rule for a name, without its spaces.
    [GeneratedRegex(@"\A[\w\-'._@+]{1,40}\z")]
    private static partial Regex OneWord();

    // The body's type is in Jellyfin.Api, which no package carries.
    private static string? NameIn(ActionExecutingContext context) =>
        context.ActionArguments.Values
            .Select(argument => argument?.GetType().GetProperty("Username")?.GetValue(argument) as string)
            .FirstOrDefault(name => name is not null);
}
