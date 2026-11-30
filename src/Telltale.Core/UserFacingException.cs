namespace Telltale.Core;

/// <summary>
/// A failure the person running the tool can act on: a missing secret, a bad setting, Jira refusing
/// a request. The command line prints the message alone, with no stack trace. The message must hold
/// no person or issue data, because it goes to the console.
/// </summary>
public class UserFacingException : Exception
{
    public UserFacingException(string message)
        : base(message)
    {
    }

    /// <param name="innerException">What led to it, or null when nothing did: a read that failed with no request failing, for one.</param>
    public UserFacingException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// A refusal whose remedy is to derive again: the derived data is missing, was built from other raw data or
/// settings, or by another version of the tool. The message is what is wrong followed by
/// <see cref="Remedy"/>; this is the one place that adds those words, so that whoever has more to say on
/// such a refusal finds it by its type and not by its wording (<c>PipelineSteps.RequireCurrentDerivedDataAsync</c>).
/// </summary>
public sealed class DeriveFirstException : UserFacingException
{
    /// <summary>How every such refusal ends.</summary>
    public const string Remedy = "Run derive first.";

    /// <param name="whatIsWrong">What is wrong with the derived data, as a sentence.</param>
    public DeriveFirstException(string whatIsWrong)
        : base($"{whatIsWrong} {Remedy}")
    {
    }

    public DeriveFirstException(string whatIsWrong, Exception innerException)
        : base($"{whatIsWrong} {Remedy}", innerException)
    {
    }
}
