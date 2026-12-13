using System.Runtime.CompilerServices;
using CordSharp;
using CordSharp.Rest;

namespace CordSharp.LiveTests.Framework;

/// <summary>Assertions. Failures throw <see cref="LiveTestFailure" /> with Discord's error body where there is one.</summary>
public static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new LiveTestFailure(message);
        }
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new LiveTestFailure($"{what}: expected '{expected}', got '{actual}'");
        }
    }

    public static T NotNull<T>(T value, string what) where T : class
    {
        return value ?? throw new LiveTestFailure($"{what} was null");
    }

    /// <summary>The request succeeded; returns the parsed value</summary>
    public static T Ok<T>(DiscordResponse<T> response, [CallerArgumentExpression(nameof(response))] string call = "")
    {
        if (response == null)
        {
            throw new LiveTestFailure($"{call}: no response");
        }

        if (!response.IsSuccess)
        {
            throw new LiveTestFailure($"{Short(call)} failed: {response.Error}");
        }

        return response.Value;
    }

    public static void Ok(HttpResponseMessage response, [CallerArgumentExpression(nameof(response))] string call = "")
    {
        if (response == null)
        {
            throw new LiveTestFailure($"{call}: no response");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new LiveTestFailure($"{Short(call)} failed: {response.GetDiscordError()}");
        }
    }

    public static void Skip(string reason)
    {
        throw new LiveTestSkipped(reason);
    }

    /// <summary>Skips when the request failed with a status/code that means "this guild can't do that"</summary>
    public static void SkipIfUnsupported(HttpResponseMessage response, string feature, params int[] discordCodes)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        DiscordError error = response.GetDiscordError();
        if (discordCodes.Contains(error.code))
        {
            Skip($"{feature} not available here: {error}");
        }
    }

    private static string Short(string call)
    {
        int paren = call.IndexOf('(');
        string head = paren > 0 ? call[..paren] : call;
        return head.Replace("await ", "").Trim();
    }
}
