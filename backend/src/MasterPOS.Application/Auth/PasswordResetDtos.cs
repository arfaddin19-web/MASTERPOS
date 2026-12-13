namespace MasterPOS.Application.Auth;

/// <summary>Anonymous: "email me a code so I can set a new password".</summary>
public record RequestPasswordResetRequest(string Username, string? Org = null);

/// <summary>
/// The reply is deliberately ONE fixed sentence for every account state --
/// unknown username, no email on file, deactivated, or the send itself
/// failed. This endpoint answers before it can know whether the account
/// exists, so it can never be used to discover which usernames are real.
/// That mirrors <c>AuthService</c>'s uniform "Invalid username or password."
/// Server-wide conditions (SMTP not configured at all) are checked BEFORE the
/// account lookup and returned as an error instead, because they are identical
/// for every caller and therefore leak nothing.
/// </summary>
public record RequestPasswordResetResponse(string Message, string? DeliveryError = null)
{
    /// <summary>Shown verbatim by the login page. Always returned to the client
    /// -- <paramref name="DeliveryError"/> is for the SERVER'S log only and is
    /// deliberately never serialized, because surfacing it would tell a caller
    /// that this particular username exists.</summary>
    public const string Sent =
        "If an account with that username has an email on file, a code has been sent.";
}

/// <summary>Anonymous: "here is the code, and here is my new password".
/// <paramref name="Org"/> is the Cloud-only tenant hint, carried exactly the
/// way <c>LoginRequest.Org</c> is: ignored by OnPrem's resolver, required by
/// Cloud's, which otherwise cannot know which company owns the username.</summary>
public record ResetPasswordWithOtpRequest(string Username, string Code, string NewPassword, string? Org = null);
