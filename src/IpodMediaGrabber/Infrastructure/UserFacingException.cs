namespace IpodMediaGrabber.Infrastructure;

/// <summary>An expected failure with a message written for the user (shown in the log and on the job).</summary>
public sealed class UserFacingException : Exception
{
    public UserFacingException(string message, Exception? inner = null) : base(message, inner) { }
}
